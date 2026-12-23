"""Fast source assertions for the intended no-runtime-audio architecture."""
from pathlib import Path

root = Path(__file__).resolve().parents[1]
sources = "\n".join(p.read_text(encoding="utf-8") for p in (root / "src").glob("*.cs"))
checks = {
    "old local WAV player removed": "WavPlayer" not in sources,
    "no old emote detection hook": "EmoteController" not in sources and "EmoteId" not in sources,
    "no per-frame framework polling": "Framework.Update" not in sources and "OnUpdate" not in sources,
    "SCD resource verification": "DataManager.FileExists" in sources,
    "MSADPCM template required": "ScdTemplatePath" in sources and "MSADPCM.bin" in sources,
    "FFmpeg process timeout": "CancelAfter(TimeSpan.FromMinutes(3))" in sources,
    "async file generation": "Task.Run(async" in sources,
    "bounded media sizes": "MaximumInputFileBytes" in sources and "MaximumEncodedWavBytes" in sources,
    "Penumbra metadata generated": "default_mod.json" in sources and "meta.json" in sources,
    "no unsafe prefilled custom SCD target": 'GamePath { get; set; } = string.Empty' in (root / "src" / "Configuration.cs").read_text(encoding="utf-8"),
    "Dalamud main UI callback registered": "UiBuilder.OpenMainUi += OpenMainWindow" in sources,
    "WindowSystem used for main window": "windowSystem.Draw()" in sources,
    "Glasswork dependency pinned": 'Glasswork.Dalamud" Version="0.1.0-beta.5"' in (root / "EmoteVoice.csproj").read_text(encoding="utf-8"),
    "Glasswork uses Dalamud service-aware factory first": "TryCreateThroughPluginInterface" in (root / "src" / "GlassworkBridge.cs").read_text(encoding="utf-8"),
    "Glasswork selected Look is not overridden by Dalamud style": "followDalamudStyle.SetValue(host, false)" in (root / "src" / "GlassworkBridge.cs").read_text(encoding="utf-8"),
    "Glasswork background opacity increased": "drawWindowBackground(24f, 0.92f, cachedIsLight)" in (root / "src" / "GlassworkBridge.cs").read_text(encoding="utf-8"),
    "new emote slots disabled by default": "public bool Enabled { get; set; } = false;" in (root / "src" / "Configuration.cs").read_text(encoding="utf-8"),
    "existing profiles unchecked once on upgrade": "var disableEventsOnUpgrade = Version < 5;" in (root / "src" / "Configuration.cs").read_text(encoding="utf-8"),
    "audio end fade and silence tail applied": "areverse,afade=t=in:d=0.025,areverse,apad=pad_dur=0.060" in (root / "src" / "ModGenerator.cs").read_text(encoding="utf-8"),
    "voice bank profiles stored separately": "List<VoiceBankProfile> VoiceBanks" in (root / "src" / "Configuration.cs").read_text(encoding="utf-8"),
}
for label, passed in checks.items():
    print(("PASS" if passed else "FAIL") + " — " + label)
if not all(checks.values()):
    raise SystemExit(1)
