"""Validate the SDK-built ZIP and derive the custom repository manifest from it."""
import argparse
import json
import re
import time
from pathlib import Path
from zipfile import ZipFile
from xml.etree import ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
def version_tuple(version):
    if not re.fullmatch(r"\d+\.\d+\.\d+(?:\.\d+)?", version):
        raise ValueError(f"Invalid numeric version: {version}")
    parts = tuple(map(int, version.split(".")))
    return parts + (0,) * (4 - len(parts))

def validate(path):
    source = json.loads((ROOT / "EmoteVoice.json").read_text(encoding="utf-8"))
    project = ET.parse(ROOT / "EmoteVoice.csproj")
    version = project.findtext("./PropertyGroup/Version")
    if version is None:
        raise ValueError("Project version missing")
    with ZipFile(path) as archive:
        if archive.testzip() is not None:
            raise ValueError("Corrupt plugin archive")
        names = set(archive.namelist())
        required = {"EmoteVoice.dll", "EmoteVoice.json", "Glasswork.Dalamud.dll"}
        missing = required - names
        if missing:
            raise ValueError(f"Required files missing at ZIP root: {missing}")
        if any(Path(name).name.lower() in {"dalamud.dll", "dalamud.bindings.imgui.dll", "ffxivclientstructs.dll", "lumina.dll", "terrafx.interop.windows.dll"} for name in names):
            raise ValueError("Archive contains host-provided DLLs")
        manifest = json.loads(archive.read("EmoteVoice.json").decode("utf-8-sig"))
    if manifest.get("InternalName") != "EmoteVoice" or manifest.get("DalamudApiLevel") != source["DalamudApiLevel"]:
        raise ValueError("Compiled manifest name or API differs from source")
    if version_tuple(manifest["AssemblyVersion"]) != version_tuple(version):
        raise ValueError("Compiled assembly version differs from project version")
    return manifest

def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("archive", type=Path)
    parser.add_argument("--repository", default="eiko9/EmoteVoice")
    parser.add_argument("--write", type=Path, help="Write repo.json only after the release exists")
    parser.add_argument("--version", action="store_true", help="Print validated release tag")
    args = parser.parse_args()
    manifest = validate(args.archive)
    tag = "v" + manifest["AssemblyVersion"]
    if args.version:
        print(tag)
    if args.write:
        url = f"https://github.com/{args.repository}"
        download = f"{url}/releases/download/{tag}/latest.zip"
        entry = {
            **manifest,
            "RepoUrl": url,
            "IsHide": False,
            "IsTestingExclusive": False,
            "DownloadLinkInstall": download,
            "DownloadLinkUpdate": download,
            "LastUpdate": int(time.time()),
        }
        args.write.write_text(json.dumps([entry], ensure_ascii=False, indent=2) + "\n", encoding="utf-8")

if __name__ == "__main__":
    main()
