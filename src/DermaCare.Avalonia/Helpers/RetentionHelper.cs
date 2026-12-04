using System;
using System.IO;
using System.Linq;

namespace DermaCare.Avalonia.Helpers;

public static class RetentionHelper
{
    public const int DefaultRetentionDays = 10;

    public static string GetLogsDirectory()
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DermaCare", "logs");
        Directory.CreateDirectory(dir);
        return dir;
    }

    public static string GetBackupsDirectory()
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DermaCare", "backups");
        Directory.CreateDirectory(dir);
        return dir;
    }

    public static string GetTodaysLogPath()
    {
        var dir = GetLogsDirectory();
        var compactDate = DateTime.Now.ToString("yyyyMMdd");
        var dashedDate = DateTime.Now.ToString("yyyy-MM-dd");

        var existing = Directory.EnumerateFiles(dir, "dermacare-*.txt")
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault(p =>
            {
                var name = Path.GetFileName(p);
                return name.Contains(compactDate, StringComparison.Ordinal) ||
                       name.Contains(dashedDate, StringComparison.Ordinal);
            });

        return existing ?? Path.Combine(dir, $"dermacare-{compactDate}.txt");
    }

    public static (int Deleted, int Retained) CleanupOldFiles(
        string directoryPath,
        int retentionDays = DefaultRetentionDays,
        Func<FileInfo, bool>? predicate = null,
        string? excludeFullPath = null,
        DateTime? nowUtcOverride = null)
    {
        if (string.IsNullOrWhiteSpace(directoryPath) || !Directory.Exists(directoryPath))
            return (0, 0);

        var cutoffUtc = (nowUtcOverride ?? DateTime.UtcNow).AddDays(-Math.Max(1, retentionDays));
        var excluded = string.IsNullOrWhiteSpace(excludeFullPath) ? null : Path.GetFullPath(excludeFullPath);

        int deleted = 0;
        int retained = 0;

        foreach (var filePath in Directory.EnumerateFiles(directoryPath))
        {
            var fullPath = Path.GetFullPath(filePath);
            if (excluded is not null && string.Equals(fullPath, excluded, StringComparison.OrdinalIgnoreCase))
                continue;

            var fi = new FileInfo(fullPath);
            if (predicate is not null && !predicate(fi))
                continue;

            if (fi.LastWriteTimeUtc < cutoffUtc)
            {
                try
                {
                    fi.Delete();
                    deleted++;
                }
                catch
                {
                    retained++;
                }
            }
            else
            {
                retained++;
            }
        }

        return (deleted, retained);
    }
}
