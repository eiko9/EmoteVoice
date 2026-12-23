"""Static regression checks and synthetic reference-selection fixtures.

These do not execute Dalamud, Lumina sheets, or the compiled C# UI.
"""
import re
from pathlib import Path
ROOT = Path(__file__).resolve().parents[1]
catalog = (ROOT / "src/EmoteCatalog.cs").read_text(encoding="utf-8")
config = (ROOT / "src/Configuration.cs").read_text(encoding="utf-8")
ui = (ROOT / "src/VoiceWindow.cs").read_text(encoding="utf-8")
plugin = (ROOT / "src/Plugin.cs").read_text(encoding="utf-8")

commands = re.findall(r'"/[a-z]+"', catalog.split("StandardCommands =", 1)[1].split(";", 1)[0])
assert len(commands) == len(set(commands)) == 14
assert commands[8] == '"/laugh"' and commands[12] == '"/yes"'
assert "data.GetExcelSheet<Emote>()" in catalog and "ClientLanguage.English" in catalog
assert "row.EmoteCategory.RowId == 3" in catalog
assert "row.ActionTimeline" in catalog and "data.FileExists(candidate)" in catalog
assert "soundCache.TryGetValue" in catalog
assert "VisibleInEditor = source.VisibleInEditor || source.Enabled || !string.IsNullOrWhiteSpace(source.AudioPath)" in config
assert "!slot.VisibleInEditor && !slot.Enabled && string.IsNullOrWhiteSpace(slot.AudioPath)" in ui
assert "+ Ajouter une ligne" in ui and "ImGui.BeginCombo" in ui and "emoteSearch" in ui
assert "slot.VisibleInEditor = false;" in ui and "slot.AudioPath = string.Empty;" in ui
assert "invalidCustom.Count == 0" in ui
assert "ModGenerator.IsSafeGameSoundPath(gamePath)" in plugin
assert "DataManager.FileExists(entry.GamePath)" in plugin
assert "entries.GroupBy(x => x.GamePath, StringComparer.OrdinalIgnoreCase)" in plugin

# Independent fixture exercises the same candidate rules on synthetic timeline bytes.
data = b"\0sound/voice/test.scd\0sound/shared.scd\0sound/shared.scd\0sound/../bad.scd\0sound/missing.scd\0"
exists = {"sound/voice/test.scd", "sound/shared.scd", "sound/../bad.scd"}
paths = set(re.findall(rb"sound/[a-z0-9_./-]{1,250}\.scd(?=\x00)", data, re.I))
filtered = {x.decode() for x in paths if b".." not in x and x.decode() in exists}
assert filtered == {"sound/voice/test.scd", "sound/shared.scd"}
print("PASS — catalogue, explicit rows, migration visibility, validated direct SCD reference fixture")
