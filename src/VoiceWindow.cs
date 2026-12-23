using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace EmoteVoice;

internal sealed class VoiceWindow : Window
{
    private static readonly string[] ThemeNames = ["Eorzea", "Liquid", "Minimal", "Neutral", "Aurora", "Catppuccin", "Nord"];

    private readonly Plugin plugin;
    private readonly Configuration configuration;
    private readonly GlassworkBridge? glasswork;
    private string customName = "/simper";
    private string customGamePath = string.Empty;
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
        ImGui.TextWrapped("Crée ton pack en trois étapes : choisis une voix de personnage, ajoute un son aux événements que tu veux remplacer, puis ouvre « Exporter le mod ».");
        ImGui.Spacing();

        DrawVoiceBankCreator();
        ImGui.Spacing();
        ImGui.Separator();
        if (ImGui.CollapsingHeader("Remplacements personnalisés — avancé"))
            DrawCustomCreator();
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
            plugin.RemoveVoiceBank(bank);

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
        ImGui.TextDisabled($"{configuredCount} événement(s) activé(s) sur 16. Les autres sons resteront inchangés.");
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
        ImGui.TextDisabled("Quand tes associations sont prêtes, passe à l'onglet « Exporter le mod » pour créer ton mod Penumbra.");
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

    private void DrawVoiceSlots(VoiceBankProfile bank)
    {
        if (ImGui.BeginTable("EmoteVoice.EventGrid", 2, ImGuiTableFlags.SizingStretchSame | ImGuiTableFlags.BordersInnerV))
        {
            var slots = bank.Slots.OrderBy(slot => slot.Offset).ToList();
            for (var index = 0; index < slots.Count; index++)
            {
                if (index % 2 == 0)
                    ImGui.TableNextRow();
                ImGui.TableSetColumnIndex(index % 2);
                DrawVoiceSlotCard(bank, slots[index]);
            }
            ImGui.EndTable();
        }
    }

    private void DrawVoiceSlotCard(VoiceBankProfile bank, VoiceSlot slot)
    {
        ImGui.PushID($"bank-{configuration.SelectedVoiceBankIndex}-slot-{slot.Offset}");
        ImGui.BeginGroup();

        var enabled = slot.Enabled;
        if (ImGui.Checkbox("##enabled", ref enabled))
        {
            slot.Enabled = enabled;
            plugin.SaveConfiguration();
        }
        ImGui.SameLine();
        ImGui.TextColored(new Vector4(0.91f, 0.85f, 0.70f, 1f), $"{slot.Offset + 1:00}. {slot.Name}");

        var hasAudio = !string.IsNullOrWhiteSpace(slot.AudioPath) && File.Exists(slot.AudioPath);
        ImGui.TextDisabled(hasAudio ? Path.GetFileName(slot.AudioPath) : "Aucun son associé");
        if (ImGui.Button(hasAudio ? "Changer le son" : "Choisir un fichier audio", new Vector2(156, 0)))
            plugin.ChooseAudioFile(slot);
        if (hasAudio)
        {
            ImGui.SameLine();
            if (ImGui.SmallButton("Retirer"))
            {
                slot.AudioPath = string.Empty;
                slot.Enabled = false;
                plugin.SaveConfiguration();
            }
        }

        ImGui.EndGroup();
        ImGui.PopID();
    }

    private void DrawCustomCreator()
    {
        ImGui.TextColored(new Vector4(0.88f, 0.78f, 0.58f, 1f), "ACTIONS ET EXPRESSIONS — MODE AVANCÉ");
        ImGui.TextWrapped("Cette page est réservée aux remplacements dont tu connais déjà le chemin du fichier audio du jeu. Le nom d'une expression faciale (par exemple /simper ou /beam) ne suffit pas à retrouver sa ressource automatiquement.");

        ImGui.SetNextItemWidth(240f);
        ImGui.InputText("Nom de l'action", ref customName, 100);
        ImGui.SetNextItemWidth(540f);
        ImGui.InputText("Chemin SCD du jeu", ref customGamePath, 240);
        ImGui.TextDisabled("Exemples de noms : /simper, /beam, /content. Il faut le chemin .scd exact de la ressource.");
        if (ImGui.Button("Ajouter cette association"))
        {
            plugin.AddCustomTarget(customName, customGamePath);
            customGamePath = string.Empty;
        }

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Text("Associations personnalisées existantes");
        if (configuration.CustomTargets.Count == 0)
        {
            ImGui.TextDisabled("Aucune association avancée pour le moment.");
            return;
        }

        foreach (var target in configuration.CustomTargets.ToList())
        {
            ImGui.PushID(target.GamePath);
            var enabled = target.Enabled;
            if (ImGui.Checkbox("##active", ref enabled))
            {
                target.Enabled = enabled;
                plugin.SaveConfiguration();
            }
            ImGui.SameLine();
            ImGui.Text(target.Name);
            ImGui.TextDisabled(target.GamePath);
            ImGui.SameLine();
            if (ImGui.Button(string.IsNullOrWhiteSpace(target.AudioPath) ? "Choisir le son" : "Changer le son"))
                plugin.ChooseAudioFile(target);
            if (!string.IsNullOrWhiteSpace(target.AudioPath))
            {
                ImGui.SameLine();
                ImGui.TextDisabled(Path.GetFileName(target.AudioPath));
            }
            ImGui.SameLine();
            if (ImGui.SmallButton("Supprimer"))
                plugin.RemoveCustomTarget(target);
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
            ImGui.Text(item.Slot.Name);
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
            ImGui.PushID($"my-custom-{target.GamePath}");
            ImGui.Text(target.Name);
            ImGui.SameLine();
            ImGui.TextDisabled(Path.GetFileName(target.AudioPath));
            ImGui.SameLine();
            if (ImGui.SmallButton("Retirer##custom"))
            {
                target.AudioPath = string.Empty;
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
        var readyCustom = configuration.CustomTargets.Count(target => target.Enabled && !string.IsNullOrWhiteSpace(target.AudioPath));
        ImGui.Text($"Prêt à exporter : {readySlots + readyCustom} son(s) configuré(s).");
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
            var canExport = readySlots + readyCustom > 0 && profilesWithoutId.Count == 0 && outputReady && templateReady;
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
