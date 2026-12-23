using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Dalamud.Game;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;
using Lumina.Data;

namespace EmoteVoice;

internal sealed record EmoteChoice(uint RowId, uint IconId, string Name, string Command, string EnglishCommand,
    string SearchText, int? VoiceOffset, bool IsExpression, string[] TimelineKeys)
{
    internal string Label => string.IsNullOrEmpty(Command) ? Name : $"{Name} ({Command})";
}

/// <summary>Local, read-only catalogue. Sheets are read once, not every frame.</summary>
internal sealed class EmoteCatalog
{
    // Standard player voice bank offsets: verified against community SCD mapping,
    // https://www.xivmodarchive.com/modid/67714. The last two legacy slots have
    // no verified command mapping and remain explicitly labelled as raw slots.
    private static readonly string[] StandardCommands =
        ["/surprised", "/angry", "/furious", "/cheer", "/doze", "/fume", "/huh",
         "/chuckle", "/laugh", "/no", "/stretch", "/upset", "/yes", "/happy"];
    private static readonly Regex SoundPath = new(@"sound/[a-z0-9_./-]{1,250}\.scd(?=\x00)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private readonly IDataManager data;
    private readonly Dictionary<int, EmoteChoice> byVoiceOffset;
    private readonly Dictionary<uint, EmoteChoice> byRowId;
    private sealed record ScanResult(Dictionary<uint, string[]> Sounds, Dictionary<uint, string> Additions, Dictionary<uint, string> Diagnostics);
    private sealed record TimelineResult(string[] Sounds, bool CanAdd, string Status);
    private readonly Task<ScanResult> scanTask;
    private IReadOnlyList<EmoteChoice>? filteredAvailable;
    private volatile int scannedCount;
    public int ScannedCount => scannedCount;
    public int ScanTotal { get; }
    public bool IsScanning => !scanTask.IsCompleted;
    public IReadOnlyList<EmoteChoice> Choices { get; }
    public string? LoadError { get; }

    public EmoteCatalog(IDataManager data, CancellationToken cancellationToken)
    {
        this.data = data;
        var choices = new List<EmoteChoice>();
        try
        {
            // English commands give a stable mapping even if the client is French.
            Dictionary<uint, Emote> english;
            try
            {
                english = data.GetExcelSheet<Emote>(ClientLanguage.English).ToDictionary(row => row.RowId);
            }
            catch (Exception ex)
            {
                english = new();
                LoadError = ex.GetBaseException().Message;
            }
            foreach (var row in data.GetExcelSheet<Emote>())
            {
                if (row.RowId == 0) continue;
                var text = row.TextCommand.ValueNullable;
                var name = row.Name.ToString().Trim();
                var local = text?.Alias.ToString().Trim() ?? "";
                var localLong = text?.Command.ToString().Trim() ?? "";
                var localShort = text?.ShortAlias.ToString().Trim() ?? "";
                var command = IsCommand(local) ? local : localLong;
                var englishName = "";
                var englishCommand = localLong;
                var englishShort = "";
                if (english.TryGetValue(row.RowId, out var en))
                {
                    englishName = en.Name.ToString();
                    englishCommand = en.TextCommand.ValueNullable?.Command.ToString().Trim() ?? "";
                    englishShort = en.TextCommand.ValueNullable?.ShortCommand.ToString().Trim() ?? "";
                }
                if (!IsCommand(command)) command = IsCommand(englishCommand) ? englishCommand : "";
                // Ignore internal empty records, not locked or facial emotes.
                if (string.IsNullOrWhiteSpace(name) && string.IsNullOrWhiteSpace(command)) continue;
                if (string.IsNullOrWhiteSpace(name)) name = command;
                var offset = Array.FindIndex(StandardCommands,
                    c => string.Equals(c, englishCommand, StringComparison.OrdinalIgnoreCase));
                var keys = row.ActionTimeline.Select(x => x.ValueNullable?.Key.ToString() ?? "")
                    .Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.Ordinal).ToArray();
                var expression = row.EmoteCategory.RowId == 3;
                choices.Add(new EmoteChoice(row.RowId, row.Icon, name, command, englishCommand,
                    $"{name} {command} {localLong} {localShort} {englishName} {englishCommand} {englishShort} {(expression ? "expression visage facial" : "")}",
                    offset >= 0 ? offset : null, expression, keys));
            }
        }
        catch (Exception ex)
        {
            LoadError = ex.GetBaseException().Message;
        }

        // Keep the 16 established technical entries available if any command cannot
        // be resolved; never map the unknown slots to a guessed emote.
        foreach (var slot in Configuration.CreateDefaultSlots())
        {
            if (choices.Any(c => c.VoiceOffset == slot.Offset)) continue;
            var command = slot.Offset < StandardCommands.Length ? StandardCommands[slot.Offset] : "";
            choices.Add(new EmoteChoice(0, 0, slot.Name, command, command, slot.Name + " " + command,
                slot.Offset, false, Array.Empty<string>()));
        }
        Choices = choices.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(c => c.RowId).ToArray();
        byVoiceOffset = Choices.Where(c => c.VoiceOffset.HasValue)
            .GroupBy(c => c.VoiceOffset!.Value).ToDictionary(g => g.Key, g => g.First());
        byRowId = Choices.Where(c => c.RowId != 0).ToDictionary(c => c.RowId);
        StandardChoices = Choices.Where(HasKnownVoice)
            .GroupBy(c => c.VoiceOffset!.Value).Select(g => g.First()).ToArray();
        var scanChoices = Choices.Where(c => c.RowId != 0 && !HasKnownVoice(c)).ToArray();
        ScanTotal = scanChoices.Length;
        // File reads/index lookups occur on a worker; no full-library scanning in Draw().
        scanTask = Task.Run(() => ScanAsync(scanChoices, cancellationToken), cancellationToken);
    }

    private IReadOnlyList<EmoteChoice> StandardChoices { get; }
    public static bool HasKnownVoice(EmoteChoice choice) =>
        choice.VoiceOffset is int offset && offset >= 0 && offset < StandardCommands.Length;

    public IReadOnlyList<EmoteChoice> AvailableChoices
    {
        get
        {
            if (!scanTask.IsCompletedSuccessfully) return StandardChoices;
            return filteredAvailable ??= StandardChoices.Concat(Choices
                    .Where(c => !HasKnownVoice(c) && (FindSoundCandidates(c.RowId).Length > 0 || FindInjectionTimeline(c.RowId) != null)))
                .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(c => c.RowId).ToArray();
        }
    }

    public EmoteChoice? ForRowId(uint id) => byRowId.GetValueOrDefault(id);

    private static bool IsCommand(string value) => value.StartsWith("/", StringComparison.Ordinal);

    public EmoteChoice? ForVoiceOffset(int offset) => byVoiceOffset.GetValueOrDefault(offset);

    public static bool Matches(EmoteChoice choice, string query) => string.IsNullOrWhiteSpace(query)
        || CultureInfo.InvariantCulture.CompareInfo.IndexOf(choice.SearchText, query.Trim(),
            CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;

    // A reference in a TMB is not proof of exclusivity or that a given race plays
    // it. Only existing resources are offered; export validates the chosen path again.
    // The complete result is published atomically when the single worker finishes.
    public string[] FindSoundCandidates(uint emoteId)
    {
        if (emoteId == 0 || !scanTask.IsCompletedSuccessfully)
            return Array.Empty<string>();
        return scanTask.Result.Sounds.GetValueOrDefault(emoteId) ?? Array.Empty<string>();
    }

    public string? FindInjectionTimeline(uint emoteId) =>
        scanTask.IsCompletedSuccessfully ? scanTask.Result.Additions.GetValueOrDefault(emoteId) : null;

    internal static bool IsEmoteTimelinePath(string path) =>
        path.StartsWith("chara/action/emote", StringComparison.OrdinalIgnoreCase)
        && path.EndsWith(".tmb", StringComparison.OrdinalIgnoreCase)
        && path.Length < 240 && !path.Contains("..", StringComparison.Ordinal)
        && path.All(c => char.IsAsciiLetterOrDigit(c) || c is '/' or '_' or '-' or '.');

    internal string Describe(string query)
    {
        if (IsScanning) return "Analyse des émotes en cours ; réessaie dans quelques secondes.";
        if (!scanTask.IsCompletedSuccessfully) return "Analyse interrompue ; recharge EmoteVoice.";
        var q = query.Trim().TrimStart('/');
        var choice = Choices.FirstOrDefault(c => string.Equals(c.EnglishCommand.TrimStart('/'), q, StringComparison.OrdinalIgnoreCase)
            || string.Equals(c.Command.TrimStart('/'), q, StringComparison.OrdinalIgnoreCase))
            ?? Choices.FirstOrDefault(c => Matches(c, q));
        if (choice == null) return $"Émote introuvable : {query}";
        if (HasKnownVoice(choice)) return $"{choice.Label} : remplacement de voix connu.";
        if (FindInjectionTimeline(choice.RowId) is string timeline)
            return $"{choice.Label} : ajout de son possible (expérimental), {timeline}.";
        if (FindSoundCandidates(choice.RowId).Length > 0)
            return $"{choice.Label} : {FindSoundCandidates(choice.RowId).Length} ressource(s) SCD détectée(s).";
        return $"{choice.Label} : {scanTask.Result.Diagnostics.GetValueOrDefault(choice.RowId, "Aucune timeline primaire.")}";
    }

    private async Task<ScanResult> ScanAsync(EmoteChoice[] emotes, CancellationToken token)
    {
        var result = new Dictionary<uint, string[]>();
        var additions = new Dictionary<uint, string>();
        var diagnostics = new Dictionary<uint, string>();
        // Do not patch a timeline shared by several catalogue rows.
        var owners = Choices.Where(c => c.RowId != 0).SelectMany(c => c.TimelineKeys.Select(k => (Key: k, c.RowId)))
            .GroupBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Select(x => x.RowId).Distinct().Count(), StringComparer.OrdinalIgnoreCase);
        var timelineCache = new Dictionary<string, TimelineResult>(StringComparer.OrdinalIgnoreCase);
        var existingScdCache = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        foreach (var emote in emotes)
        {
            token.ThrowIfCancellationRequested();
            var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string[] primarySounds = [];
            string? injectable = null;
            foreach (var key in emote.TimelineKeys)
            {
                token.ThrowIfCancellationRequested();
                if (key.Contains("..", StringComparison.Ordinal) || key.Contains('[') || key.Contains(':'))
                    continue;
                if (!timelineCache.TryGetValue(key, out var references))
                {
                    var candidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    var canAdd = false;
                    var scanStatus = "fichier TMB introuvable";
                    try
                    {
                        var path = $"chara/action/{key}.tmb";
                        if (data.FileExists(path))
                        {
                            var file = await data.GetFileAsync<FileResource>(path, token).ConfigureAwait(false);
                            var bytes = file?.Data;
                            if (bytes != null && bytes.Length <= 1024 * 1024)
                            {
                                foreach (Match match in SoundPath.Matches(Encoding.ASCII.GetString(bytes)))
                                {
                                    var candidate = match.Value.ToLowerInvariant();
                                    if (!ModGenerator.IsSafeGameSoundPath(candidate)) continue;
                                    if (!existingScdCache.TryGetValue(candidate, out var exists))
                                    {
                                        exists = data.FileExists(candidate);
                                        existingScdCache[candidate] = exists;
                                    }
                                    if (exists) candidates.Add(candidate);
                                }
                                // Only the primary, emote-specific timeline is eligible for a new trigger.
                                if (candidates.Count == 0 && IsEmoteTimelinePath(path))
                                    canAdd = TmbSoundInjector.CanInject(bytes);
                                scanStatus = canAdd ? "TMB analysée, ajout compatible" :
                                    candidates.Count > 0 ? "SCD détecté" : "structure TMB non prise en charge";
                            }
                        }
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception)
                    {
                        // An unreadable timeline is not a reason to crash the plugin
                        // or advertise an unverified resource.
                        scanStatus = "lecture TMB impossible";
                    }
                    references = new TimelineResult(candidates.ToArray(), canAdd, scanStatus);
                    timelineCache[key] = references;
                }
                found.UnionWith(references.Sounds);
                if (string.Equals(key, emote.TimelineKeys[0], StringComparison.OrdinalIgnoreCase))
                {
                    primarySounds = references.Sounds;
                    diagnostics[emote.RowId] = $"{key}.tmb : {references.Status}";
                    if (references.CanAdd && owners.GetValueOrDefault(key) == 1)
                        injectable = $"chara/action/{key}.tmb";
                    else if (references.CanAdd)
                        diagnostics[emote.RowId] = $"{key}.tmb : timeline partagée, ajout refusé";
                }
            }
            if (primarySounds.Length > 0)
                result[emote.RowId] = primarySounds.Order(StringComparer.OrdinalIgnoreCase).ToArray();
            else if (injectable != null)
                additions[emote.RowId] = injectable;
            else if (found.Count > 0)
                result[emote.RowId] = found.Order(StringComparer.OrdinalIgnoreCase).ToArray();
            scannedCount++;
        }
        return new ScanResult(result, additions, diagnostics);
    }
}
