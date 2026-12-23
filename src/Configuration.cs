using Dalamud.Configuration;

namespace EmoteVoice;

internal sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 7;
    public string ModName { get; set; } = "EmoteVoice - Voice pack";
    public string Author { get; set; } = "EmoteVoice";
    public string Description { get; set; } = "Custom FFXIV voice and emote SFX.";
    public string ModVersion { get; set; } = "1.0";
    public string OutputDirectory { get; set; } = string.Empty;
    public string FfmpegPath { get; set; } = string.Empty;
    public string ScdTemplatePath { get; set; } = string.Empty;

    // Kept for backward compatibility with 0.2.x configuration files.
    public int VoiceBankBaseId { get; set; }
    public List<VoiceSlot> VoiceSlots { get; set; } = CreateDefaultSlots();

    // New model: repeated legacy event rows become separate character-voice profiles.
    public List<VoiceBankProfile> VoiceBanks { get; set; } = new();
    public int SelectedVoiceBankIndex { get; set; }
    public string UiTheme { get; set; } = "Eorzea";
    public bool UseGlassBackground { get; set; } = false; // Solid Dalamud window by default for readability.
    public List<CustomSoundTarget> CustomTargets { get; set; } = new();

    public static List<VoiceSlot> CreateDefaultSlots() => new()
    {
        new() { Offset = 0, Name = "Surprise" },
        new() { Offset = 1, Name = "Colère" },
        new() { Offset = 2, Name = "Fureur" },
        new() { Offset = 3, Name = "Acclamation" },
        new() { Offset = 4, Name = "Sommeil" },
        new() { Offset = 5, Name = "Exaspération" },
        new() { Offset = 6, Name = "Étonnement / Huh" },
        new() { Offset = 7, Name = "Ricanement" },
        new() { Offset = 8, Name = "Rire" },
        new() { Offset = 9, Name = "Non" },
        new() { Offset = 10, Name = "Étirement" },
        new() { Offset = 11, Name = "Contrariété" },
        new() { Offset = 12, Name = "Oui" },
        new() { Offset = 13, Name = "Joie" },
        new() { Offset = 14, Name = "Événement vocal 15" },
        new() { Offset = 15, Name = "Événement vocal 16" },
    };

    /// <summary>
    /// Migrates the old flat slot list to one profile per repeated set of offsets.
    /// For example, three copies of offsets 0-15 become three voice profiles.
    /// Existing audio paths are preserved; bank IDs are never guessed.
    /// </summary>
    public void EnsureVoiceBanks()
    {
        VoiceSlots ??= CreateDefaultSlots();
        VoiceBanks ??= new List<VoiceBankProfile>();
        CustomTargets ??= new List<CustomSoundTarget>();
        // Remove only empty legacy placeholders; never discard an associated sound/path.
        CustomTargets.RemoveAll(t => t.EmoteRowId == 0 && string.IsNullOrWhiteSpace(t.GamePath)
            && string.IsNullOrWhiteSpace(t.AudioPath) && string.IsNullOrWhiteSpace(t.TimelinePath));

        // Keep existing choices on upgrades. Only new slots default to disabled.

        if (VoiceBanks.Count > 0)
        {
            foreach (var bank in VoiceBanks)
            {
                bank.Name = string.IsNullOrWhiteSpace(bank.Name) ? "Profil de voix" : bank.Name;
                bank.Slots ??= new List<VoiceSlot>();
                bank.Slots = NormalizeSlots(bank.Slots);
            }

            SelectedVoiceBankIndex = Math.Clamp(SelectedVoiceBankIndex, 0, VoiceBanks.Count - 1);
            if (VoiceBanks[0].BaseId <= 0 && VoiceBankBaseId > 0)
                VoiceBanks[0].BaseId = VoiceBankBaseId;
            VoiceSlots = VoiceBanks[0].Slots.Select(CloneSlot).ToList();
            Version = 7;
            return;
        }

        var legacySlots = VoiceSlots.Count > 0 ? VoiceSlots : CreateDefaultSlots();
        var grouped = legacySlots
            .GroupBy(slot => slot.Offset)
            .ToDictionary(group => group.Key, group => group.ToList());
        var profileCount = Math.Max(1, grouped.Count == 0 ? 1 : grouped.Values.Max(group => group.Count));
        var defaults = CreateDefaultSlots();

        for (var profileIndex = 0; profileIndex < profileCount; profileIndex++)
        {
            var profile = new VoiceBankProfile
            {
                Name = profileCount == 1 ? "Voix principale" : $"Profil de voix {profileIndex + 1}",
                BaseId = profileIndex == 0 ? VoiceBankBaseId : 0,
            };

            foreach (var defaultSlot in defaults)
            {
                var source = grouped.TryGetValue(defaultSlot.Offset, out var matches) && profileIndex < matches.Count
                    ? matches[profileIndex]
                    : defaultSlot;

                profile.Slots.Add(CloneSlot(source));
            }

            VoiceBanks.Add(profile);
        }

        VoiceSlots = VoiceBanks[0].Slots.Select(CloneSlot).ToList();
        SelectedVoiceBankIndex = 0;
        Version = 7;
    }

    private static List<VoiceSlot> NormalizeSlots(IEnumerable<VoiceSlot> slots)
    {
        var byOffset = slots
            .GroupBy(slot => slot.Offset)
            .ToDictionary(group => group.Key, group => group.First());

        return CreateDefaultSlots()
            .Select(defaultSlot => byOffset.TryGetValue(defaultSlot.Offset, out var existing)
                ? CloneSlot(existing)
                : CloneSlot(defaultSlot))
            .ToList();
    }

    private static VoiceSlot CloneSlot(VoiceSlot source) => new()
    {
        Offset = source.Offset,
        Name = source.Name,
        AudioPath = source.AudioPath,
        Enabled = source.Enabled,
        VisibleInEditor = source.VisibleInEditor || source.Enabled || !string.IsNullOrWhiteSpace(source.AudioPath),
    };
}

internal sealed class VoiceBankProfile
{
    public string Name { get; set; } = "Nouvelle voix";
    public int BaseId { get; set; }
    public List<VoiceSlot> Slots { get; set; } = Configuration.CreateDefaultSlots();
}

internal sealed class VoiceSlot
{
    public int Offset { get; set; }
    public string Name { get; set; } = string.Empty;
    public string AudioPath { get; set; } = string.Empty;
    public bool Enabled { get; set; } = false;
    public bool VisibleInEditor { get; set; }
}

internal sealed class CustomSoundTarget
{
    public Guid EditorId { get; set; } = Guid.NewGuid();
    public uint EmoteRowId { get; set; }
    public string Name { get; set; } = "Nouvelle expression";
    public string GamePath { get; set; } = string.Empty;
    // Empty for the legacy SCD-only mode. Nonempty means add one TMB trigger.
    public string TimelinePath { get; set; } = string.Empty;
    public string AudioPath { get; set; } = string.Empty;
    public bool Enabled { get; set; } = true;
}
