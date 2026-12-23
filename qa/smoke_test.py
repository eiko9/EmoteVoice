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
    header = bytearray(480)
    header[:8] = b"SEDBSSCF"
    struct.pack_into("<IHH", header, 8, 3, 0x0400, 0x30)
    struct.pack_into("<H", header, 0x34, 1)
    struct.pack_into("<I", header, 0x3c, 0x70)
    struct.pack_into("<I", header, 0x70, 0x1c0)
    struct.pack_into("<8I", header, 0x1c0, 0, 1, 44100, 12, 0, 0, 92, 0)
    return bytes(header)


def riff_chunks(wav: bytes):
    assert wav[:4] == b"RIFF" and wav[8:12] == b"WAVE"
    assert struct.unpack_from("<I", wav, 4)[0] == len(wav) - 8
    pos = 12
    while pos < len(wav):
        tag, size = struct.unpack_from("<4sI", wav, pos)
        assert pos + 8 + size <= len(wav)
        yield tag, wav[pos+8:pos+8+size]
        pos += 8 + size + size % 2
    assert pos == len(wav)


def assemble(header_template: bytes, wav_bytes: bytes, output: Path) -> None:
    header = bytearray(header_template)
    assert header[:8] == b"SEDBSSCF"
    tables = struct.unpack_from("<H", header, 14)[0]
    table3 = struct.unpack_from("<I", header, tables + 12)[0]
    meta = struct.unpack_from("<I", header, table3)[0]
    extra = struct.unpack_from("<I", header, meta + 24)[0]
    assert len(header) == meta + 32 and extra >= 50
    chunks = dict(riff_chunks(wav_bytes))
    fmt, payload = chunks[b"fmt "], chunks[b"data"]
    assert len(fmt) == 50 and struct.unpack_from("<HHI", fmt) == (2, 1, 44100)
    assert struct.unpack_from("<HHHH", fmt, 12) == (256, 4, 32, 500)
    assert len(payload) and len(payload) % 256 == 0
    struct.pack_into("<I", header, 16, len(header) + extra + len(payload))
    struct.pack_into("<III", header, meta, len(payload), 1, 44100)
    struct.pack_into("<II", header, meta + 16, 0, 0)
    output.write_bytes(header + fmt + bytes(extra - len(fmt)) + payload)


def verify_scd(generated: bytes, wav_bytes: bytes):
    meta = struct.unpack_from("<I", generated, struct.unpack_from("<I", generated, struct.unpack_from("<H", generated, 14)[0] + 12)[0])[0]
    length, channels, rate, codec, start, end, extra, aux = struct.unpack_from("<8I", generated, meta)
    chunks = dict(riff_chunks(wav_bytes))
    assert struct.unpack_from("<I", generated, 16)[0] == len(generated)
    assert (length, channels, rate, codec, start, end, aux) == (len(chunks[b"data"]), 1, 44100, 12, 0, 0, 0)
    assert generated[meta+32:meta+82] == chunks[b"fmt "]
    assert generated[meta+32+extra:] == chunks[b"data"]  # includes the ENTIRE first block
    assert len(generated) == meta + 32 + extra + length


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
        [FFMPEG, "-hide_banner", "-loglevel", "error", "-y", "-f", "lavfi", "-i", "sine=frequency=440:sample_rate=22050:duration=1.5", str(source)],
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
            [FFMPEG, "-hide_banner", "-loglevel", "error", "-y", "-i", str(source), "-map", "0:a:0", "-vn", "-af", "areverse,afade=t=in:d=0.025,areverse,apad=pad_dur=0.060", "-ac", "1", "-ar", "44100", "-c:a", "adpcm_ms", "-block_size", "256", "-f", "wav", str(encoded)],
            check=True,
        )
        wav_data = encoded.read_bytes()
        assemble(header_template, wav_data, scd)
        generated = scd.read_bytes()
        assert generated[:8] == b"SEDBSSCF"
        verify_scd(generated, wav_data)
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
