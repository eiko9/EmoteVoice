"""Structural smoke test for a 16-event voice bank; uses a synthetic SCD template."""
from pathlib import Path
import json
import shutil
import struct
import subprocess
import tempfile
import time

FFMPEG = shutil.which("ffmpeg") or "ffmpeg"


def make_synthetic_template() -> bytes:
    header = bytearray(512)
    header[:8] = b"SEDBSSCF"
    struct.pack_into("<I", header, 8, 3)
    struct.pack_into("<H", header, 12, 0x0400)
    struct.pack_into("<H", header, 14, 0x30)
    # The real MSADPCM.bin is intentionally not bundled; this only exercises
    # the wrapper's expected signature/version and length-field offsets.
    return bytes(header)


def assemble(header_template: bytes, wav_bytes: bytes, output: Path) -> None:
    assert header_template[:8] == b"SEDBSSCF"
    assert struct.unpack_from("<I", header_template, 8)[0] == 3
    assert len(header_template) >= 0x1C4
    assert struct.unpack_from("<H", header_template, 12)[0] == 0x0400
    assert wav_bytes[:4] == b"RIFF" and wav_bytes[8:12] == b"WAVE"
    assert wav_bytes[12:16] == b"fmt "
    assert struct.unpack_from("<I", wav_bytes, 16)[0] >= 50
    assert struct.unpack_from("<H", wav_bytes, 20)[0] == 2  # Microsoft ADPCM
    data_marker = wav_bytes.find(b"data", 70)
    assert data_marker >= 0 and data_marker + 10 < len(wav_bytes)

    header = bytearray(header_template)
    struct.pack_into("<I", header, 16, len(wav_bytes))
    struct.pack_into("<I", header, 448, len(wav_bytes))
    format_data = bytearray(wav_bytes[20:70])
    struct.pack_into("<h", format_data, 12, 256)

    with output.open("wb") as stream:
        stream.write(header)
        stream.write(format_data)
        stream.write(bytes(44))
        stream.write(wav_bytes[data_marker + 10 :])


def is_safe_game_sound_path(path: str) -> bool:
    normalized = path.replace("\\", "/")
    return (
        bool(normalized)
        and normalized.lower().startswith("sound/")
        and normalized.lower().endswith(".scd")
        and ".." not in normalized
        and not Path(normalized).is_absolute()
        and ":" not in normalized
    )


assert is_safe_game_sound_path("sound/voice/vo_emote/7301008.scd")
assert is_safe_game_sound_path(r"sound\voice\vo_emote\custom.scd")
assert not is_safe_game_sound_path("../sound/voice/a.scd")
assert not is_safe_game_sound_path("C:/sound/voice/a.scd")
assert not is_safe_game_sound_path("music/bgm.scd")

with tempfile.TemporaryDirectory(prefix="emotevoice-qa-") as temp_dir:
    root = Path(temp_dir)
    source = root / "source.wav"
    subprocess.run(
        [FFMPEG, "-hide_banner", "-loglevel", "error", "-y", "-f", "lavfi", "-i", "sine=frequency=440:duration=1.5", str(source)],
        check=True,
    )

    started = time.perf_counter()
    mod_root = root / "EmoteVoice-QA"
    internal_dir = mod_root / "sound" / "voice" / "vo_emote"
    internal_dir.mkdir(parents=True)
    header_template = make_synthetic_template()
    file_redirects = {}
    wav_sizes = []
    scd_sizes = []

    # Simulate the app's sequential FFmpeg -> SCD conversion for all 16 slots.
    for index in range(16):
        encoded = root / f"encoded-{index:02}.wav"
        scd = internal_dir / f"ev_event_{index + 1:02}.scd"
        subprocess.run(
            [FFMPEG, "-hide_banner", "-loglevel", "error", "-y", "-i", str(source), "-map", "0:a:0", "-vn", "-ac", "1", "-c:a", "adpcm_ms", "-block_size", "256", "-f", "wav", str(encoded)],
            check=True,
        )
        wav_data = encoded.read_bytes()
        assemble(header_template, wav_data, scd)
        generated = scd.read_bytes()
        assert generated[:8] == b"SEDBSSCF"
        assert struct.unpack_from("<I", generated, 16)[0] == len(wav_data)
        assert struct.unpack_from("<I", generated, 448)[0] == len(wav_data)
        assert len(generated) > 512 + 50 + 44
        wav_sizes.append(len(wav_data))
        scd_sizes.append(len(generated))
        file_redirects[f"sound/voice/vo_emote/{7301000 + index}.scd"] = f"sound\\voice\\vo_emote\\{scd.name}"

    default_mod = {
        "Name": "",
        "Priority": 0,
        "Files": file_redirects,
        "FileSwaps": {},
        "Manipulations": [],
    }
    meta = {
        "FileVersion": 3,
        "Name": "EmoteVoice QA",
        "Author": "QA",
        "Description": "Smoke test",
        "Version": "1.0",
        "Website": "",
        "ModTags": [],
    }
    (mod_root / "default_mod.json").write_text(json.dumps(default_mod, indent=2), encoding="utf-8")
    (mod_root / "meta.json").write_text(json.dumps(meta, indent=2), encoding="utf-8")

    parsed = json.loads((mod_root / "default_mod.json").read_text(encoding="utf-8"))
    assert len(parsed["Files"]) == 16
    for target, relative_path in parsed["Files"].items():
        assert is_safe_game_sound_path(target)
        resolved = mod_root / Path(relative_path.replace("\\", "/"))
        assert resolved.is_file()

    elapsed = time.perf_counter() - started
    total_scd = sum(scd_sizes)
    print(f"PASS — 16 audio conversions -> MS-ADPCM WAV -> synthetic SCD -> Penumbra JSON ({elapsed:.3f}s wall)")
    print(f"PASS — all 16 redirections resolve to generated SCD files")
    print(f"Total: {total_scd:,} bytes SCD | per SCD: {min(scd_sizes):,}-{max(scd_sizes):,} bytes | WAV: {min(wav_sizes):,}-{max(wav_sizes):,} bytes")
    print("NOTE — synthetic template only; not a real FFXIV MSADPCM.bin or in-game playback test")
