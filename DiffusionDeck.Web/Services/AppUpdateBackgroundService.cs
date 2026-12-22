namespace DiffusionDeck.Web.Services;

public sealed class AppUpdateBackgroundService : BackgroundService
{
    private static readonly TimeSpan InitialDelay = TimeSpan.FromSeconds(10);

    private readonly AppUpdateService _updates;
    private readonly SettingsService _settings;
    private readonly UpdateStartupOptions _options;

    public AppUpdateBackgroundService(
        AppUpdateService updates,
        SettingsService settings,
        UpdateStartupOptions options)
    {
        _updates = updates;
        _settings = settings;
        _options = options;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (_options.Disabled || !_updates.IsInstalled || !_settings.Current.AutoCheckUpdates)
        {
            return;
        }

        try
        {
            await Task.Delay(InitialDelay, stoppingToken);
            await _updates.CheckForUpdatesAsync(force: false, stoppingToken);
        }
        catch (OperationCanceledException)
        {
        }
    }
}

public sealed record UpdateStartupOptions(bool Disabled);
