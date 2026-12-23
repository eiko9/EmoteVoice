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
    private bool addingRow = true;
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
                if (ImGui.BeginTabItem("1 · Créer"))
                {
                    DrawCreateTab();
                    ImGui.EndTabItem();
                }

                if (ImGui.BeginTabItem("2 · Bibliothèque"))
                {
                    DrawMySoundsTab();
                    ImGui.EndTabItem();
                }

                if (ImGui.BeginTabItem("3 · Exporter"))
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
        ImGui.TextColored(new Vector4(0.94f, 0.72f, 0.36f, 1f), "EMOTEVOICE");
        ImGui.SameLine();
        ImGui.TextDisabled("VOICE PACK STUDIO");
        ImGui.SameLine();
        ImGui.TextDisabled("·");
        ImGui.SameLine();
        ImGui.TextDisabled("Créateur de mods audio Penumbra");
        ImGui.Separator();
    }

    private void DrawCreateTab()
    {
        ImGui.TextWrapped("Choisis ta voix, ajoute uniquement les émotes à personnaliser, puis exporte ton mod Penumbra.");
        ImGui.Spacing();

        DrawVoiceBankCreator();
        if (configuration.CustomTargets.Count > 0)
        {
            ImGui.Spacing();
            ImGui.Separator();
            DrawCustomCreator();
        }
    }

    private void DrawVoiceBankCreator()
    {
        ImGui.TextColored(new Vector4(0.88f, 0.78f, 0.58f, 1f), "ÉTAPE 1 — VOIX DU PERSONNAGE");
        ImGui.TextWrapped("Un profil correspond à une voix précise du jeu : race, genre et numéro de voix. Tu peux créer plusieurs profils pour produire un mod qui remplace plusieurs voix.");
        DrawVoiceBankSelector();

        var bank = SelectedBank;
        if (bank is null)
            return;

        ImGui.Spacing();
        ImGui.SetNextItemWidth(360f);
        var bankName = bank.Name;
        if (ImGui.InputText("Nom de la voix (ex. Viera — Femme — Voix 1)", ref bankName, 80))
        {
            bank.Name = bankName;
            plugin.SaveConfiguration();
        }
        ImGui.SameLine();
        if (configuration.VoiceBanks.Count > 1 && ImGui.Button("Supprimer cette voix"))
        {
            plugin.RemoveVoiceBank(bank);
            return;
        }

        var bankIdReady = bank.BaseId > 0;
        ImGui.TextColored(bankIdReady ? new Vector4(0.42f, 0.78f, 0.52f, 1f) : new Vector4(0.92f, 0.69f, 0.33f, 1f),
            bankIdReady ? "Ciblage technique configuré" : "Ciblage technique à configurer avant l'export");
        if (ImGui.CollapsingHeader("Paramètres avancés — identifiant de la voix"))
        {
            ImGui.TextWrapped("L'ID de banque est l'identifiant interne utilisé par FFXIV. Il dépend de la race, du genre et du numéro de voix. Il n'est jamais deviné automatiquement : vérifie-le dans ta source de référence avant de l'entrer.");
            ImGui.SetNextItemWidth(180f);
            var baseId = bank.BaseId;
            if (ImGui.InputInt("ID de base", ref baseId))
            {
                bank.BaseId = Math.Clamp(baseId, 0, 99_999_999);
                if (configuration.SelectedVoiceBankIndex == 0)
                    configuration.VoiceBankBaseId = bank.BaseId;
                plugin.SaveConfiguration();
            }
            ImGui.SameLine();
            ImGui.TextDisabled("Le numéro du premier événement est ajouté automatiquement.");
        }

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.TextColored(new Vector4(0.88f, 0.78f, 0.58f, 1f), "ÉTAPE 2 — SONS À REMPLACER");
        var configuredCount = bank.Slots.Count(slot => slot.Enabled && !string.IsNullOrWhiteSpace(slot.AudioPath));
        ImGui.TextDisabled($"{configuredCount} événement(s) activé(s) pour cette voix.");
        if (ImGui.SmallButton("Tout décocher"))
        {
            foreach (var slot in bank.Slots) slot.Enabled = false;
            plugin.SaveConfiguration();
        }
        ImGui.SameLine();
        if (ImGui.SmallButton("Activer les sons associés"))
        {
            foreach (var slot in bank.Slots) slot.Enabled = !string.IsNullOrWhiteSpace(slot.AudioPath);
            plugin.SaveConfiguration();
        }
        DrawVoiceSlots(bank);
        ImGui.Spacing();
        DrawAddEmoteRow(bank);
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

        ImGui.SameLine();
        if (ImGui.Button("+ Ajouter une voix"))
            plugin.AddVoiceBank();
        if (configuration.VoiceBanks.Count > 1)
        {
            ImGui.SameLine();
            ImGui.TextDisabled($"{configuration.VoiceBanks.Count} profils");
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
        var enabled = slot.Enabled;
        if (ImGui.Checkbox("##enabled", ref enabled))
        {
            slot.Enabled = enabled;
            plugin.SaveConfiguration();
        }
        ImGui.SameLine();
        DrawSelectedEmote(Catalog.ForVoiceOffset(slot.Offset), slot.Name);
        ImGui.SameLine();
        ImGui.TextDisabled("Voix du personnage");

        var hasAudio = !string.IsNullOrWhiteSpace(slot.AudioPath);
        if (ImGui.Button(hasAudio ? "Changer le son" : "Choisir un fichier audio"))
            plugin.ChooseAudioFile(slot);
        ImGui.SameLine();
        ImGui.TextDisabled(hasAudio ? Path.GetFileName(slot.AudioPath) : "Aucun son associé");
        ImGui.SameLine();
        if (ImGui.SmallButton("Supprimer la ligne"))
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

    private static void DrawIconTooltip(EmoteChoice choice)
    {
        if (!ImGui.IsItemHovered()) return;
        ImGui.BeginTooltip();
        ImGui.TextUnformatted(choice.Label);
        ImGui.TextDisabled(EmoteCatalog.HasKnownVoice(choice) ? "Voix du personnage" : "Ressource SCD directe");
        ImGui.EndTooltip();
    }

    private static void DrawSelectedEmote(EmoteChoice? choice, string fallback)
    {
        if (TryGetIcon(choice, out var handle))
        {
            ImGui.Image(handle, new Vector2(32, 32));
            DrawIconTooltip(choice!);
        }
        else
            ImGui.TextUnformatted(fallback);
    }

    private static bool DrawEmoteIconButton(EmoteChoice choice)
    {
        var clicked = TryGetIcon(choice, out var handle)
            ? ImGui.ImageButton(handle, new Vector2(40, 40))
            : ImGui.Button(choice.IconId == 0 ? "?" : "…", new Vector2(60, 52));
        DrawIconTooltip(choice);
        return clicked;
    }

    private void DrawAddEmoteRow(VoiceBankProfile bank)
    {
        if (ImGui.Button("+ Ajouter une ligne"))
        {
            addingRow = true;
            emoteSearch = string.Empty;
        }
        if (ImGui.CollapsingHeader("Chemin SCD manuel (avancé)"))
        {
            if (ImGui.SmallButton("Ajouter un SCD manuel"))
                plugin.AddManualTarget();
        }
        if (!addingRow) return;

        if (Catalog.LoadError != null)
            ImGui.TextWrapped("Catalogue du jeu partiellement indisponible. Les entrées vocales connues restent disponibles.");
        ImGui.SetNextItemWidth(Math.Min(540f, ImGui.GetContentRegionAvail().X));
        EmoteChoice? picked = null;
        if (ImGui.BeginCombo("##new-emote", "Sélectionner une émote"))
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
        ImGui.SameLine();
        if (ImGui.SmallButton("Annuler"))
            addingRow = false;
        if (picked == null) return;

        if (picked.VoiceOffset is int selectedOffset && EmoteCatalog.HasKnownVoice(picked))
        {
            var slot = bank.Slots.First(s => s.Offset == selectedOffset);
            slot.VisibleInEditor = true;
            slot.Name = picked.Label;
            plugin.SaveConfiguration();
        }
        else
        {
            var candidates = Catalog.FindSoundCandidates(picked.RowId);
            if (candidates.Length == 0) return;
            plugin.AddEmoteTarget(picked, candidates.Length == 1 ? candidates[0] : string.Empty);
        }
        addingRow = false;
    }

    private void DrawCustomCreator()
    {
        ImGui.Text("Ressources SCD directes");
        ImGui.TextWrapped("Ces sons sont indépendants du profil de voix. Une ressource SCD peut être partagée entre plusieurs animations.");
        foreach (var target in configuration.CustomTargets.ToList())
        {
            ImGui.PushID(target.EditorId.ToString());
            var enabled = target.Enabled;
            if (ImGui.Checkbox("##active", ref enabled))
            {
                target.Enabled = enabled;
                plugin.SaveConfiguration();
            }
            ImGui.SameLine();
            DrawSelectedEmote(Catalog.ForRowId(target.EmoteRowId), target.Name);
            ImGui.SameLine();
            if (ImGui.SmallButton("Supprimer la ligne"))
            {
                plugin.RemoveCustomTarget(target);
                ImGui.PopID();
                continue;
            }

            if (target.EmoteRowId == 0)
            {
                var name = target.Name;
                ImGui.SetNextItemWidth(Math.Min(500f, ImGui.GetContentRegionAvail().X));
                if (ImGui.InputText("Nom de l’action", ref name, 120))
                {
                    target.Name = name;
                    plugin.SaveConfiguration();
                }
            }
            else
            {
                var candidates = Catalog.FindSoundCandidates(target.EmoteRowId);
                if (Catalog.IsScanning && string.IsNullOrWhiteSpace(target.GamePath))
                    ImGui.TextDisabled("Analyse des ressources audio en cours…");
                else if (candidates.Length == 0 && string.IsNullOrWhiteSpace(target.GamePath))
                    ImGui.TextDisabled("Aucun SCD direct détecté. Ancienne association conservée ; indique un chemin vérifié ou retire la ligne.");
                else if (candidates.Length > 0)
                {
                    ImGui.SetNextItemWidth(Math.Min(540f, ImGui.GetContentRegionAvail().X));
                    if (ImGui.BeginCombo("##detected-scd", string.IsNullOrWhiteSpace(target.GamePath) ? "Choisir une ressource détectée" : target.GamePath))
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
            }

            var path = target.GamePath;
            ImGui.SetNextItemWidth(Math.Min(540f, ImGui.GetContentRegionAvail().X));
            if (ImGui.InputText("Chemin SCD", ref path, 512))
            {
                target.GamePath = path.Replace('\\', '/');
                plugin.SaveConfiguration();
            }
            if (!ModGenerator.IsSafeGameSoundPath(target.GamePath.Trim()))
                ImGui.TextDisabled("Ressource SCD à renseigner avant l’export.");

            var hasAudio = !string.IsNullOrWhiteSpace(target.AudioPath);
            if (ImGui.Button(hasAudio ? "Changer le son" : "Choisir un fichier audio"))
                plugin.ChooseAudioFile(target);
            ImGui.SameLine();
            ImGui.TextDisabled(hasAudio ? Path.GetFileName(target.AudioPath) : "Aucun son associé");
            ImGui.Separator();
            ImGui.PopID();
        }
    }

    private void DrawMySoundsTab()
    {
        var configuredSlots = configuration.VoiceBanks
            .SelectMany(bank => bank.Slots.Select(slot => (Bank: bank, Slot: slot)))
            .Where(item => !string.IsNullOrWhiteSpace(item.Slot.AudioPath))
            .ToList();
        var configuredCustom = configuration.CustomTargets.Where(target => !string.IsNullOrWhiteSpace(target.AudioPath)).ToList();
        ImGui.TextColored(new Vector4(0.88f, 0.78f, 0.58f, 1f), $"{configuredSlots.Count + configuredCustom.Count} remplacement(s) configuré(s)");
        ImGui.TextWrapped("Cette page récapitule tes associations. Décoche une entrée dans son profil pour l'exclure de l'export, ou retire simplement son fichier audio.");
        ImGui.Separator();

        if (configuredSlots.Count == 0 && configuredCustom.Count == 0)
        {
            ImGui.TextDisabled("Ta bibliothèque est vide. Va dans « Créer un remplacement » pour commencer.");
            return;
        }

        foreach (var item in configuredSlots)
        {
            ImGui.PushID($"my-{item.Bank.Name}-{item.Slot.Offset}");
            DrawSelectedEmote(Catalog.ForVoiceOffset(item.Slot.Offset), item.Slot.Name);
            ImGui.SameLine();
            ImGui.TextDisabled(item.Bank.Name);
            ImGui.TextDisabled(Path.GetFileName(item.Slot.AudioPath));
            ImGui.SameLine();
            if (ImGui.SmallButton("Retirer##voice"))
            {
                item.Slot.AudioPath = string.Empty;
                item.Slot.Enabled = false;
                plugin.SaveConfiguration();
            }
            ImGui.Separator();
            ImGui.PopID();
        }

        foreach (var target in configuredCustom)
        {
            ImGui.PushID($"my-custom-{target.EditorId}");
            DrawSelectedEmote(Catalog.ForRowId(target.EmoteRowId), target.Name);
            ImGui.SameLine();
            ImGui.TextDisabled(Path.GetFileName(target.AudioPath));
            ImGui.SameLine();
            if (ImGui.SmallButton("Retirer##custom"))
            {
                target.AudioPath = string.Empty;
                target.Enabled = false;
                plugin.SaveConfiguration();
            }
            ImGui.Separator();
            ImGui.PopID();
        }
    }

    private void DrawExportTab()
    {
        ImGui.TextColored(new Vector4(0.88f, 0.78f, 0.58f, 1f), "ÉTAPE 3 — CRÉER LE MOD PENUMBRA");
        ImGui.TextWrapped("Cette configuration se fait une seule fois. EmoteVoice va convertir tes fichiers audio, fabriquer les SCD et créer un dossier de mod que Penumbra pourra reconnaître.");
        ImGui.Spacing();

        if (ImGui.CollapsingHeader("Nom et informations du mod", ImGuiTreeNodeFlags.DefaultOpen))
        {
            modNameText = DrawTextSetting("Nom du mod", modNameText, value => configuration.ModName = value, 120);
            authorText = DrawTextSetting("Auteur", authorText, value => configuration.Author = value, 100);
            descriptionText = DrawTextSetting("Description", descriptionText, value => configuration.Description = value, 240);
            versionText = DrawTextSetting("Version", versionText, value => configuration.ModVersion = value, 24);
        }

        ImGui.Separator();
        ImGui.Text("1. Choisis le dossier de sortie Penumbra");
        ImGui.TextDisabled("Sélectionne le dossier racine dans lequel tu ranges tes mods Penumbra.");
        DrawPathSetting("Dossier de sortie", configuration.OutputDirectory, "Parcourir…", plugin.ChooseOutputDirectory);

        ImGui.Separator();
        ImGui.Text("2. Configure le convertisseur audio (une seule fois)");
        ImGui.TextDisabled("Le fichier MSADPCM.bin provient de Voice Pack Creator. FFmpeg peut être laissé vide s'il est déjà dans le PATH Windows.");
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
            ImGui.TextWrapped($"Identifiant manquant pour : {string.Join(", ", profilesWithoutId)}. Ouvre « Créer un remplacement » puis « Paramètres avancés » sur chaque voix concernée.");

        var outputReady = Directory.Exists(configuration.OutputDirectory);
        var templateReady = File.Exists(configuration.ScdTemplatePath);
        DrawCheck(outputReady, "Dossier Penumbra configuré");
        DrawCheck(templateReady, "Modèle MSADPCM.bin sélectionné");
        ImGui.TextDisabled("FFmpeg vide = utilisation de ffmpeg.exe déjà présent dans le PATH Windows.");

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

    private static void DrawCheck(bool success, string label)
    {
        ImGui.TextColored(success ? new Vector4(0.42f, 0.78f, 0.52f, 1f) : new Vector4(0.90f, 0.68f, 0.35f, 1f), success ? "✓" : "○");
        ImGui.SameLine();
        ImGui.Text(label);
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
