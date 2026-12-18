namespace DiffusionDeck.Web.Services;

public sealed class AppShutdownService
{
    private readonly IHostApplicationLifetime _lifetime;
    private readonly ScanService _scanService;
    private readonly ModelService _modelService;
    private readonly ILogger<AppShutdownService> _logger;
    private int _shutdownRequested;

    public bool IsBusy => _scanService.Status.IsScanning || _modelService.Status.IsBusy;
    public bool IsShuttingDown => Volatile.Read(ref _shutdownRequested) != 0;

    public AppShutdownService(
        IHostApplicationLifetime lifetime,
        ScanService scanService,
        ModelService modelService,
        ILogger<AppShutdownService> logger)
    {
        _lifetime = lifetime;
        _scanService = scanService;
        _modelService = modelService;
        _logger = logger;
    }

    public void RequestShutdown(int delayMs = 300)
    {
        if (Interlocked.Exchange(ref _shutdownRequested, 1) != 0)
        {
            return;
        }

        var scanning = _scanService.Status.IsScanning;
        var modelBusy = _modelService.Status.IsBusy;
        _logger.LogInformation("Shutdown requested from Web UI (scanning={Scanning}, modelSync={ModelBusy})", scanning, modelBusy);

        _scanService.Cancel();
        _modelService.Cancel();

        _ = Task.Run(async () =>
        {
            try
            {
                if (delayMs > 0)
                {
                    await Task.Delay(delayMs);
                }
            }
            catch
            {
            }

            _lifetime.StopApplication();
        });
    }
}
