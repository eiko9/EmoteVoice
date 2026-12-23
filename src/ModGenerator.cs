using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace EmoteVoice;

internal sealed record ModExportEntry(string Name, string GamePath, string AudioPath, string TimelinePath = "", byte[]? TimelineBytes = null);

internal sealed record ModExportOptions(
    string ModName,
    string Author,
    string Description,
    string Version,
    string OutputRoot,
    string FfmpegPath,
    byte[] ScdHeaderTemplate,
    IReadOnlyList<ModExportEntry> Entries);

internal static class ModGenerator
{
    // The upstream generator consumes its own MSADPCM.bin template. It is not safe to
    // assume that an arbitrary in-game SCD header can be substituted for that template.
    private const int MinimumScdHeaderTemplateBytes = 0x1C4; // offset 448 + 4-byte length field
    private const int MaximumScdHeaderTemplateBytes = 64 * 1024;
    private const long MaximumInputFileBytes = 256L * 1024 * 1024;
    private const long MaximumEncodedWavBytes = 96L * 1024 * 1024;

    public static bool IsSafeGameSoundPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return false;

        var normalized = path.Replace('\\', '/');
        return normalized.StartsWith("sound/", StringComparison.OrdinalIgnoreCase)
            && normalized.EndsWith(".scd", StringComparison.OrdinalIgnoreCase)
            && !normalized.Contains("..", StringComparison.Ordinal)
            && !Path.IsPathRooted(normalized)
            && !normalized.Contains(':');
    }

    public static bool IsValidScdHeaderTemplate(byte[] header)
    {
        if (header.Length < MinimumScdHeaderTemplateBytes || header.Length > MaximumScdHeaderTemplateBytes)
            return false;

        if (!header.AsSpan(0, 8).SequenceEqual("SEDBSSCF"u8))
            return false;

        // Version 3 / MS-ADPCM SCD template used by the community voice-pack generator.
        return BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(8, 4)) == 3
            && BinaryPrimitives.ReadInt16LittleEndian(header.AsSpan(12, 2)) == 0x0400;
    }

    public static async Task<string> GenerateAsync(ModExportOptions options, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(options.OutputRoot))
            throw new DirectoryNotFoundException("Le dossier de sortie Penumbra n'existe pas.");
        if (!IsValidScdHeaderTemplate(options.ScdHeaderTemplate))
            throw new InvalidDataException("Le fichier MSADPCM.bin n'est pas un modèle SCD valide.");

        var modFolderName = SanitizeFolderName(options.ModName);
        if (string.IsNullOrWhiteSpace(modFolderName))
            throw new InvalidOperationException("Le nom du mod est vide ou invalide.");

        var finalPath = GetUniqueDirectory(Path.Combine(options.OutputRoot, modFolderName));
        var stagingPath = Path.Combine(options.OutputRoot, $".EmoteVoice-{Guid.NewGuid():N}.tmp");
        var audioDirectory = Path.Combine(stagingPath, "sound", "voice", "vo_emote");
        Directory.CreateDirectory(audioDirectory);

        try
        {
            var fileRedirects = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var manifestEntries = new List<object>();
            var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            // Reuse an already generated SCD when several emotes share the same source file.
            var convertedSources = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (var entry in options.Entries)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var gamePath = entry.GamePath.Replace('\\', '/').Trim();
                if (!IsSafeGameSoundPath(gamePath))
                    throw new InvalidDataException($"Chemin SCD non autorisé : {entry.GamePath}");
                if (!File.Exists(entry.AudioPath))
                    throw new FileNotFoundException($"Fichier audio introuvable pour « {entry.Name} ».", entry.AudioPath);
                var inputInfo = new FileInfo(entry.AudioPath);
                if (inputInfo.Length <= 0 || inputInfo.Length > MaximumInputFileBytes)
                    throw new InvalidDataException($"Le fichier audio « {Path.GetFileName(entry.AudioPath)} » est vide ou dépasse 256 Mio.");

                var safeName = SanitizeFileName(entry.Name);
                var internalFileName = $"ev_{safeName}_{usedNames.Count + 1:D2}.scd";
                while (!usedNames.Add(internalFileName))
                    internalFileName = $"ev_{safeName}_{usedNames.Count + 1:D2}.scd";

                var scdPath = Path.Combine(audioDirectory, internalFileName);
                var sourceKey = Path.GetFullPath(entry.AudioPath);
                if (convertedSources.TryGetValue(sourceKey, out var previousScd))
                {
                    File.Copy(previousScd, scdPath);
                }
                else
                {
                    var wavPath = Path.Combine(stagingPath, $"{Guid.NewGuid():N}.wav");
                    try
                    {
                        await ConvertToMsAdpcmWavAsync(options.FfmpegPath, entry.AudioPath, wavPath, cancellationToken).ConfigureAwait(false);
                        var wavInfo = new FileInfo(wavPath);
                        if (!wavInfo.Exists || wavInfo.Length < 100 || wavInfo.Length > MaximumEncodedWavBytes)
                            throw new InvalidDataException($"Conversion audio invalide pour « {entry.Name} ».");

                        var wavBytes = await File.ReadAllBytesAsync(wavPath, cancellationToken).ConfigureAwait(false);
                        BuildMsAdpcmScd(options.ScdHeaderTemplate, wavBytes, scdPath);
                        convertedSources.Add(sourceKey, scdPath);
                    }
                    finally
                    {
                        if (File.Exists(wavPath)) File.Delete(wavPath);
                    }
                }

                var modRelativePath = "sound\\voice\\vo_emote\\" + internalFileName;
                fileRedirects.Add(gamePath, modRelativePath);
                if (!string.IsNullOrEmpty(entry.TimelinePath))
                {
                    if (entry.TimelineBytes == null || !EmoteCatalog.IsEmoteTimelinePath(entry.TimelinePath))
                        throw new InvalidDataException("Timeline ajoutée non validée.");
                    var timelineName = Path.GetFileNameWithoutExtension(internalFileName) + ".tmb";
                    var timelineDir = Path.Combine(stagingPath, "chara", "action", "emotevoice");
                    Directory.CreateDirectory(timelineDir);
                    await File.WriteAllBytesAsync(Path.Combine(timelineDir, timelineName), entry.TimelineBytes, cancellationToken).ConfigureAwait(false);
                    fileRedirects.Add(entry.TimelinePath, "chara\\action\\emotevoice\\" + timelineName);
                }
                manifestEntries.Add(new
                {
                    Name = entry.Name,
                    GamePath = gamePath,
                    ModFile = modRelativePath,
                    SourceFileName = Path.GetFileName(entry.AudioPath),
                    TimelinePath = entry.TimelinePath,
                });
            }

            var defaultMod = new
            {
                Name = string.Empty,
                Priority = 0,
                Files = fileRedirects,
                FileSwaps = new Dictionary<string, string>(),
                Manipulations = Array.Empty<object>(),
            };

            var meta = new
            {
                FileVersion = 3,
                Name = options.ModName,
                Author = options.Author,
                Description = options.Description,
                Version = string.IsNullOrWhiteSpace(options.Version) ? "1.0" : options.Version,
                Website = string.Empty,
                ModTags = Array.Empty<string>(),
            };

            var jsonOptions = new JsonSerializerOptions { WriteIndented = true };
            await File.WriteAllTextAsync(Path.Combine(stagingPath, "default_mod.json"), JsonSerializer.Serialize(defaultMod, jsonOptions), cancellationToken).ConfigureAwait(false);
            await File.WriteAllTextAsync(Path.Combine(stagingPath, "meta.json"), JsonSerializer.Serialize(meta, jsonOptions), cancellationToken).ConfigureAwait(false);
            await File.WriteAllTextAsync(Path.Combine(stagingPath, "EmoteVoice-manifest.json"), JsonSerializer.Serialize(manifestEntries, jsonOptions), cancellationToken).ConfigureAwait(false);
            await File.WriteAllTextAsync(Path.Combine(stagingPath, "README-EmoteVoice.txt"), BuildReadme(options), cancellationToken).ConfigureAwait(false);

            Directory.Move(stagingPath, finalPath);
            return finalPath;
        }
        catch
        {
            try
            {
                if (Directory.Exists(stagingPath))
                    Directory.Delete(stagingPath, recursive: true);
            }
            catch
            {
                // Best-effort cleanup; the original generation error is more useful.
            }

            throw;
        }
    }

    private static async Task ConvertToMsAdpcmWavAsync(string configuredFfmpegPath, string inputPath, string outputPath, CancellationToken cancellationToken)
    {
        var ffmpeg = string.IsNullOrWhiteSpace(configuredFfmpegPath) ? "ffmpeg" : configuredFfmpegPath;
        if (!string.Equals(ffmpeg, "ffmpeg", StringComparison.OrdinalIgnoreCase) && !File.Exists(ffmpeg))
            throw new FileNotFoundException("ffmpeg.exe est introuvable. Sélectionne-le dans les paramètres EmoteVoice.", ffmpeg);

        var startInfo = new ProcessStartInfo
        {
            FileName = ffmpeg,
            UseShellExecute = false,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add("-hide_banner");
        startInfo.ArgumentList.Add("-loglevel");
        startInfo.ArgumentList.Add("error");
        startInfo.ArgumentList.Add("-y");
        startInfo.ArgumentList.Add("-i");
        startInfo.ArgumentList.Add(inputPath);
        startInfo.ArgumentList.Add("-map");
        startInfo.ArgumentList.Add("0:a:0");
        startInfo.ArgumentList.Add("-vn");
        // A short end fade plus a small silence tail prevents a hard cut at the
        // end of the last MS-ADPCM block (often heard as a little crackle).
        startInfo.ArgumentList.Add("-af");
        startInfo.ArgumentList.Add("areverse,afade=t=in:d=0.025,areverse,apad=pad_dur=0.060");
        startInfo.ArgumentList.Add("-ac");
        startInfo.ArgumentList.Add("1");
        startInfo.ArgumentList.Add("-c:a");
        startInfo.ArgumentList.Add("adpcm_ms");
        startInfo.ArgumentList.Add("-block_size");
        startInfo.ArgumentList.Add("256");
        startInfo.ArgumentList.Add("-f");
        startInfo.ArgumentList.Add("wav");
        startInfo.ArgumentList.Add(outputPath);

        using var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
        try
        {
            if (!process.Start())
                throw new InvalidOperationException("Impossible de démarrer ffmpeg.");
        }
        catch (Exception ex) when (ex is not FileNotFoundException)
        {
            throw new InvalidOperationException("Impossible de lancer ffmpeg. Vérifie le chemin de ffmpeg.exe.", ex);
        }

        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
        var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(3));

        try
        {
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch { /* process may already be gone */ }
            throw;
        }

        var stderr = await stderrTask.ConfigureAwait(false);
        _ = await stdoutTask.ConfigureAwait(false);
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"ffmpeg n'a pas réussi à encoder « {Path.GetFileName(inputPath)} » : {Truncate(stderr, 900)}");
    }

    // Based on the MS-ADPCM SCD wrapper used by FFXIVVoicePackCreatorCD.
    // The converter creates an FFmpeg WAV with a 50-byte fmt chunk and a data chunk.
    private static void BuildMsAdpcmScd(byte[] headerTemplate, byte[] wav, string outputPath)
    {
        if (!IsValidScdHeaderTemplate(headerTemplate))
            throw new InvalidDataException("Modèle SCD MS-ADPCM invalide.");
        if (wav.Length < 120 || Encoding.ASCII.GetString(wav, 0, 4) != "RIFF" || Encoding.ASCII.GetString(wav, 8, 4) != "WAVE")
            throw new InvalidDataException("ffmpeg n'a pas produit un fichier WAV RIFF valide.");
        if (Encoding.ASCII.GetString(wav, 12, 4) != "fmt " || BinaryPrimitives.ReadUInt32LittleEndian(wav.AsSpan(16, 4)) < 50)
            throw new InvalidDataException("Chunk 'fmt' MS-ADPCM inattendu dans le WAV généré.");
        if (BinaryPrimitives.ReadUInt16LittleEndian(wav.AsSpan(20, 2)) != 2)
            throw new InvalidDataException("Le WAV généré n'utilise pas le codec Microsoft ADPCM.");

        // FFmpeg's MS-ADPCM WAV layout has fmt at byte 12 and a 50-byte format payload.
        var dataMarker = FindChunkMarker(wav, "data", 70);
        if (dataMarker < 0 || dataMarker + 10 >= wav.Length)
            throw new InvalidDataException("Chunk audio 'data' absent du WAV MS-ADPCM.");

        var header = headerTemplate.ToArray();
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(16, 4), wav.Length);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(448, 4), wav.Length);

        var formatData = wav.AsSpan(20, 50).ToArray();
        // FFXIVVoicePackCreatorCD applies this compatibility value in the MS-ADPCM fmt block.
        BinaryPrimitives.WriteInt16LittleEndian(formatData.AsSpan(12, 2), 256);

        using var output = new FileStream(outputPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024, FileOptions.SequentialScan);
        output.Write(header);
        output.Write(formatData);
        output.Write(new byte[44]);

        // The established wrapper skips 6 bytes after the RIFF 'data' tag (size + two-byte prefix).
        var payloadOffset = dataMarker + 10;
        output.Write(wav, payloadOffset, wav.Length - payloadOffset);
        output.Flush(flushToDisk: true);
    }

    private static int FindChunkMarker(byte[] data, string marker, int startOffset)
    {
        var bytes = Encoding.ASCII.GetBytes(marker);
        for (var i = Math.Max(0, startOffset); i <= data.Length - bytes.Length; i++)
        {
            if (data.AsSpan(i, bytes.Length).SequenceEqual(bytes))
                return i;
        }

        return -1;
    }

    private static string BuildReadme(ModExportOptions options)
    {
        var builder = new StringBuilder();
        builder.AppendLine("EmoteVoice — Penumbra audio mod");
        builder.AppendLine();
        builder.AppendLine("Generated mod folder. In Penumbra, use Rediscover Mods or refresh the mod directory, then enable this mod.");
        builder.AppendLine("To share it, use Penumbra's Export Mod function to create a .pmp package.");
        builder.AppendLine();
        builder.AppendLine("The generated sound files are SCD containers encoded as MS-ADPCM. Source media is converted by FFmpeg.");
        builder.AppendLine("This mod only changes client-side game resources; no runtime audio plugin is required by listeners.");
        builder.AppendLine();
        builder.AppendLine($"Author: {options.Author}");
        builder.AppendLine($"Replacements: {options.Entries.Count}");
        return builder.ToString();
    }

    private static string SanitizeFolderName(string name)
    {
        var invalid = new string(Path.GetInvalidFileNameChars());
        var pattern = "[" + Regex.Escape(invalid) + "]";
        var regex = new Regex(pattern, RegexOptions.Compiled);
        return regex.Replace(name.Trim(), "_").Trim('.', ' ');
    }

    private static string SanitizeFileName(string name)
    {
        var safe = Regex.Replace(name, @"[^\p{L}\p{N}_-]+", "_").Trim('_');
        return string.IsNullOrWhiteSpace(safe) ? "sound" : safe.Length > 40 ? safe[..40] : safe;
    }

    private static string GetUniqueDirectory(string basePath)
    {
        if (!Directory.Exists(basePath))
            return basePath;

        for (var i = 2; i < 1000; i++)
        {
            var candidate = $"{basePath} ({i})";
            if (!Directory.Exists(candidate))
                return candidate;
        }

        throw new IOException("Trop de dossiers de mods portent déjà ce nom.");
    }

    private static string Truncate(string value, int maxLength)
        => value.Length <= maxLength ? value : value[..maxLength] + "…";
}
