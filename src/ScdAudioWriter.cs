using System.Buffers.Binary;

namespace EmoteVoice;

/// <summary>Wrap a complete mono 44.1 kHz MS-ADPCM RIFF stream in the single-stream VPC SCD template.</summary>
internal static class ScdAudioWriter
{
    internal const int SampleRate = 44100;
    internal const int BlockSize = 256;
    private const int FormatSize = 50;

    private static int I32(ReadOnlySpan<byte> b, int p) => BinaryPrimitives.ReadInt32LittleEndian(b.Slice(p, 4));
    private static int U16(ReadOnlySpan<byte> b, int p) => BinaryPrimitives.ReadUInt16LittleEndian(b.Slice(p, 2));
    private static void Put32(Span<byte> b, int p, int value) => BinaryPrimitives.WriteInt32LittleEndian(b.Slice(p, 4), value);

    private static bool TryReadTemplate(ReadOnlySpan<byte> b, out int meta, out int extra)
    {
        meta = extra = 0;
        if (b.Length < 64 || b.Length > 65536 || !b[..8].SequenceEqual("SEDBSSCF"u8)
            || I32(b, 8) != 3 || U16(b, 12) != 0x0400) return false;
        int tables = U16(b, 14);
        if (tables < 20 || tables > b.Length - 32 || U16(b, tables + 4) != 1) return false;
        int headers = I32(b, tables + 12);
        if (headers < tables + 32 || headers > b.Length - 4) return false;
        meta = I32(b, headers);
        // Model ends immediately after the stream header, before the codec format.
        if (meta < headers + 4 || meta != b.Length - 32 || I32(b, meta + 12) != 12
            || I32(b, meta + 28) != 0) return false;
        extra = I32(b, meta + 24);
        return extra >= FormatSize && extra <= 4096;
    }

    internal static bool IsValidTemplate(ReadOnlySpan<byte> b) => TryReadTemplate(b, out _, out _);

    internal static void Write(Stream output, ReadOnlySpan<byte> template, ReadOnlySpan<byte> wav)
    {
        if (!TryReadTemplate(template, out int meta, out int extra))
            throw new InvalidDataException("Modèle SCD MS-ADPCM non compatible (utilise MSADPCM.bin de Voice Pack Creator).");
        if (wav.Length < 12 || !wav[..4].SequenceEqual("RIFF"u8) || !wav.Slice(8, 4).SequenceEqual("WAVE"u8)
            || I32(wav, 4) != wav.Length - 8)
            throw new InvalidDataException("WAV RIFF invalide.");

        ReadOnlySpan<byte> format = default, payload = default;
        // Walk actual RIFF chunks; the literal 'data' may appear inside metadata.
        for (int p = 12; p < wav.Length;)
        {
            if (wav.Length - p < 8) throw new InvalidDataException("Chunk WAV tronqué.");
            int size = I32(wav, p + 4);
            if (size < 0 || size > wav.Length - p - 8 || (size & 1) > wav.Length - p - 8 - size)
                throw new InvalidDataException("Taille de chunk WAV invalide.");
            var tag = wav.Slice(p, 4);
            if (tag.SequenceEqual("fmt "u8))
            {
                if (!format.IsEmpty) throw new InvalidDataException("Chunks fmt multiples.");
                format = wav.Slice(p + 8, size);
            }
            else if (tag.SequenceEqual("data"u8))
            {
                if (!payload.IsEmpty) throw new InvalidDataException("Chunks data multiples.");
                payload = wav.Slice(p + 8, size);
            }
            p += 8 + size + (size & 1);
        }

        if (format.Length != FormatSize || U16(format, 0) != 2 || U16(format, 2) != 1
            || I32(format, 4) != SampleRate || U16(format, 12) != BlockSize || U16(format, 14) != 4
            || U16(format, 16) != 32 || U16(format, 18) != (BlockSize - 7) * 2 + 2
            || U16(format, 20) != 7 || payload.IsEmpty || payload.Length % BlockSize != 0)
            throw new InvalidDataException("FFmpeg doit produire du MS-ADPCM mono 44 100 Hz, blocs de 256 octets.");

        var header = template.ToArray();
        Put32(header, 16, checked(header.Length + extra + payload.Length));
        Put32(header, meta, payload.Length);
        Put32(header, meta + 4, U16(format, 2));
        Put32(header, meta + 8, I32(format, 4));
        Put32(header, meta + 16, 0);
        Put32(header, meta + 20, 0);
        output.Write(header);
        output.Write(format);
        output.Write(new byte[extra - format.Length]);
        output.Write(payload);
    }
}
