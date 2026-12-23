using Dalamud.Game.Command;
using Dalamud.Interface.ImGuiFileDialog;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.IoC;
using Dalamud.Plugin.Services;
using Lumina.Data;
using FFXIVClientStructs.FFXIV.Client.Game.Character;

namespace EmoteVoice;

public sealed class Plugin : IDalamudPlugin
{
    [PluginService]
    internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;

    [PluginService]
    internal static ICommandManager CommandManager { get; private set; } = null!;

    [PluginService]
    internal static IDataManager DataManager { get; private set; } = null!;

    [PluginService]
    internal static ITextureProvider TextureProvider { get; private set; } = null!;

    [PluginService]
    internal static IObjectTable ObjectTable { get; private set; } = null!;

    // Read only the current local character on explicit UI use. No hooks or polling.
    internal static unsafe VoiceBankChoice? DetectLocalVoice()
    {
        var player = ObjectTable.LocalPlayer;
        if (player == null || player.Address == IntPtr.Zero) return null;
        var character = (Character*)player.Address;
        var customize = character->DrawData.CustomizeData;
        return VoiceBankCatalog.FindByNative(customize.Race, customize.Tribe, customize.Sex, character->Vfx.VoiceId);
    }

    internal static bool VoiceBankExists(int baseId)
    {
        if (baseId <= 0) return false;
        for (int offset = 0; offset < 14; offset++)
            if (DataManager.FileExists($"sound/voice/vo_emote/{baseId + offset}.scd")) return true;
        return false;
    }

    private readonly FileDialogManager fileDialog = new();
    private readonly WindowSystem windowSystem = new("EmoteVoice");
    private readonly VoiceWindow window;
    private readonly Configuration configuration;
    private readonly GlassworkBridge? glasswork;
    private readonly CancellationTokenSource lifetime = new();
    private volatile bool isGenerating;
    private volatile string status = "Prêt — commence par créer ton premier remplacement audio.";
    private Task? generationTask;

    public string Name => "EmoteVoice";

    internal string Status => status;
    internal bool IsGenerating => isGenerating;
    internal CancellationToken LifetimeToken => lifetime.Token;

    public Plugin()
    {
        configuration = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        var legacySlotCount = configuration.VoiceSlots?.Count ?? 0;
        configuration.EnsureVoiceBanks();
        if (legacySlotCount > 16)
            status = $"{configuration.VoiceBanks.Count} profils de voix récupérés depuis ton ancienne configuration. Les associations ont été conservées.";

        glasswork = GlassworkBridge.TryCreate(this, PluginInterface, out var glassworkStatus);
        if (glasswork is null)
            status = status.StartsWith("Prêt", StringComparison.Ordinal)
                ? glassworkStatus
                : $"{status} {glassworkStatus}";
        else
            glasswork.SetLook(configuration.UiTheme);

        window = new VoiceWindow(this, configuration, glasswork);
        windowSystem.AddWindow(window);

        CommandManager.AddHandler("/emotevoice", new CommandInfo(OnCommand)
        {
            HelpMessage = "Ouvre EmoteVoice — créateur de mods audio Penumbra.",
        });

        PluginInterface.UiBuilder.Draw += Draw;
        PluginInterface.UiBuilder.OpenMainUi += OpenMainWindow;
        PluginInterface.UiBuilder.OpenConfigUi += OpenMainWindow;
        PluginInterface.SavePluginConfig(configuration);
    }

    private void OnCommand(string command, string arguments)
    {
        if (arguments.StartsWith("check ", StringComparison.OrdinalIgnoreCase))
        {
            status = window.DescribeEmote(arguments[6..]);
            OpenMainWindow();
            return;
        }
        window.Toggle();
    }

    private void OpenMainWindow()
    {
        window.IsOpen = true;
        window.BringToFront();
    }

    private void Draw()
    {
        var glassFrameStarted = window.IsOpen && (glasswork?.BeginFrame() ?? false);
        try
        {
            windowSystem.Draw();
            fileDialog.Draw();
        }
        finally
        {
            if (glassFrameStarted)
                glasswork?.EndFrame();
        }

        if (glasswork is { IsAvailable: false } && window.UsesGlassBackground)
            window.DisableGlassBackground();
    }

    internal void SaveConfiguration() => PluginInterface.SavePluginConfig(configuration);

    internal void ExportModFromUi() => StartExport();

    internal void AddVoiceBank()
    {
        var number = configuration.VoiceBanks.Count + 1;
        configuration.VoiceBanks.Add(new VoiceBankProfile
        {
            Name = $"Profil de voix {number}",
            BaseId = 0,
            Slots = Configuration.CreateDefaultSlots(),
        });
        configuration.SelectedVoiceBankIndex = configuration.VoiceBanks.Count - 1;
        SaveConfiguration();
        status = "Profil ajouté. Sélectionne sa race, son sexe et son numéro de voix.";
    }

    internal void RemoveVoiceBank(VoiceBankProfile bank)
    {
        if (configuration.VoiceBanks.Count <= 1)
        {
            status = "Il faut conserver au moins un profil de voix.";
            return;
        }

        configuration.VoiceBanks.Remove(bank);
        configuration.SelectedVoiceBankIndex = Math.Clamp(configuration.SelectedVoiceBankIndex, 0, configuration.VoiceBanks.Count - 1);
        SaveConfiguration();
    }

    internal void ChooseAudioFile(VoiceSlot slot)
    {
        fileDialog.OpenFileDialog(
            $"Choisir un son pour {slot.Name}",
            "Audio (*.wav;*.mp3;*.ogg;*.flac;*.m4a;*.aac){.wav,.mp3,.ogg,.flac,.m4a,.aac}",
            (success, selectedPath) =>
            {
                if (!success || string.IsNullOrWhiteSpace(selectedPath) || !File.Exists(selectedPath))
                    return;

                slot.AudioPath = selectedPath;
                slot.Enabled = true; // Selecting one sound opts in to exactly that event.
                SaveConfiguration();
            });
    }

    internal void ChooseAudioFile(CustomSoundTarget target)
    {
        fileDialog.OpenFileDialog(
            $"Choisir un son pour {target.Name}",
            "Audio (*.wav;*.mp3;*.ogg;*.flac;*.m4a;*.aac){.wav,.mp3,.ogg,.flac,.m4a,.aac}",
            (success, selectedPath) =>
            {
                if (!success || string.IsNullOrWhiteSpace(selectedPath) || !File.Exists(selectedPath))
                    return;

                target.AudioPath = selectedPath;
                target.Enabled = true;
                SaveConfiguration();
            });
    }

    internal void ChooseOutputDirectory()
    {
        fileDialog.OpenFolderDialog("Choisir le dossier racine des mods Penumbra", (success, path) =>
        {
            if (!success || string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
                return;

            configuration.OutputDirectory = path;
            SaveConfiguration();
        });
    }

    internal void ChooseFfmpeg()
    {
        fileDialog.OpenFileDialog("Choisir ffmpeg.exe", "Exécutable (*.exe){.exe}", (success, path) =>
        {
            if (!success || string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return;

            configuration.FfmpegPath = path;
            SaveConfiguration();
        });
    }

    internal void ChooseScdTemplate()
    {
        fileDialog.OpenFileDialog("Choisir le modèle SCD MS-ADPCM.bin", "Modèle audio (*.bin){.bin}", (success, path) =>
        {
            if (!success || string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return;

            configuration.ScdTemplatePath = path;
            SaveConfiguration();
        });
    }

    internal CustomSoundTarget AddEmoteTarget(EmoteChoice choice, string gamePath, string timelinePath = "")
    {
        var target = new CustomSoundTarget
        {
            EmoteRowId = choice.RowId,
            Name = choice.Label,
            GamePath = gamePath,
            TimelinePath = timelinePath,
            Enabled = false,
        };
        if (!string.IsNullOrEmpty(timelinePath))
            target.GamePath = $"sound/voice/vo_emote/ev_{target.EditorId:N}.scd";
        configuration.CustomTargets.Add(target);
        SaveConfiguration();
        status = "Choisis ton fichier audio.";
        return target;
    }

    internal void RemoveCustomTarget(CustomSoundTarget target)
    {
        configuration.CustomTargets.Remove(target);
        SaveConfiguration();
    }

    internal void SetGlassBackground(bool enabled)
    {
        configuration.UseGlassBackground = enabled;
        window.SetGlassBackground(enabled);
        SaveConfiguration();
    }

    internal void SetTheme(string theme)
    {
        configuration.UiTheme = theme;
        glasswork?.SetLook(theme);
        SaveConfiguration();
    }

    private void StartExport()
    {
        if (isGenerating)
            return;

        var entries = new List<ModExportEntry>();
        foreach (var bank in configuration.VoiceBanks)
        {
            var activeSlots = bank.Slots.Where(slot => slot.Enabled && !string.IsNullOrWhiteSpace(slot.AudioPath)).ToList();
            if (activeSlots.Count == 0)
                continue;

            if (bank.BaseId <= 0)
            {
                status = $"Le profil « {bank.Name} » contient des sons, mais aucune voix n'est sélectionnée.";
                return;
            }

            foreach (var slot in activeSlots)
            {
                var targetId = bank.BaseId + slot.Offset;
                entries.Add(new ModExportEntry(
                    $"{bank.Name} — {slot.Name}",
                    $"sound/voice/vo_emote/{targetId}.scd",
                    slot.AudioPath));
            }
        }

        foreach (var target in configuration.CustomTargets.Where(x => x.Enabled && !string.IsNullOrWhiteSpace(x.AudioPath)))
        {
            var gamePath = target.GamePath.Trim().Replace('\\', '/');
            if (!ModGenerator.IsSafeGameSoundPath(gamePath))
            {
                status = $"Sélectionne une ressource SCD valide pour « {target.Name} ».";
                return;
            }
            var timelinePath = target.TimelinePath ?? string.Empty;
            if (!string.IsNullOrEmpty(timelinePath) &&
                (!EmoteCatalog.IsEmoteTimelinePath(timelinePath)
                 || gamePath != $"sound/voice/vo_emote/ev_{target.EditorId:N}.scd"))
            {
                status = $"Déclencheur invalide pour « {target.Name} ».";
                return;
            }
            entries.Add(new ModExportEntry(target.Name, gamePath, target.AudioPath, timelinePath));
        }

        if (entries.Count == 0)
        {
            status = "Aucun remplacement prêt. Ajoute au moins un fichier audio avant l'export.";
            return;
        }

        if (string.IsNullOrWhiteSpace(configuration.OutputDirectory) || !Directory.Exists(configuration.OutputDirectory))
        {
            status = "Choisis le dossier racine de tes mods Penumbra dans les réglages d'export.";
            return;
        }

        if (entries.Any(x => !File.Exists(x.AudioPath)))
        {
            status = "Un des fichiers audio n'existe plus. Vérifie les associations concernées.";
            return;
        }

        var duplicatePath = entries.GroupBy(x => x.GamePath, StringComparer.OrdinalIgnoreCase).FirstOrDefault(group => group.Count() > 1);
        if (duplicatePath is not null)
        {
            status = $"La ressource {duplicatePath.Key} est ciblée plusieurs fois. Vérifie les ID des profils.";
            return;
        }

        var duplicateTimeline = entries.Where(x => !string.IsNullOrEmpty(x.TimelinePath))
            .GroupBy(x => x.TimelinePath, StringComparer.OrdinalIgnoreCase).FirstOrDefault(group => group.Count() > 1);
        if (duplicateTimeline != null)
        {
            status = $"Une timeline est ciblée plusieurs fois : {duplicateTimeline.Key}.";
            return;
        }

        // Voice Pack Creator's MS-ADPCM export uses its own MSADPCM.bin header template.
        if (string.IsNullOrWhiteSpace(configuration.ScdTemplatePath) || !File.Exists(configuration.ScdTemplatePath))
        {
            status = "Sélectionne le fichier MSADPCM.bin de Voice Pack Creator dans les réglages d'export.";
            return;
        }

        try
        {
            foreach (var entry in entries)
            {
                if (!ModGenerator.IsSafeGameSoundPath(entry.GamePath) ||
                    (string.IsNullOrEmpty(entry.TimelinePath) && !DataManager.FileExists(entry.GamePath)) ||
                    (!string.IsNullOrEmpty(entry.TimelinePath) &&
                     (!DataManager.FileExists(entry.TimelinePath) || DataManager.FileExists(entry.GamePath))))
                {
                    status = $"Ressource de jeu introuvable ou chemin invalide : {entry.GamePath}";
                    return;
                }
            }

            var templateInfo = new FileInfo(configuration.ScdTemplatePath);
            if (templateInfo.Length < 0x1C4 || templateInfo.Length > 64 * 1024)
            {
                status = "MSADPCM.bin doit être un petit fichier modèle SCD (452 octets à 64 Kio).";
                return;
            }

            var template = File.ReadAllBytes(configuration.ScdTemplatePath);
            if (!ModGenerator.IsValidScdHeaderTemplate(template))
            {
                status = "Le fichier choisi n'est pas un modèle SCD MS-ADPCM valide. Sélectionne res\\MSADPCM.bin depuis Voice Pack Creator.";
                return;
            }

            var snapshot = new ModExportOptions(
                configuration.ModName,
                configuration.Author,
                configuration.Description,
                configuration.ModVersion,
                configuration.OutputDirectory,
                configuration.FfmpegPath,
                template,
                entries);

            isGenerating = true;
            status = $"Génération en cours : {entries.Count} remplacement(s)…";
            var exportToken = lifetime.Token;
            generationTask = Task.Run(async () =>
            {
                try
                {
                    // Validate original game bytes again; do not export a partial mod on failure.
                    var patched = new List<ModExportEntry>();
                    foreach (var entry in snapshot.Entries)
                    {
                        exportToken.ThrowIfCancellationRequested();
                        if (string.IsNullOrEmpty(entry.TimelinePath))
                        {
                            patched.Add(entry);
                            continue;
                        }
                        var file = await DataManager.GetFileAsync<FileResource>(entry.TimelinePath, exportToken).ConfigureAwait(false);
                        if (file == null) throw new InvalidDataException($"Timeline introuvable : {entry.TimelinePath}");
                        patched.Add(entry with { TimelineBytes = TmbSoundInjector.Inject(file.Data, entry.GamePath) });
                    }
                    var result = await ModGenerator.GenerateAsync(snapshot with { Entries = patched }, exportToken).ConfigureAwait(false);
                    status = $"Mod créé : {result}. Redécouvre-le dans Penumbra puis active-le.";
                }
                catch (OperationCanceledException)
                {
                    status = "Génération annulée.";
                }
                catch (Exception ex)
                {
                    status = $"Échec de génération : {ex.Message}";
                }
                finally
                {
                    isGenerating = false;
                }
            });
        }
        catch (Exception ex)
        {
            status = $"Lecture du modèle SCD impossible : {ex.Message}";
        }
    }

    public void Dispose()
    {
        lifetime.Cancel();
        if (generationTask is { IsCompleted: false } runningTask)
        {
            _ = runningTask.ContinueWith(
                _ => lifetime.Dispose(),
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }
        else
        {
            lifetime.Dispose();
        }

        PluginInterface.UiBuilder.Draw -= Draw;
        PluginInterface.UiBuilder.OpenMainUi -= OpenMainWindow;
        PluginInterface.UiBuilder.OpenConfigUi -= OpenMainWindow;
        CommandManager.RemoveHandler("/emotevoice");
        fileDialog.Reset();
        windowSystem.RemoveWindow(window);
        glasswork?.Dispose();
        SaveConfiguration();
    }
}
