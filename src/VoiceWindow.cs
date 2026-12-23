using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using Dalamud.Interface.Textures;

namespace EmoteVoice;

internal sealed class VoiceWindow : Window
{
    private static readonly string[] ThemeNames = ["Eorzea", "Liquid", "Minimal", "Neutral", "Aurora", "Catppuccin", "Nord"];

    private readonly Plugin plugin;
    private readonly Configuration configuration;
    private readonly GlassworkBridge? glasswork;
    private EmoteCatalog? catalog;
    private EmoteCatalog Catalog => catalog ??= new EmoteCatalog(Plugin.DataManager, plugin.LifetimeToken);
    private string emoteSearch = string.Empty;
    private string lastEmoteSearch = "\0";
    private IReadOnlyList<EmoteChoice> filteredChoices = Array.Empty<EmoteChoice>();
    private IReadOnlyList<EmoteChoice>? lastAvailableChoices;
    private int cachedVoiceBaseId = int.MinValue;
    private readonly HashSet<int> availableOffsets = new();
    private string modNameText = string.Empty;
    private string authorText = string.Empty;
    private string descriptionText = string.Empty;
    private string versionText = string.Empty;

    public bool UsesGlassBackground => Flags.HasFlag(ImGuiWindowFlags.NoBackground);

    public VoiceWindow(Plugin plugin, Configuration configuration, GlassworkBridge? glasswork)
        : base("EmoteVoice")
    {
        this.plugin = plugin;
        this.configuration = configuration;
        this.glasswork = glasswork;

        Size = new Vector2(940, 720);
        Flags = ImGuiWindowFlags.NoCollapse;
        BgAlpha = 1f;
        DisableWindowSounds = true;
        AllowPinning = true;
        AllowBackgroundBlur = true;
        if (glasswork?.IsAvailable == true && configuration.UseGlassBackground)
            Flags |= ImGuiWindowFlags.NoBackground;

        modNameText = configuration.ModName;
        authorText = configuration.Author;
        descriptionText = configuration.Description;
        versionText = configuration.ModVersion;
    }

    public void SetGlassBackground(bool enabled)
    {
        if (enabled && glasswork?.IsAvailable == true)
            Flags |= ImGuiWindowFlags.NoBackground;
        else
            Flags &= ~ImGuiWindowFlags.NoBackground;
    }

    public void DisableGlassBackground()
    {
        Flags &= ~ImGuiWindowFlags.NoBackground;
    }

    public override void Draw()
    {
        if (configuration.UseGlassBackground && glasswork?.IsAvailable == true)
            glasswork.DrawWindowBackground();
        else
            Flags &= ~ImGuiWindowFlags.NoBackground;

        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(20, 18));
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(10, 6));
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 6f);
        ImGui.PushStyleVar(ImGuiStyleVar.GrabRounding, 6f);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(10, 8));
        try
        {
            DrawHeader();
            ImGui.Spacing();

            if (ImGui.BeginTabBar("EmoteVoice.MainTabs"))
            {
                if (ImGui.BeginTabItem("Créer"))
                {
                    DrawCreateTab();
                    ImGui.EndTabItem();
                }

                if (ImGui.BeginTabItem("Exporter"))
                {
                    DrawExportTab();
                    ImGui.EndTabItem();
                }

                if (ImGui.BeginTabItem("Apparence"))
                {
                    DrawAppearanceTab();
                    ImGui.EndTabItem();
                }

                ImGui.EndTabBar();
            }

            ImGui.Spacing();
            ImGui.Separator();
            DrawStatus();
        }
        finally
        {
            ImGui.PopStyleVar(5);
        }
    }

    private static void DrawHeader()
    {
        ImGui.TextColored(new Vector4(0.94f, 0.72f, 0.36f, 1f), "EmoteVoice");
        ImGui.Separator();
    }

    private void DrawCreateTab()
    {
        DrawVoiceBankCreator();
        if (configuration.CustomTargets.Count > 0)
        {
            ImGui.Spacing();
            ImGui.Separator();
            DrawCustomCreator();
        }
        var bank = SelectedBank;
        if (bank != null)
        {
            ImGui.Spacing();
            DrawAddEmoteRow(bank);
        }
    }

    private void DrawVoiceBankCreator()
    {
        ImGui.Text("Voix du personnage");
        DrawVoiceBankSelector();

        var bank = SelectedBank;
        if (bank is null)
            return;

        if (ImGui.CollapsingHeader(bank.BaseId > 0 ? $"Paramètres de voix · ID {bank.BaseId}##voice-id" : "Paramètres de voix · ID à renseigner##voice-id"))
        {
            ImGui.SetNextItemWidth(300f);
            var bankName = bank.Name;
            if (ImGui.InputText("Nom du profil", ref bankName, 80))
            {
                bank.Name = bankName;
                plugin.SaveConfiguration();
            }
            ImGui.SetNextItemWidth(180f);
            var baseId = bank.BaseId;
            if (ImGui.InputInt("ID de banque", ref baseId))
            {
                bank.BaseId = Math.Clamp(baseId, 0, 99_999_999);
                if (configuration.SelectedVoiceBankIndex == 0)
                    configuration.VoiceBankBaseId = bank.BaseId;
                plugin.SaveConfiguration();
            }
            if (ImGui.IsItemHovered())
            {
                ImGui.BeginTooltip();
                ImGui.TextUnformatted("Identifiant de voix (race, genre, numéro). Nécessaire seulement aux remplacements de voix.");
                ImGui.EndTooltip();
            }
            if (ImGui.Button("+ Ajouter une voix"))
            {
                plugin.AddVoiceBank();
                return;
            }
            if (configuration.VoiceBanks.Count > 1)
            {
                ImGui.SameLine();
                if (ImGui.Button("Supprimer cette voix"))
                {
                    plugin.RemoveVoiceBank(bank);
                    return;
                }
            }
        }

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Text("Émotes personnalisées");
        DrawVoiceSlots(bank);
    }

    private void DrawVoiceBankSelector()
    {
        if (configuration.VoiceBanks.Count == 0)
            configuration.EnsureVoiceBanks();

        var index = Math.Clamp(configuration.SelectedVoiceBankIndex, 0, configuration.VoiceBanks.Count - 1);
        var preview = configuration.VoiceBanks[index].Name;
        ImGui.SetNextItemWidth(360f);
        if (ImGui.BeginCombo("Voix à personnaliser", preview))
        {
            for (var candidate = 0; candidate < configuration.VoiceBanks.Count; candidate++)
            {
                var selected = candidate == index;
                if (ImGui.Selectable(configuration.VoiceBanks[candidate].Name, selected))
                {
                    configuration.SelectedVoiceBankIndex = candidate;
                    plugin.SaveConfiguration();
                }
                if (selected)
                    ImGui.SetItemDefaultFocus();
            }
            ImGui.EndCombo();
        }


    }

    // Slots remain the stable bank-addressed model used by the exporter;
    // only user-selected (or previously configured) rows are drawn.
    private void DrawVoiceSlots(VoiceBankProfile bank)
    {
        foreach (var slot in bank.Slots)
        {
            if (!slot.VisibleInEditor && !slot.Enabled && string.IsNullOrWhiteSpace(slot.AudioPath))
                continue;
            DrawVoiceSlotRow(slot);
        }
    }

    private void DrawVoiceSlotRow(VoiceSlot slot)
    {
        ImGui.PushID($"bank-{configuration.SelectedVoiceBankIndex}-slot-{slot.Offset}");
        DrawSelectedEmote(Catalog.ForVoiceOffset(slot.Offset), slot.Name);
        ImGui.SameLine();
        var hasAudio = !string.IsNullOrWhiteSpace(slot.AudioPath);
        if (ImGui.Button(hasAudio ? "Changer le son" : "Choisir un fichier audio"))
            plugin.ChooseAudioFile(slot);
        ImGui.SameLine();
        ImGui.TextDisabled(hasAudio ? Path.GetFileName(slot.AudioPath) : "Aucun son associé");
        if (hasAudio && !slot.Enabled)
        {
            ImGui.SameLine();
            if (ImGui.SmallButton("Réinclure"))
            {
                slot.Enabled = true;
                plugin.SaveConfiguration();
            }
        }
        ImGui.SameLine();
        if (ImGui.SmallButton("Retirer"))
        {
            slot.AudioPath = string.Empty;
            slot.Enabled = false;
            slot.VisibleInEditor = false;
            plugin.SaveConfiguration();
        }
        ImGui.Separator();
        ImGui.PopID();
    }

    private void RefreshAvailableVoiceOffsets(int baseId)
    {
        if (cachedVoiceBaseId == baseId) return;
        cachedVoiceBaseId = baseId;
        availableOffsets.Clear();
        for (var offset = 0; offset < 14; offset++)
        {
            // A profile without a base ID can still be prepared; export requires it.
            if (baseId <= 0 || Plugin.DataManager.FileExists($"sound/voice/vo_emote/{baseId + offset}.scd"))
                availableOffsets.Add(offset);
        }
    }

    private static bool TryGetIcon(EmoteChoice? choice, out ImTextureID handle)
    {
        handle = default;
        if (choice == null || choice.IconId == 0) return false;
        // The shared provider owns the texture. Use it for this frame only.
        if (!Plugin.TextureProvider.TryGetFromGameIcon(new GameIconLookup { IconId = choice.IconId }, out var shared)
                || shared == null || !shared.TryGetWrap(out var texture, out _) || texture == null)
            return false;
        handle = texture.Handle;
        return true;
    }

    private void DrawIconTooltip(EmoteChoice choice)
    {
        if (!ImGui.IsItemHovered()) return;
        ImGui.BeginTooltip();
        ImGui.TextUnformatted(choice.Label);
        ImGui.TextDisabled(EmoteCatalog.HasKnownVoice(choice) ? "Remplacer la voix" :
            Catalog.FindInjectionTimeline(choice.RowId) != null ? "Ajouter un son (expérimental)" : "Remplacer un son");
        ImGui.EndTooltip();
    }

    private void DrawSelectedEmote(EmoteChoice? choice, string fallback)
    {
        if (TryGetIcon(choice, out var handle))
        {
            ImGui.Image(handle, new Vector2(32, 32));
            DrawIconTooltip(choice!);
        }
        else
            ImGui.TextUnformatted(fallback);
    }

    private bool DrawEmoteIconButton(EmoteChoice choice)
    {
        var clicked = TryGetIcon(choice, out var handle)
            ? ImGui.ImageButton(handle, new Vector2(40, 40))
            : ImGui.Button(choice.IconId == 0 ? "?" : "…", new Vector2(60, 52));
        DrawIconTooltip(choice);
        return clicked;
    }

    private void DrawAddEmoteRow(VoiceBankProfile bank)
    {
        if (Catalog.LoadError != null)
            ImGui.TextWrapped("Catalogue du jeu partiellement indisponible. Les entrées vocales connues restent disponibles.");
        ImGui.SetNextItemWidth(Math.Min(540f, ImGui.GetContentRegionAvail().X));
        EmoteChoice? picked = null;
        if (ImGui.BeginCombo("##new-emote", "+ Ajouter une émote"))
        {
            ImGui.SetNextItemWidth(-1);
            ImGui.InputText("##emote-search", ref emoteSearch, 120);
            var available = Catalog.AvailableChoices;
            if (lastEmoteSearch != emoteSearch || !ReferenceEquals(available, lastAvailableChoices))
            {
                lastEmoteSearch = emoteSearch;
                lastAvailableChoices = available;
                filteredChoices = available.Where(c => EmoteCatalog.Matches(c, emoteSearch)).ToArray();
            }

            ImGui.TextDisabled("Recherche par nom ou commande (/mdr, /laugh, ...)");
            if (Catalog.IsScanning)
                ImGui.TextDisabled($"Analyse audio : {Catalog.ScannedCount}/{Catalog.ScanTotal}");
            RefreshAvailableVoiceOffsets(bank.BaseId);
            var usedOffsets = bank.Slots.Where(slot => slot.VisibleInEditor || slot.Enabled || !string.IsNullOrWhiteSpace(slot.AudioPath))
                .Select(slot => slot.Offset).ToHashSet();
            var usedRows = configuration.CustomTargets.Where(t => t.EmoteRowId != 0).Select(t => t.EmoteRowId).ToHashSet();
            var columns = Math.Clamp((int)(ImGui.GetContentRegionAvail().X / 72f), 1, 8);
            var offered = 0;
            if (ImGui.BeginTable("##emote-icons", columns, ImGuiTableFlags.SizingFixedFit))
            {
                foreach (var choice in filteredChoices)
                {
                    if (choice.VoiceOffset is int offset && EmoteCatalog.HasKnownVoice(choice))
                    {
                        if (usedOffsets.Contains(offset) || !availableOffsets.Contains(offset)) continue;
                    }
                    else if (usedRows.Contains(choice.RowId))
                        continue;

                    if (offered % columns == 0) ImGui.TableNextRow();
                    ImGui.TableSetColumnIndex(offered % columns);
                    offered++;
                    ImGui.PushID($"emote-{choice.RowId}-{choice.VoiceOffset}");
                    if (DrawEmoteIconButton(choice)) picked = choice;
                    ImGui.PopID();
                    if (picked != null) break;
                }
                ImGui.EndTable();
            }
            if (offered == 0) ImGui.TextDisabled(Catalog.IsScanning ? "Recherche des sons en cours…" : "Aucune émote audio disponible.");
            if (picked != null) ImGui.CloseCurrentPopup();
            ImGui.EndCombo();
        }
        if (picked == null) return;

        if (picked.VoiceOffset is int selectedOffset && EmoteCatalog.HasKnownVoice(picked))
        {
            var slot = bank.Slots.First(s => s.Offset == selectedOffset);
            slot.VisibleInEditor = true;
            slot.Name = picked.Label;
            plugin.SaveConfiguration();
            plugin.ChooseAudioFile(slot);
        }
        else
        {
            var candidates = Catalog.FindSoundCandidates(picked.RowId);
            var timeline = Catalog.FindInjectionTimeline(picked.RowId);
            if (candidates.Length == 0 && timeline == null) return;
            var target = plugin.AddEmoteTarget(picked, candidates.Length == 1 ? candidates[0] : string.Empty, timeline ?? "");
            // Multiple existing sounds need an explicit choice; do not guess the resource.
            if (candidates.Length <= 1) plugin.ChooseAudioFile(target);
        }
        emoteSearch = string.Empty;
    }

    private void DrawCustomCreator()
    {
        ImGui.Text("Sons indépendants de la voix");
        foreach (var target in configuration.CustomTargets.ToList())
        {
            ImGui.PushID(target.EditorId.ToString());
            DrawSelectedEmote(Catalog.ForRowId(target.EmoteRowId), target.Name);
            ImGui.SameLine();
            var hasAudio = !string.IsNullOrWhiteSpace(target.AudioPath);
            if (ImGui.Button(hasAudio ? "Changer le son" : "Choisir un fichier audio"))
                plugin.ChooseAudioFile(target);
            ImGui.SameLine();
            ImGui.TextDisabled(hasAudio ? Path.GetFileName(target.AudioPath) : "Aucun son associé");
            if (hasAudio && !target.Enabled)
            {
                ImGui.SameLine();
                if (ImGui.SmallButton("Réinclure"))
                {
                    target.Enabled = true;
                    plugin.SaveConfiguration();
                }
            }
            ImGui.SameLine();
            if (ImGui.SmallButton("Retirer"))
            {
                plugin.RemoveCustomTarget(target);
                ImGui.PopID();
                continue;
            }

            if (!string.IsNullOrEmpty(target.TimelinePath))
                ImGui.TextDisabled("Ajout d'un son — expérimental");
            else
            {
                var candidates = Catalog.FindSoundCandidates(target.EmoteRowId);
                if (candidates.Length > 1 || (candidates.Length == 1 && string.IsNullOrEmpty(target.GamePath)))
                {
                    ImGui.SetNextItemWidth(Math.Min(540f, ImGui.GetContentRegionAvail().X));
                    if (ImGui.BeginCombo("##detected-scd", string.IsNullOrWhiteSpace(target.GamePath) ? "Choisir un son du jeu" : target.GamePath))
                    {
                        foreach (var candidate in candidates)
                            if (ImGui.Selectable(candidate, string.Equals(candidate, target.GamePath, StringComparison.OrdinalIgnoreCase)))
                            {
                                target.GamePath = candidate;
                                plugin.SaveConfiguration();
                            }
                        ImGui.EndCombo();
                    }
                }
                // Compatibility for incomplete/explicit manual targets from older versions.
                if (target.EmoteRowId == 0 || (!Catalog.IsScanning && candidates.Length == 0 && string.IsNullOrEmpty(target.GamePath)))
                {
                    if (ImGui.CollapsingHeader("Ancienne association — chemin SCD"))
                    {
                        var path = target.GamePath;
                        ImGui.SetNextItemWidth(Math.Min(540f, ImGui.GetContentRegionAvail().X));
                        if (ImGui.InputText("##legacy-path", ref path, 512))
                        {
                            target.GamePath = path.Replace('\\', '/');
                            plugin.SaveConfiguration();
                        }
                    }
                }
            }
            ImGui.Separator();
            ImGui.PopID();
        }
    }

    private void DrawExportTab()
    {
        if (ImGui.CollapsingHeader("Nom et informations du mod", ImGuiTreeNodeFlags.DefaultOpen))
        {
            modNameText = DrawTextSetting("Nom du mod", modNameText, value => configuration.ModName = value, 120);
            authorText = DrawTextSetting("Auteur", authorText, value => configuration.Author = value, 100);
            descriptionText = DrawTextSetting("Description", descriptionText, value => configuration.Description = value, 240);
            versionText = DrawTextSetting("Version", versionText, value => configuration.ModVersion = value, 24);
        }

        ImGui.Separator();
        DrawPathSetting("Dossier de sortie", configuration.OutputDirectory, "Parcourir…", plugin.ChooseOutputDirectory);

        ImGui.Separator();
        DrawPathSetting("Modèle MSADPCM.bin", configuration.ScdTemplatePath, "Choisir…", plugin.ChooseScdTemplate);
        DrawPathSetting("FFmpeg (facultatif)", string.IsNullOrWhiteSpace(configuration.FfmpegPath) ? "Détection automatique via PATH" : configuration.FfmpegPath, "Choisir…", plugin.ChooseFfmpeg);

        ImGui.Separator();
        var readySlots = configuration.VoiceBanks.Sum(bank => bank.Slots.Count(slot => slot.Enabled && !string.IsNullOrWhiteSpace(slot.AudioPath)));
        var activeCustom = configuration.CustomTargets.Where(target => target.Enabled && !string.IsNullOrWhiteSpace(target.AudioPath)).ToList();
        var invalidCustom = activeCustom.Where(target => !ModGenerator.IsSafeGameSoundPath(target.GamePath.Trim())).ToList();
        var readyCustom = activeCustom.Count - invalidCustom.Count;
        ImGui.Text($"Prêt à exporter : {readySlots + readyCustom} son(s) configuré(s).");
        if (invalidCustom.Count > 0)
            ImGui.TextWrapped($"Ressource SCD manquante ou invalide : {string.Join(", ", invalidCustom.Select(target => target.Name))}.");
        var profilesWithoutId = configuration.VoiceBanks
            .Where(bank => bank.Slots.Any(slot => slot.Enabled && !string.IsNullOrWhiteSpace(slot.AudioPath)) && bank.BaseId <= 0)
            .Select(bank => bank.Name)
            .ToList();
        if (profilesWithoutId.Count > 0)
            ImGui.TextWrapped($"Identifiant manquant pour : {string.Join(", ", profilesWithoutId)}. Ouvre « Créer » et renseigne l’ID de voix concerné.");

        var outputReady = Directory.Exists(configuration.OutputDirectory);
        var templateReady = File.Exists(configuration.ScdTemplatePath);
        if (!outputReady || !templateReady)
            ImGui.TextDisabled("Renseigne le dossier Penumbra et le modèle MSADPCM.bin.");
        if (activeCustom.Any(t => !string.IsNullOrEmpty(t.TimelinePath)))
            ImGui.TextWrapped("Ajout de son expérimental : le mod contient aussi une timeline TMB. Teste-le seul dans Penumbra avant de le synchroniser.");

        ImGui.Spacing();
        if (plugin.IsGenerating)
        {
            ImGui.Text("Création du mod en cours… Ne ferme pas le jeu.");
        }
        else
        {
            var canExport = readySlots + readyCustom > 0 && profilesWithoutId.Count == 0 && invalidCustom.Count == 0 && outputReady && templateReady;
            if (!canExport) ImGui.BeginDisabled();
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.29f, 0.48f, 0.34f, 1f));
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.35f, 0.56f, 0.40f, 1f));
            if (ImGui.Button("Créer mon mod Penumbra", new Vector2(260, 38)))
                plugin.ExportModFromUi();
            ImGui.PopStyleColor(2);
            if (!canExport) ImGui.EndDisabled();
        }
    }

    private string DrawTextSetting(string label, string currentValue, Action<string> setter, int maxLength)
    {
        ImGui.SetNextItemWidth(430f);
        var value = currentValue;
        if (ImGui.InputText(label, ref value, maxLength))
        {
            setter(value);
            plugin.SaveConfiguration();
        }
        return value;
    }

    private static void DrawPathSetting(string label, string path, string buttonLabel, Action choose)
    {
        ImGui.Text(label);
        ImGui.TextDisabled(string.IsNullOrWhiteSpace(path) ? "Non configuré" : path);
        ImGui.SameLine();
        if (ImGui.Button(buttonLabel + "##" + label))
            choose();
        ImGui.Spacing();
    }

    private void DrawAppearanceTab()
    {
        ImGui.TextWrapped("Pour une interface lisible, le fond opaque Dalamud est utilisé par défaut. Le fond Glasswork est facultatif.");
        var useGlass = configuration.UseGlassBackground;
        if (ImGui.Checkbox("Activer le fond Glasswork (expérimental)", ref useGlass))
            plugin.SetGlassBackground(useGlass);
        if (glasswork?.IsAvailable != true)
            ImGui.TextDisabled("Glasswork indisponible : fond classique utilisé.");
        ImGui.SetNextItemWidth(260f);
        if (ImGui.BeginCombo("Thème Glasswork", configuration.UiTheme))
        {
            foreach (var theme in ThemeNames)
            {
                var selected = string.Equals(configuration.UiTheme, theme, StringComparison.OrdinalIgnoreCase);
                if (ImGui.Selectable(theme, selected))
                    plugin.SetTheme(theme);
                if (selected)
                    ImGui.SetItemDefaultFocus();
            }
            ImGui.EndCombo();
        }

        ImGui.Spacing();
        ImGui.TextDisabled(glasswork?.IsAvailable == true
            ? "Glasswork disponible. Le fond Glasswork est optionnel ; les contrôles restent ImGui et ne suivent pas tous les thèmes."
            : "Glasswork n'a pas pu démarrer : EmoteVoice utilise son interface Dalamud standard sans bloquer le plugin.");
        ImGui.TextWrapped("Le thème Eorzea reprend l'ambiance de FFXIV. Liquid utilise davantage de surfaces vitrées. Minimal privilégie les panneaux discrets.");
    }

    private void DrawStatus()
    {
        var status = plugin.Status;
        ImGui.TextColored(new Vector4(0.78f, 0.80f, 0.83f, 1f), "ÉTAT");
        ImGui.SameLine();
        ImGui.TextWrapped(status);
    }

    internal string DescribeEmote(string query) => Catalog.Describe(query);

    private VoiceBankProfile? SelectedBank
    {
        get
        {
            if (configuration.VoiceBanks.Count == 0)
                return null;
            var index = Math.Clamp(configuration.SelectedVoiceBankIndex, 0, configuration.VoiceBanks.Count - 1);
            return configuration.VoiceBanks[index];
        }
    }
}
