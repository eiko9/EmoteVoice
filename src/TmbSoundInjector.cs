using System.Buffers.Binary;
using System.Text;

namespace EmoteVoice;

/// <summary>
/// Conservative standalone TMLB editor for ordinary one-actor emote timelines.
/// Format reference: MIT-licensed Dalamud-VFXEditor (TmbReader, TmbWriter,
/// TmbItem, C063 and other individual entries), https://github.com/0ceal0t/Dalamud-VFXEditor.
/// Unknown entries, Lua, curves, cross-actor references and malformed offsets are rejected.
/// No original game data is shipped; the writer operates on the player's local files.
/// </summary>
internal static class TmbSoundInjector
{
    private sealed record Item(string Kind, int Start, int Size, short Id);
    private sealed record Layout(int End, int Track, short[] TrackIds, short NewId, int[] Relocations);
    private const int SoundRecordSize = 0x20;
    private const int MaxSize = 1024 * 1024;

    private static readonly Dictionary<string, int> Sizes = new(StringComparer.Ordinal)
    {
        ["TMDH"] = 0x10, ["TMPP"] = 0x0C, ["TMAL"] = 0x10, ["TMAC"] = 0x1C, ["TMTR"] = 0x18,
        ["C002"] = 0x1C, ["C006"] = 0x18, ["C009"] = 0x18, ["C010"] = 0x28,
        ["C011"] = 0x14, ["C012"] = 0x48, ["C014"] = 0x1C, ["C015"] = 0x1C,
        ["C031"] = 0x18, ["C042"] = 0x1C, ["C053"] = 0x1C, ["C063"] = 0x20,
        ["C067"] = 0x14, ["C068"] = 0x24, ["C075"] = 0x40, ["C088"] = 0x14,
        ["C093"] = 0x28, ["C100"] = 0x20, ["C107"] = 0x1C, ["C118"] = 0x18,
        ["C120"] = 0x18, ["C131"] = 0x14, ["C136"] = 0x14, ["C161"] = 0x1C,
        ["C173"] = 0x44, ["C174"] = 0x28, ["C175"] = 0x28, ["C187"] = 0x20,
        ["C199"] = 0x20, ["C202"] = 0x24, ["C203"] = 0x2C, ["C211"] = 0x1C,
        ["C212"] = 0x20, ["C234"] = 0x20,
    };

    private static int I32(byte[] b, int p) => BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(p, 4));
    private static short I16(byte[] b, int p) => BinaryPrimitives.ReadInt16LittleEndian(b.AsSpan(p, 2));
    private static void W32(byte[] b, int p, int v) => BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(p, 4), v);
    private static void W16(byte[] b, int p, short v) => BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(p, 2), v);
    private static void Require(bool ok) { if (!ok) throw new InvalidDataException("Structure TMB non prise en charge."); }

    public static bool CanInject(byte[] source)
    {
        try { _ = Parse(source); return true; }
        catch (InvalidDataException) { return false; }
    }

    private static Layout Parse(byte[] b)
    {
        Require(b.Length >= 12 && b.Length <= MaxSize && b.AsSpan(0, 4).SequenceEqual("TMLB"u8));
        Require(I32(b, 4) == b.Length);
        var count = I32(b, 8);
        Require(count is >= 5 and <= 4096);
        var items = new List<Item>(count);
        var byId = new Dictionary<short, Item>();
        var end = 12;
        for (var n = 0; n < count; n++)
        {
            Require(end <= b.Length - 8);
            var kind = Encoding.ASCII.GetString(b, end, 4);
            var size = I32(b, end + 4);
            Require(Sizes.TryGetValue(kind, out var expected) && size == expected && size <= b.Length - end);
            var hasId = kind != "TMPP" && kind != "TMAL";
            var id = hasId ? I16(b, end + 8) : (short)0;
            var item = new Item(kind, end, size, id);
            items.Add(item);
            if (hasId && kind != "TMDH")
            {
                Require(id > 0 && byId.TryAdd(id, item));
            }
            end += size;
        }
        Require(items[0].Kind == "TMDH" && items.Count(i => i.Kind == "TMDH") == 1
            && items.Count(i => i.Kind == "TMAL") == 1 && items.Count(i => i.Kind == "TMAC") == 1
            && items.Count(i => i.Kind == "TMPP") <= 1);
        var rootIndex = items[1].Kind == "TMPP" ? 2 : 1;
        Require(items[rootIndex].Kind == "TMAL");
        Require(I16(b, items[0].Start + 12) > 0);
        // Keep IDs and all original payload bytes, shifting only validated relative offsets.
        var relocation = new List<int>();
        int Tail(Item item, int field, int length, bool allowEnd = false)
        {
            var fieldAt = item.Start + field;
            var offset = I32(b, fieldAt);
            var target = (long)item.Start + 8 + offset;
            Require(offset >= 0 && length >= 0 && target >= end && target <= b.Length - length
                && (allowEnd || target < b.Length));
            relocation.Add(fieldAt);
            return (int)target;
        }
        short[] ReadIds(Item item, int field)
        {
            var n = I32(b, item.Start + field + 4);
            Require(n is >= 0 and <= 4096);
            if (n == 0 && I32(b, item.Start + field) == 0) return [];
            var p = Tail(item, field, n * 2, n == 0);
            var ids = new short[n];
            for (var i = 0; i < n; i++) ids[i] = I16(b, p + 2 * i);
            Require(ids.Distinct().Count() == n);
            return ids;
        }
        void StringPointer(Item item, int field)
        {
            var p = Tail(item, field, 1);
            Require(Array.IndexOf(b, (byte)0, p, Math.Min(4096, b.Length - p)) >= 0);
        }
        void VectorPointer(Item item, int field, int components)
        {
            Require(I32(b, item.Start + field + 4) == components);
            _ = Tail(item, field, components * 4);
        }

        var actorIds = ReadIds(items[rootIndex], 8);
        Require(actorIds.Length == 1 && byId.TryGetValue(actorIds[0], out var actor) && actor.Kind == "TMAC");
        // The Require call throws on failure, but definite assignment must be explicit.
        var actorItem = byId[actorIds[0]];
        Require(I16(b, actorItem.Start + 10) == 0);
        var tracks = ReadIds(actorItem, 20);
        Require(tracks.Length > 0 && tracks.Length == items.Count(i => i.Kind == "TMTR"));
        var seenEntries = new HashSet<short>();
        Item? selectedTrack = null;
        short[]? selectedIds = null;
        foreach (var trackId in tracks)
        {
            Require(byId.ContainsKey(trackId));
            var track = byId[trackId];
            Require(track.Kind == "TMTR" && I32(b, track.Start + 20) == 0); // No Lua branch conditions.
            var entries = ReadIds(track, 12);
            var startsAnimation = false;
            foreach (var id in entries)
            {
                Require(byId.ContainsKey(id) && seenEntries.Add(id));
                var entry = byId[id];
                Require(entry.Kind.StartsWith("C", StringComparison.Ordinal));
                if (entry.Kind is "C010" or "C009" or "C002") startsAnimation = true;
            }
            if (selectedTrack == null && startsAnimation && I16(b, track.Start + 10) == 0)
            {
                selectedTrack = track;
                selectedIds = entries;
            }
        }
        Require(selectedTrack != null && selectedIds != null && seenEntries.Count == items.Count(i => i.Kind.StartsWith("C", StringComparison.Ordinal)));

        foreach (var item in items)
        {
            switch (item.Kind)
            {
                case "TMPP": StringPointer(item, 8); break;
                case "C002": StringPointer(item, 24); break;
                case "C009": StringPointer(item, 20); break;
                case "C010": StringPointer(item, 32); break;
                case "C063": StringPointer(item, 20); break;
                case "C173": StringPointer(item, 20); break;
                case "C012":
                    StringPointer(item, 20);
                    VectorPointer(item, 32, 3); VectorPointer(item, 40, 3);
                    VectorPointer(item, 48, 3); VectorPointer(item, 56, 4); break;
                case "C075":
                    VectorPointer(item, 24, 3); VectorPointer(item, 32, 3);
                    VectorPointer(item, 40, 3); VectorPointer(item, 48, 4); break;
                case "C068": case "C093":
                    VectorPointer(item, 20, 4); VectorPointer(item, 28, 4); break;
            }
        }
        var maxId = byId.Keys.Max();
        Require(maxId < short.MaxValue);
        return new Layout(end, selectedTrack!.Start, selectedIds!, (short)(maxId + 1), relocation.Distinct().ToArray());
    }

    public static byte[] Inject(byte[] source, string soundPath)
    {
        Require(soundPath.StartsWith("sound/voice/vo_emote/ev_", StringComparison.Ordinal)
            && soundPath.EndsWith(".scd", StringComparison.Ordinal) && soundPath.Length < 100
            && soundPath.All(c => char.IsAsciiLetterOrDigit(c) || c is '/' or '_' or '.')
            && !soundPath.Contains("..", StringComparison.Ordinal));
        var layout = Parse(source);
        var newList = source.Length + SoundRecordSize;
        var listLength = (layout.TrackIds.Length + 1) * 2;
        var stringPos = newList + listLength;
        var path = Encoding.ASCII.GetBytes(soundPath);
        var output = new byte[stringPos + path.Length + 1];
        source.AsSpan(0, layout.End).CopyTo(output);
        source.AsSpan(layout.End).CopyTo(output.AsSpan(layout.End + SoundRecordSize));
        W32(output, 4, output.Length);
        W32(output, 8, I32(source, 8) + 1);
        foreach (var field in layout.Relocations)
            W32(output, field, I32(source, field) + SoundRecordSize);
        // Schedule the additional sound at frame 0, without changing original times or IDs.
        W32(output, layout.Track + 12, newList - (layout.Track + 8));
        W32(output, layout.Track + 16, layout.TrackIds.Length + 1);
        W16(output, newList, layout.NewId);
        for (var i = 0; i < layout.TrackIds.Length; i++)
            W16(output, newList + 2 + i * 2, layout.TrackIds[i]);

        var record = layout.End;
        "C063"u8.CopyTo(output.AsSpan(record));
        W32(output, record + 4, SoundRecordSize);
        W16(output, record + 8, layout.NewId);
        // Time 0, Loop/Duration 1, index 0 and default positional flags.
        W32(output, record + 12, 1);
        W32(output, record + 20, stringPos - (record + 8));
        path.CopyTo(output, stringPos);
        // Reparse the result to validate the new event and every relocation.
        _ = Parse(output);
        return output;
    }
}
