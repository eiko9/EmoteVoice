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
        => ScdAudioWriter.IsValidTemplate(header);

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
        startInfo.ArgumentList.Add("-ar");
        startInfo.ArgumentList.Add(ScdAudioWriter.SampleRate.ToString(System.Globalization.CultureInfo.InvariantCulture));
        startInfo.ArgumentList.Add("-c:a");
        startInfo.ArgumentList.Add("adpcm_ms");
        startInfo.ArgumentList.Add("-block_size");
        startInfo.ArgumentList.Add(ScdAudioWriter.BlockSize.ToString(System.Globalization.CultureInfo.InvariantCulture));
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

    private static void BuildMsAdpcmScd(byte[] headerTemplate, byte[] wav, string outputPath)
    {
        using var output = new FileStream(outputPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024, FileOptions.SequentialScan);
        ScdAudioWriter.Write(output, headerTemplate, wav);
        output.Flush(flushToDisk: true);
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
