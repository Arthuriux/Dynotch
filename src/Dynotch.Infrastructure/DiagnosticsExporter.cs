using System.IO.Compression;
using System.Text;
using Dynotch.Core.Diagnostics;

namespace Dynotch.Infrastructure;

/// <summary>Builds the "Export diagnostics" ZIP (spec §49): sanitized logs, system information and settings.</summary>
public sealed class DiagnosticsExporter(AppPaths paths)
{
    public async Task ExportAsync(string zipPath, string systemInfo, string settingsJson, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(zipPath);
        var sanitizer = new DiagnosticsSanitizer(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            Environment.UserName);

        if (File.Exists(zipPath))
        {
            File.Delete(zipPath);
        }

        await using var stream = new FileStream(zipPath, FileMode.CreateNew, FileAccess.Write);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Create);

        await AddAsync(zip, "system.txt", sanitizer.Sanitize(systemInfo), cancellationToken).ConfigureAwait(false);
        await AddAsync(zip, "settings.json", sanitizer.Sanitize(settingsJson), cancellationToken).ConfigureAwait(false);

        if (Directory.Exists(paths.Logs))
        {
            foreach (var log in Directory.EnumerateFiles(paths.Logs, "dynotch-*.log").Order())
            {
                // The logger may be appending: open with shared access.
                await using var read = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(read, Encoding.UTF8);
                var text = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
                await AddAsync(zip, "logs/" + Path.GetFileName(log), sanitizer.Sanitize(text), cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Deletes every log file; returns how many were removed.</summary>
    public int DeleteLogs()
    {
        var removed = 0;
        if (!Directory.Exists(paths.Logs))
        {
            return 0;
        }

        foreach (var log in Directory.EnumerateFiles(paths.Logs, "dynotch-*.log"))
        {
            try
            {
                File.Delete(log);
                removed++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        return removed;
    }

    private static async Task AddAsync(ZipArchive zip, string name, string content, CancellationToken cancellationToken)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        await using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        await writer.WriteAsync(content.AsMemory(), cancellationToken).ConfigureAwait(false);
    }
}
