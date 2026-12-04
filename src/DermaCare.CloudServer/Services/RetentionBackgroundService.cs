namespace DermaCare.CloudServer.Services;

public sealed class RetentionBackgroundService(
    IConfiguration config,
    ILogger<RetentionBackgroundService> logger) : BackgroundService
{
    public const int RetentionDays = 10;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        RunCleanupOnce();

        using var timer = new PeriodicTimer(TimeSpan.FromHours(24));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            RunCleanupOnce();
        }
    }

    public void RunCleanupOnce()
    {
        try
        {
            var configuredDb = config["DatabasePath"];
            var activeDbPath = string.IsNullOrWhiteSpace(configuredDb)
                ? Path.Combine(AppContext.BaseDirectory, "dermacare_cloud.db")
                : Path.IsPathRooted(configuredDb)
                    ? configuredDb
                    : Path.Combine(AppContext.BaseDirectory, configuredDb);
            activeDbPath = Path.GetFullPath(activeDbPath);

            var dbDir = Path.GetDirectoryName(activeDbPath) ?? AppContext.BaseDirectory;
            var backupsDir = Path.Combine(dbDir, "backups");
            var logsDir = Path.Combine(AppContext.BaseDirectory, "logs");

            var (bkpDel, bkpRet) = CleanupDirectory(
                backupsDir,
                RetentionDays,
                f => f.Name.StartsWith("dermacare_cloud.db", StringComparison.OrdinalIgnoreCase) ||
                     f.Extension.Equals(".db", StringComparison.OrdinalIgnoreCase),
                activeDbPath);

            var (logDel, logRet) = CleanupDirectory(
                logsDir,
                RetentionDays,
                f => f.Extension.Equals(".txt", StringComparison.OrdinalIgnoreCase) ||
                     f.Extension.Equals(".log", StringComparison.OrdinalIgnoreCase),
                null);

            logger.LogInformation(
                "[Retention] Daily cleanup (10-day policy): Backups deleted={BackupsDeleted}, retained={BackupsRetained}; Logs deleted={LogsDeleted}, retained={LogsRetained}",
                bkpDel, bkpRet, logDel, logRet);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "[Retention] Cleanup job failed.");
        }
    }

    public static (int Deleted, int Retained) CleanupDirectory(
        string directoryPath,
        int retentionDays,
        Func<FileInfo, bool>? predicate,
        string? excludeFullPath,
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
