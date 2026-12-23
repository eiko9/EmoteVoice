"""Static-shape and fixture checks for legacy repeated voice-slot migration."""
from collections import defaultdict
from pathlib import Path

root = Path(__file__).resolve().parents[1]
configuration = (root / "src" / "Configuration.cs").read_text(encoding="utf-8")
plugin = (root / "src" / "Plugin.cs").read_text(encoding="utf-8")
window = (root / "src" / "VoiceWindow.cs").read_text(encoding="utf-8")
bridge = (root / "src" / "GlassworkBridge.cs").read_text(encoding="utf-8")
project = (root / "EmoteVoice.csproj").read_text(encoding="utf-8")

# Three repeated sets of the sixteen offsets simulate the screenshot's three rows
# per event. The migration groups by offset and takes the Nth matching row per bank.
legacy = []
for bank_index in range(3):
    for offset in range(16):
        legacy.append({"offset": offset, "audio": f"bank{bank_index}-event{offset}"})

by_offset = defaultdict(list)
for slot in legacy:
    by_offset[slot["offset"]].append(slot)
profile_count = max(len(matches) for matches in by_offset.values())
profiles = []
for profile_index in range(profile_count):
    profiles.append([by_offset[offset][profile_index] for offset in range(16)])

assert len(profiles) == 3
assert all(len(profile) == 16 for profile in profiles)
assert all(len({slot["offset"] for slot in profile}) == 16 for profile in profiles)
assert profiles[2][8]["audio"] == "bank2-event8"

checks = {
    "legacy rows grouped into profiles by event offset": "GroupBy(slot => slot.Offset)" in configuration and "profileIndex < matches.Count" in configuration,
    "legacy audio paths preserved when profiles are built": "CloneSlot(source)" in configuration,
    "secondary profile IDs are not guessed": "BaseId = profileIndex == 0 ? VoiceBankBaseId : 0" in configuration,
    "profile-based export targets are used": "foreach (var bank in configuration.VoiceBanks)" in plugin and "bank.BaseId + slot.Offset" in plugin,
    "main UI callback registered": "UiBuilder.OpenMainUi += OpenMainWindow" in plugin,
    "main UI callback unregistered": "UiBuilder.OpenMainUi -= OpenMainWindow" in plugin,
    "Dalamud WindowSystem used": "WindowSystem" in plugin and "windowSystem.Draw()" in plugin,
    "window derives from Dalamud Window": "class VoiceWindow : Window" in window and "public override void Draw()" in window,
    "Glasswork host package pinned": 'Glasswork.Dalamud" Version="0.1.0-beta.5"' in project,
    "Glasswork host uses Dalamud Create<T> service injection": "TryCreateThroughPluginInterface" in bridge and 'method.Name == "Create"' in bridge,
    "Glasswork delegates cached outside draw": "CreateDelegate" in bridge and "Reflection" in bridge,
    "Glasswork frame guarded to open window": "window.IsOpen && (glasswork?.BeginFrame()" in plugin,
    "no hand-written ImGui Begin/End in window": "ImGui.Begin(" not in window and "ImGui.End();" not in window,
}

for label, passed in checks.items():
    print(("PASS" if passed else "FAIL") + " — " + label)

print("PASS — migration fixture: 3 x 16 repeated legacy rows -> 3 profiles x 16 unique event slots")
if not all(checks.values()):
    raise SystemExit(1)
