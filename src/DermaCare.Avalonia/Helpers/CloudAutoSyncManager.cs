using System;
using System.Threading;
using System.Threading.Tasks;
using DermaCare.Core.Interfaces;
using DermaCare.Data;
using Microsoft.Extensions.DependencyInjection;
using Serilog;

namespace DermaCare.Avalonia.Helpers;

public sealed class CloudAutoSyncManager : IDisposable
{
    private static readonly TimeSpan DebounceDelay = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan PeriodicInterval = TimeSpan.FromSeconds(90);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly PharmacyPosStore _posStore;
    private readonly ICurrentSession _session;
    private readonly SemaphoreSlim _syncLock = new(1, 1);
    private readonly object _timerLock = new();

    private Timer? _debounceTimer;
    private Timer? _periodicTimer;
    private volatile bool _pendingChanges;
    private DateTime? _lastSuccessUtc;
    private bool _disposed;

    public CloudAutoSyncManager(
        IServiceScopeFactory scopeFactory,
        PharmacyPosStore posStore,
        ICurrentSession session)
    {
        _scopeFactory = scopeFactory;
        _posStore = posStore;
        _session = session;

        CloudSyncClient.DataChanged += OnDataChanged;
        DermaDbContext.ChangesSaved += OnDataChanged;
        _session.SessionChanged += OnSessionChanged;

        _periodicTimer = new Timer(_ => _ = PeriodicTickAsync(), null, PeriodicInterval, PeriodicInterval);
        UpdateInitialStatus();
    }

    public string StatusText { get; private set; } = "Not Connected";
    public bool IsSyncError { get; private set; }
    public bool HasPendingSync => _pendingChanges;

    public event Action? StatusChanged;

    private void UpdateInitialStatus()
    {
        var lic = _posStore.GetLicenseInfo();
        if (lic.IsOfflineOnly)
        {
            SetStatus("Offline License", isError: false);
            return;
        }

        CloudSyncClient.RestoreFromStore(_posStore);
        var cfg = _posStore.GetCloudConfig();
        if (string.IsNullOrWhiteSpace(CloudSyncClient.ActiveToken) &&
            (string.IsNullOrWhiteSpace(cfg.Username) || string.IsNullOrWhiteSpace(cfg.Password)))
        {
            SetStatus("Not Connected", isError: false);
            return;
        }

        if (cfg.LastSyncUtc.HasValue)
        {
            _lastSuccessUtc = cfg.LastSyncUtc.Value;
            SetStatus($"Synced ({cfg.LastSyncUtc.Value.ToLocalTime():HH:mm:ss})", isError: false);
        }
        else
        {
            SetStatus("Pending / Retrying...", isError: false);
        }
    }

    private void OnSessionChanged()
    {
        if (_session.IsAuthenticated)
        {
            var lic = _posStore.GetLicenseInfo();
            if (!lic.IsOfflineOnly)
            {
                _pendingChanges = true;
                Log.Information("[AutoSync] Session authenticated -> scheduling initial cloud sync (2s)");
                ScheduleDebouncedSync(TimeSpan.FromSeconds(2));
            }
            else
            {
                Log.Information("[AutoSync] Skipped on login (offline-only license)");
                SetStatus("Offline License", isError: false);
            }
        }
    }

    private void OnDataChanged(string source)
    {
        if (_disposed) return;
        if (!_session.IsAuthenticated)
        {
            Log.Debug("[AutoSync] Change ignored ({Source}) -> user not authenticated yet", source);
            return;
        }

        var lic = _posStore.GetLicenseInfo();
        if (lic.IsOfflineOnly)
        {
            Log.Debug("[AutoSync] Change ignored ({Source}) -> offline-only license", source);
            return;
        }

        _pendingChanges = true;
        if (HasCloudConfigOrToken())
            SetStatus("Pending / Retrying...", isError: false);
        else
            Log.Warning("[AutoSync] Change detected ({Source}) but Cloud is not connected yet (Settings -> License & Trial)", source);

        Log.Information("[AutoSync] Change detected ({Source}) -> debounce timer scheduled ({Delay}s)", source, DebounceDelay.TotalSeconds);
        ScheduleDebouncedSync(DebounceDelay);
    }

    private bool HasCloudConfigOrToken()
    {
        CloudSyncClient.RestoreFromStore(_posStore);
        if (!string.IsNullOrWhiteSpace(CloudSyncClient.ActiveToken)) return true;
        var cfg = _posStore.GetCloudConfig();
        return !string.IsNullOrWhiteSpace(cfg.Username) && !string.IsNullOrWhiteSpace(cfg.Password);
    }

    private void ScheduleDebouncedSync(TimeSpan delay)
    {
        lock (_timerLock)
        {
            if (_disposed) return;
            _debounceTimer?.Dispose();
            _debounceTimer = new Timer(_ => _ = SyncIfNeededAsync(), null, delay, Timeout.InfiniteTimeSpan);
        }
    }

    private async Task PeriodicTickAsync()
    {
        if (_disposed || !_session.IsAuthenticated) return;
        var lic = _posStore.GetLicenseInfo();
        if (lic.IsOfflineOnly) return;

        var needsPeriodic = _pendingChanges ||
                            !_lastSuccessUtc.HasValue ||
                            (DateTime.UtcNow - _lastSuccessUtc.Value) >= PeriodicInterval;

        if (needsPeriodic && HasCloudConfigOrToken())
            await SyncNowAsync();
    }

    private async Task SyncIfNeededAsync()
    {
        if (_disposed || !_session.IsAuthenticated || !_pendingChanges) return;
        Log.Information("[AutoSync] Debounce timer fired -> starting cloud sync...");
        await SyncNowAsync();
    }

    public async Task<ServiceResult<bool>> SyncNowAsync(CancellationToken ct = default)
    {
        if (_disposed)
            return new ServiceResult<bool>(false, ErrorMessage: "Sync manager disposed.");

        var lic = _posStore.GetLicenseInfo();
        if (lic.IsOfflineOnly)
        {
            SetStatus("Offline License", isError: false);
            return new ServiceResult<bool>(false, ErrorMessage: "Offline-only license does not sync to Cloud.");
        }

        if (!HasCloudConfigOrToken())
        {
            SetStatus("Not Connected", isError: false);
            return new ServiceResult<bool>(false, ErrorMessage: "Connect to Cloud in Settings -> License & Trial first.");
        }

        await _syncLock.WaitAsync(ct);
        try
        {
            SetStatus("Syncing...", isError: false);

            using var scope = _scopeFactory.CreateScope();
            var reportService = scope.ServiceProvider.GetRequiredService<IReportService>();
            var inventoryService = scope.ServiceProvider.GetRequiredService<IInventoryService>();
            var adminService = scope.ServiceProvider.GetRequiredService<IAdminService>();

            var res = await CloudSyncClient.SyncRecentFromServicesAsync(
                _posStore, reportService, inventoryService, adminService);

            if (res.Success)
            {
                _pendingChanges = false;
                _lastSuccessUtc = CloudSyncClient.LastSyncedAtUtc ?? DateTime.UtcNow;
                SetStatus($"Synced ({_lastSuccessUtc.Value.ToLocalTime():HH:mm:ss})", isError: false);
                Log.Information("[AutoSync] Cloud sync succeeded -> {ServerUrl} at {SyncedAtUtc:O}",
                    CloudSyncClient.ActiveServerUrl, _lastSuccessUtc.Value);
            }
            else
            {
                // Keep _pendingChanges = true so periodic retry picks it up automatically
                _pendingChanges = true;
                var reason = string.IsNullOrWhiteSpace(res.ErrorMessage) ? "Unknown error" : res.ErrorMessage;
                SetStatus($"Sync Failed: {reason}", isError: true);
                Log.Warning("[AutoSync] Cloud sync failed: {Reason}", reason);
            }

            return res;
        }
        catch (OperationCanceledException)
        {
            _pendingChanges = true;
            SetStatus("Pending / Retrying...", isError: false);
            return new ServiceResult<bool>(false, ErrorMessage: "Sync timed out; queued for retry.");
        }
        catch (Exception ex)
        {
            _pendingChanges = true;
            SetStatus($"Sync Failed: {ex.Message}", isError: true);
            Log.Error(ex, "Automatic cloud sync threw an unexpected exception.");
            return new ServiceResult<bool>(false, ErrorMessage: ex.Message);
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public async Task FlushAsync(TimeSpan? timeout = null)
    {
        if (_disposed || !_pendingChanges || !HasCloudConfigOrToken()) return;
        var lic = _posStore.GetLicenseInfo();
        if (lic.IsOfflineOnly) return;

        using var cts = new CancellationTokenSource(timeout ?? TimeSpan.FromSeconds(3));
        try
        {
            await SyncNowAsync(cts.Token);
        }
        catch
        {
            // Best-effort flush on sign-out / shutdown
        }
    }

    private void SetStatus(string text, bool isError)
    {
        StatusText = text;
        IsSyncError = isError;
        StatusChanged?.Invoke();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        CloudSyncClient.DataChanged -= OnDataChanged;
        DermaDbContext.ChangesSaved -= OnDataChanged;
        _session.SessionChanged -= OnSessionChanged;
        lock (_timerLock)
        {
            _debounceTimer?.Dispose();
            _debounceTimer = null;
        }
        _periodicTimer?.Dispose();
        _periodicTimer = null;
        _syncLock.Dispose();
    }
}
