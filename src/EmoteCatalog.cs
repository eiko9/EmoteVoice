using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Dalamud.Game;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;

namespace EmoteVoice;

internal sealed record EmoteChoice(uint RowId, string Name, string Command, string EnglishCommand,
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
    private readonly Dictionary<uint, string[]> soundCache = new();
    private readonly Dictionary<int, EmoteChoice> byVoiceOffset;
    public IReadOnlyList<EmoteChoice> Choices { get; }
    public string? LoadError { get; }

    public EmoteCatalog(IDataManager data)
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
                choices.Add(new EmoteChoice(row.RowId, name, command, englishCommand,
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
            choices.Add(new EmoteChoice(0, slot.Name, command, command, slot.Name + " " + command,
                slot.Offset, false, Array.Empty<string>()));
        }
        Choices = choices.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(c => c.RowId).ToArray();
        byVoiceOffset = Choices.Where(c => c.VoiceOffset.HasValue)
            .GroupBy(c => c.VoiceOffset!.Value).ToDictionary(g => g.Key, g => g.First());
    }

    private static bool IsCommand(string value) => value.StartsWith("/", StringComparison.Ordinal);

    public EmoteChoice? ForVoiceOffset(int offset) => byVoiceOffset.GetValueOrDefault(offset);

    public static bool Matches(EmoteChoice choice, string query) => string.IsNullOrWhiteSpace(query)
        || CultureInfo.InvariantCulture.CompareInfo.IndexOf(choice.SearchText, query.Trim(),
            CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;

    // Candidate discovery is deliberate and bounded. A string reference in a TMB
    // is not proof of exclusivity or that a given race will play it; the user
    // chooses the resource and the exporter checks its existence again.
    public string[] FindSoundCandidates(uint emoteId)
    {
        if (emoteId == 0) return Array.Empty<string>();
        if (soundCache.TryGetValue(emoteId, out var cached)) return cached;
        var emote = Choices.FirstOrDefault(c => c.RowId == emoteId);
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (emote != null)
        {
            foreach (var key in emote.TimelineKeys)
            {
                if (key.Contains("..", StringComparison.Ordinal) || key.Contains('[') || key.Contains(':'))
                    continue;
                try
                {
                    var path = $"chara/action/{key}.tmb";
                    if (!data.FileExists(path)) continue;
                    var bytes = data.GetFile(path)?.Data;
                    if (bytes == null || bytes.Length > 1024 * 1024) continue;
                    foreach (Match match in SoundPath.Matches(Encoding.ASCII.GetString(bytes)))
                    {
                        var candidate = match.Value.ToLowerInvariant();
                        if (ModGenerator.IsSafeGameSoundPath(candidate) && data.FileExists(candidate))
                            found.Add(candidate);
                    }
                }
                catch (Exception)
                {
                    // This timeline may not be readable; keep other candidates and
                    // allow a manual path instead of failing the plugin.
                }
            }
        }
        var result = found.Order(StringComparer.OrdinalIgnoreCase).ToArray();
        soundCache[emoteId] = result;
        return result;
    }
}
