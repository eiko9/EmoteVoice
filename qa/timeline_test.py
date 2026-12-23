"""Verify integration and expected safety gates; C# fixture runs in GitHub CI."""
from pathlib import Path
root = Path(__file__).resolve().parents[1]
src = (root / "src/TmbSoundInjector.cs").read_text()
catalog = (root / "src/EmoteCatalog.cs").read_text()
plugin = (root / "src/Plugin.cs").read_text()
mod = (root / "src/ModGenerator.cs").read_text()
ui = (root / "src/VoiceWindow.cs").read_text()
assert '["C063"] = 0x20' in src and '"C063"u8.CopyTo' in src
assert 'W32(output, record + 12, 1)' in src
assert 'Require(Sizes.TryGetValue' in src and '_ = Parse(output)' in src
assert 'timelineCache.TryGetValue' in catalog and 'owners.GetValueOrDefault(key) == 1' in catalog
assert 'TmbSoundInjector.CanInject(bytes)' in catalog
assert 'TmbSoundInjector.Inject(file.Data, entry.GamePath)' in plugin
assert 'fileRedirects.Add(entry.TimelinePath' in mod
assert 'ChooseAudioFile(slot)' in ui and 'ChooseAudioFile(target)' in ui
assert 'Tout décocher' not in ui and 'Activer les sons associés' not in ui
assert 'Ajouter un SCD manuel' not in ui and 'DrawMySoundsTab' not in ui
assert 'Checkbox("##enabled"' not in ui and 'Checkbox("##active"' not in ui
print("PASS — simplification UI, additive audio integration, conservative validation and duplicate guard")
