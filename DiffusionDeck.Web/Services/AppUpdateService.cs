using System.Net;
using DiffusionDeck.Common;
using Velopack;
using Velopack.Locators;
using Velopack.Sources;

namespace DiffusionDeck.Web.Services;

public enum UpdateStatus
{
    Idle,
    NotInstalled,
    CooldownSkipped,
    Checking,
    UpToDate,
    UpdateAvailable,
    Downloading,
    ReadyToApply,
    Restarting,
    RateLimited,
    Error
}

public enum UpdateFailurePhase
{
    None,
    Check,
    Download,
    Apply
}

public sealed class AppUpdateService
{
    public const string RepoUrl = "https://github.com/yasuO-z/DiffusionDeck";
    private static readonly TimeSpan AutoCheckCooldown = TimeSpan.FromHours(6);
    private static readonly TimeSpan ManualCheckMinInterval = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(15);

    private readonly ILogger<AppUpdateService> _logger;
    private readonly SettingsService _settings;
    private readonly AppShutdownService _shutdown;
    private readonly UpdateManager _updateManager;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private DateTime _lastManualCheckUtc = DateTime.MinValue;

    public UpdateStatus Status { get; private set; } = UpdateStatus.Idle;
    public UpdateFailurePhase LastFailedPhase { get; private set; } = UpdateFailurePhase.None;
    public UpdateInfo? AvailableUpdate { get; private set; }
    public string? ErrorMessage { get; private set; }
    public int DownloadProgress { get; private set; }
    public bool IsInstalled => _updateManager.IsInstalled;
    public DateTime? LastCheckedUtc => _settings.Current.LastUpdateCheckUtc;
    public string? AvailableVersion =>
        (AvailableUpdate?.TargetFullRelease ?? _updateManager.UpdatePendingRestart)?.Version?.ToString();

    public bool DismissedForSession { get; private set; }

    public event Action? StateChanged;

    public AppUpdateService(
        ILogger<AppUpdateService> logger,
        SettingsService settings,
        AppShutdownService shutdown)
        : this(logger, settings, shutdown, locator: null)
    {
    }

    internal AppUpdateService(
        ILogger<AppUpdateService> logger,
        SettingsService settings,
        AppShutdownService shutdown,
        IVelopackLocator? locator)
    {
        _logger = logger;
        _settings = settings;
        _shutdown = shutdown;

        var overrideSource = Environment.GetEnvironmentVariable("DIFFUSION_DECK_UPDATE_SOURCE");
        _updateManager = string.IsNullOrWhiteSpace(overrideSource)
            ? new UpdateManager(new GithubSource(RepoUrl, accessToken: null, prerelease: false), options: null, locator: locator)
            : new UpdateManager(overrideSource, options: null, locator: locator);

        if (!_updateManager.IsInstalled)
        {
            Status = UpdateStatus.NotInstalled;
        }
        else if (_updateManager.UpdatePendingRestart != null)
        {
            Status = UpdateStatus.ReadyToApply;
        }
    }

    public string GetReleasePageUrl() =>
        AvailableVersion is { Length: > 0 } v
            ? $"{RepoUrl}/releases/tag/v{v}"
            : $"{RepoUrl}/releases";

    public void DismissForSession()
    {
        DismissedForSession = true;
        StateChanged?.Invoke();
    }

    public async Task<bool> CheckForUpdatesAsync(bool force, CancellationToken ct = default)
    {
        if (!IsInstalled)
        {
            SetStatus(UpdateStatus.NotInstalled);
            return false;
        }

        if (Status is UpdateStatus.ReadyToApply or UpdateStatus.Restarting)
        {
            return true;
        }

        var now = DateTime.UtcNow;
        if (!force && LastCheckedUtc is { } last && now - last < AutoCheckCooldown)
        {
            _logger.LogDebug("Skipping auto update check (cooldown, last={Last:o})", last);
            SetStatus(UpdateStatus.CooldownSkipped);
            return false;
        }

        if (force && now - _lastManualCheckUtc < ManualCheckMinInterval)
        {
            return AvailableUpdate != null;
        }

        if (!await _gate.WaitAsync(0, ct))
        {
            return AvailableUpdate != null;
        }

        try
        {
            if (force)
            {
                _lastManualCheckUtc = now;
            }

            ErrorMessage = null;
            LastFailedPhase = UpdateFailurePhase.None;
            SetStatus(UpdateStatus.Checking);

            var info = await _updateManager.CheckForUpdatesAsync().WaitAsync(CheckTimeout, ct);
            _settings.Update(s => s.LastUpdateCheckUtc = DateTime.UtcNow);

            AvailableUpdate = info;
            if (info == null)
            {
                _logger.LogInformation("No updates available (current {Version})", AppInfo.DisplayVersion);
                SetStatus(UpdateStatus.UpToDate);
                return false;
            }

            _logger.LogInformation("Update available: v{Version}", info.TargetFullRelease.Version);
            if (force)
            {
                DismissedForSession = false;
            }

            SetStatus(UpdateStatus.UpdateAvailable);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            HandleError(ex, UpdateFailurePhase.Check);
            return false;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<bool> DownloadUpdateAsync(CancellationToken ct = default)
    {
        if (AvailableUpdate == null || !IsInstalled)
        {
            return false;
        }

        if (!await _gate.WaitAsync(0, ct))
        {
            return false;
        }

        try
        {
            DownloadProgress = 0;
            ErrorMessage = null;
            LastFailedPhase = UpdateFailurePhase.None;
            DismissedForSession = false;
            SetStatus(UpdateStatus.Downloading);

            var lastReported = -1;
            await _updateManager.DownloadUpdatesAsync(AvailableUpdate, p =>
            {
                DownloadProgress = p;
                if (p - lastReported >= 2 || p == 100)
                {
                    lastReported = p;
                    StateChanged?.Invoke();
                }
            }, ct);

            _logger.LogInformation("Update v{Version} downloaded; ready to apply", AvailableUpdate.TargetFullRelease.Version);
            SetStatus(UpdateStatus.ReadyToApply);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            HandleError(ex, UpdateFailurePhase.Download);
            return false;
        }
        finally
        {
            _gate.Release();
        }
    }

    public void ApplyAndRestart()
    {
        var asset = AvailableUpdate?.TargetFullRelease ?? _updateManager.UpdatePendingRestart;
        if (asset == null || Status != UpdateStatus.ReadyToApply)
        {
            return;
        }

        try
        {
            _logger.LogInformation("Applying update v{Version} and restarting", asset.Version);
            _updateManager.WaitExitThenApplyUpdates(
                asset,
                silent: false,
                restart: true,
                restartArgs: ["--no-browser"]);
            SetStatus(UpdateStatus.Restarting);
            _shutdown.RequestShutdown(delayMs: 800);
        }
        catch (Exception ex)
        {
            HandleError(ex, UpdateFailurePhase.Apply);
        }
    }

    private void HandleError(Exception ex, UpdateFailurePhase phase)
    {
        LastFailedPhase = phase;
        _logger.LogWarning(ex, "Update {Phase} failed", phase);

        var isRateLimited =
            ex is HttpRequestException { StatusCode: HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests }
            || ex.Message.Contains("rate limit", StringComparison.OrdinalIgnoreCase);

        if (ex is TimeoutException)
        {
            ErrorMessage = "Timeout";
            SetStatus(UpdateStatus.Error);
        }
        else if (isRateLimited)
        {
            ErrorMessage = null;
            SetStatus(UpdateStatus.RateLimited);
        }
        else
        {
            ErrorMessage = ex.Message;
            SetStatus(UpdateStatus.Error);
        }
    }

    private void SetStatus(UpdateStatus status)
    {
        Status = status;
        StateChanged?.Invoke();
    }
}
