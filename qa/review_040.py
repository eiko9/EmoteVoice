"""Static source invariants for the 0.4.0 review. Not a C# compiler."""
from pathlib import Path
root=Path(__file__).resolve().parents[1]
config=(root/'src/Configuration.cs').read_text()
ui=(root/'src/VoiceWindow.cs').read_text()
plugin=(root/'src/Plugin.cs').read_text()
mod=(root/'src/ModGenerator.cs').read_text()
checks={
 'Existing enabled choices preserved on upgrade': 'disableEventsOnUpgrade' not in config and 'slot.Enabled = false;' not in config,
 'New emote slots disabled by default': 'public bool Enabled { get; set; } = false;' in config,
 'Picking a sound enables that event': 'slot.Enabled = true;' in plugin,
 'Removing sound disables that event': 'item.Slot.Enabled = false;' in ui,
 'Batch deselect and enable assigned sounds': 'Tout décocher' in ui and 'Activer les sons associés' in ui,
 'Opaque window default': 'UseGlassBackground { get; set; } = false;' in config,
 'Glasswork opt-in switch': 'SetGlassBackground' in plugin and 'SetGlassBackground' in ui,
 'Disabled export when incomplete': 'if (!canExport) ImGui.BeginDisabled();' in ui,
 'Audio conversion reused per identical source': 'convertedSources.TryGetValue' in mod and 'File.Copy(previousScd, scdPath)' in mod,
 'WAV staging cleaned after conversion failure': 'finally\n                    {\n                        if (File.Exists(wavPath)) File.Delete(wavPath);' in mod,
 'No game audio hooks': 'Framework.Update' not in plugin and 'EmoteController' not in plugin,
 'Export async': 'Task.Run(async' in plugin,
 'SCD template validated': 'IsValidScdHeaderTemplate' in mod,
 'Output files generated for Penumbra': 'default_mod.json' in mod and 'meta.json' in mod,
 'WindowSystem retained': 'windowSystem.Draw()' in plugin,
}
for label, ok in checks.items(): print(('PASS' if ok else 'FAIL')+' — '+label)
if not all(checks.values()): raise SystemExit(1)
