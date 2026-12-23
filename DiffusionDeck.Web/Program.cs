using System.Diagnostics;
using System.Runtime.InteropServices;
using DiffusionDeck.Common;
using DiffusionDeck.ComfyUI;
using DiffusionDeck.Database;
using DiffusionDeck.Web.Components;
using DiffusionDeck.Web.Services;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.StaticFiles;
using MudBlazor.Services;
using Velopack;

VelopackApp.Build().Run();

if (OperatingSystem.IsMacOS())
{
    var pathParts = (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
        .Split(':', StringSplitOptions.RemoveEmptyEntries)
        .ToList();
    foreach (var dir in new[] { "/opt/homebrew/bin", "/usr/local/bin", "/opt/local/bin" })
    {
        if (Directory.Exists(dir) && !pathParts.Contains(dir))
        {
            pathParts.Add(dir);
        }
    }
    Environment.SetEnvironmentVariable("PATH", string.Join(':', pathParts));
}

// Parse custom CLI flags (strip them before passing remaining args like --urls to ASP.NET Core)
bool consoleLog = false;
bool debugLog = false;
bool? openBrowserArg = null;
bool noUpdate = false;
var hostArgs = new List<string>(args.Length);
foreach (var arg in args)
{
    switch (arg.ToLowerInvariant())
    {
        case "--console-log":
        case "-v":
        case "--verbose":
            consoleLog = true;
            break;
        case "--no-console-log":
        case "-q":
        case "--quiet":
            consoleLog = false;
            break;
        case "--debug":
            debugLog = true;
            break;
        case "--open-browser":
        case "--browser":
            openBrowserArg = true;
            break;
        case "--no-open-browser":
        case "--no-browser":
            openBrowserArg = false;
            break;
        case "--no-update":
            noUpdate = true;
            break;
        default:
            hostArgs.Add(arg);
            break;
    }
}

var dataRoot = AppInfo.DataDir;
var logDir = Path.Combine(dataRoot, "log");
using var sessionLogWriter = new SessionLogWriter(logDir, consoleLog, debugLog);

// Route DiffusionDeck.Common.Logger (used by Database/Scanner/Migrations) into the same session log file
Logger.Configure(sessionLogWriter.LogFilePath, sessionLogWriter.WriteLine);

var contentRoot = Directory.Exists(Path.Combine(AppContext.BaseDirectory, "wwwroot"))
    ? AppContext.BaseDirectory
    : Directory.Exists(Path.Combine(Directory.GetCurrentDirectory(), "wwwroot"))
        ? Directory.GetCurrentDirectory()
        : Directory.Exists(Path.Combine(Directory.GetCurrentDirectory(), "DiffusionDeck.Web", "wwwroot"))
            ? Path.Combine(Directory.GetCurrentDirectory(), "DiffusionDeck.Web")
            : AppContext.BaseDirectory;

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = [.. hostArgs],
    ContentRootPath = contentRoot
});

var listenUrl = ResolveListenUrl(hostArgs);
if (listenUrl.FromDefault)
{
    builder.WebHost.UseUrls(listenUrl.Url);
}

builder.Logging.ClearProviders();
builder.Logging.SetMinimumLevel(debugLog ? LogLevel.Debug : LogLevel.Information);
builder.Logging.AddProvider(new SessionLoggerProvider(sessionLogWriter));

builder.WebHost.UseStaticWebAssets();

builder.Services.Configure<HostOptions>(options => options.ShutdownTimeout = TimeSpan.FromSeconds(5));

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

builder.Services.AddMudServices();

builder.Services.AddSingleton(sessionLogWriter);

var startupLogger = new SessionLoggerProvider(sessionLogWriter).CreateLogger("Startup");
startupLogger.LogInformation("============================================================");
startupLogger.LogInformation("DiffusionDeck {Version} starting", AppInfo.DisplayVersion);
startupLogger.LogInformation("Runtime: {Framework} | OS: {OS} | ConsoleLog={ConsoleLog} | Debug={Debug}",
    RuntimeInformation.FrameworkDescription, RuntimeInformation.OSDescription, consoleLog, debugLog);
startupLogger.LogInformation("ContentRoot: {ContentRoot}", contentRoot);
startupLogger.LogInformation("DataRoot: {DataRoot} (Portable={Portable})", dataRoot, AppInfo.IsPortable);
startupLogger.LogInformation("Database: {DbPath}", AppInfo.DatabasePath);
startupLogger.LogInformation("LogFile: {LogFile}", sessionLogWriter.LogFilePath);

// Core backend singletons
var nodePropertyCache = new NodePropertyCache();
var comfyNodesPath = Path.Combine(AppContext.BaseDirectory, "comfy-nodes.json");
if (File.Exists(comfyNodesPath))
{
    nodePropertyCache.Load(comfyNodesPath);
    var nodeCount = nodePropertyCache.GetPropertiesLookup()?.Count ?? 0;
    startupLogger.LogInformation("Loaded comfy-nodes.json ({Count} node definitions) from {Path}", nodeCount, comfyNodesPath);
}
else
{
    startupLogger.LogWarning("comfy-nodes.json not found at {Path}", comfyNodesPath);
}

var dataStore = new DataStore(AppInfo.DatabasePath);
await dataStore.Create(() => new object(), _ => { });
var rootFolderCount = dataStore.GetRootFolders().Count();
var totalMediaCount = dataStore.GetTotal();
startupLogger.LogInformation("Database ready (rootFolders={RootFolders}, totalMedia={TotalMedia})", rootFolderCount, totalMediaCount);

builder.Services.AddSingleton(nodePropertyCache);
builder.Services.AddSingleton(dataStore);
builder.Services.AddSingleton<SettingsService>();
builder.Services.AddSingleton<LocalizationService>();
builder.Services.AddSingleton<ThumbnailService>();
builder.Services.AddSingleton<ThumbnailPrefetchService>();
builder.Services.AddSingleton<ThumbnailPerformanceTracker>();
builder.Services.AddSingleton<ScanService>();
builder.Services.AddSingleton<MaintenanceService>();
builder.Services.AddSingleton<FileTransferService>();
builder.Services.AddSingleton<UnavailableFilesService>();
builder.Services.AddSingleton<FolderWatcherService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<FolderWatcherService>());
builder.Services.AddSingleton<ModelService>();
builder.Services.AddSingleton<ILocalOsService, LocalOsService>();
builder.Services.AddSingleton<AppShutdownService>();
builder.Services.AddSingleton(new UpdateStartupOptions(Disabled: noUpdate));
builder.Services.AddSingleton<AppUpdateService>();
builder.Services.AddHostedService<AppUpdateBackgroundService>();
builder.Services.AddScoped<IPlatformBridge, PlatformBridge>();

var app = builder.Build();

// Ensure SettingsService, LocalizationService, and ModelService initialize on startup
var settingsService = app.Services.GetRequiredService<SettingsService>();
_ = app.Services.GetRequiredService<LocalizationService>();
_ = app.Services.GetRequiredService<ModelService>();
var updateService = app.Services.GetRequiredService<AppUpdateService>();

var openBrowser = openBrowserArg ?? updateService.IsInstalled;
startupLogger.LogInformation("OpenBrowser={OpenBrowser} | VelopackInstalled={Installed} | NoUpdate={NoUpdate}",
    openBrowser, updateService.IsInstalled, noUpdate);

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
}

app.UseStaticFiles();
app.MapStaticAssets();
app.UseAntiforgery();

var contentTypeProvider = new FileExtensionContentTypeProvider();
contentTypeProvider.Mappings[".webp"] = "image/webp";
contentTypeProvider.Mappings[".webm"] = "video/webm";
contentTypeProvider.Mappings[".mp4"] = "video/mp4";
contentTypeProvider.Mappings[".mkv"] = "video/x-matroska";

// Health check
app.MapGet("/health", () => Results.Ok(new { status = "ok", version = AppInfo.VersionString, db = AppInfo.DatabasePath, log = sessionLogWriter.LogFilePath }));

// Thumbnail streaming endpoint (SkiaSharp / ffmpeg + disk cache)
app.MapGet("/api/images/{id:int}/thumb", async (
    int id,
    int? size,
    DataStore ds,
    ThumbnailService thumbs,
    ThumbnailPerformanceTracker thumbPerf,
    ILoggerFactory loggerFactory,
    HttpContext httpContext,
    CancellationToken ct) =>
{
    bool debugPerf = thumbPerf.IsEnabled;
    thumbs.BeginForegroundRequest();
    int inFlight = debugPerf ? thumbPerf.BeginRequest() : 0;
    long tReq0 = debugPerf ? Stopwatch.GetTimestamp() : 0;
    long dbTicks = 0;
    ThumbnailTiming? timing = debugPerf ? new ThumbnailTiming() : null;
    ThumbnailLookupStatus? lookupStatus = null;
    bool cancelled = false;
    string? imagePath = null;

    try
    {
        long tDb0 = debugPerf ? Stopwatch.GetTimestamp() : 0;
        var info = ds.GetImageThumbnailInfo(id);
        if (debugPerf) dbTicks = Stopwatch.GetTimestamp() - tDb0;

        if (info == null || string.IsNullOrEmpty(info.Path))
        {
            return Results.NotFound();
        }

        imagePath = info.Path;

        var result = await thumbs.GetOrCreateThumbnailFromMetadataAsync(
            info.Path,
            info.Type,
            info.ModifiedDate.Ticks,
            info.FileSize,
            size ?? ThumbnailService.DefaultCacheSize,
            ct,
            timing);

        lookupStatus = result.Status;

        if (result.Status == ThumbnailLookupStatus.SourceMissing)
        {
            if (!info.Unavailable)
            {
                var rootPath = ds.GetFolderPath(info.RootFolderId);
                bool rootOnline = string.IsNullOrEmpty(rootPath) || Directory.Exists(rootPath);
                if (rootOnline)
                {
                    ds.SetUnavailable([id], true);
                    loggerFactory.CreateLogger("MediaApi").LogInformation("Auto-marked missing media id={Id} path={Path} as Unavailable", id, info.Path);
                }
            }
            return Results.NotFound();
        }

        if (result.Status != ThumbnailLookupStatus.Found || result.CachePath == null)
        {
            loggerFactory.CreateLogger("MediaApi").LogWarning("Thumbnail unavailable for id={Id} path={Path}", id, info.Path);
            return Results.NotFound();
        }

        httpContext.Response.Headers.CacheControl = "public, max-age=86400";
        return Results.File(result.CachePath, "image/webp");
    }
    catch (OperationCanceledException) when (ct.IsCancellationRequested)
    {
        cancelled = true;
        throw;
    }
    finally
    {
        thumbs.EndForegroundRequest();
        if (debugPerf)
        {
            long totalTicks = Stopwatch.GetTimestamp() - tReq0;
            thumbPerf.CompleteRequest(
                id,
                imagePath,
                httpContext.Request.Protocol,
                lookupStatus,
                cancelled,
                totalTicks,
                dbTicks,
                0,
                timing,
                inFlight);
        }
    }
});

// Full image / video streaming endpoint (with HTTP Range support for video seek)
app.MapGet("/api/images/{id:int}/full", (int id, DataStore ds, ILoggerFactory loggerFactory, HttpContext httpContext) =>
{
    var image = ds.GetImage(id);
    if (image == null || string.IsNullOrEmpty(image.Path) || !File.Exists(image.Path))
    {
        loggerFactory.CreateLogger("MediaApi").LogWarning("Full media not found for id={Id} path={Path}", id, image?.Path ?? "(null)");
        return Results.NotFound();
    }

    if (!contentTypeProvider.TryGetContentType(image.Path, out var contentType))
    {
        contentType = "application/octet-stream";
    }

    httpContext.Response.Headers.CacheControl = "public, max-age=3600";
    return Results.File(image.Path, contentType, enableRangeProcessing: true);
});

// Local model preview image endpoint (serves .preview.png / .png / .jpg / .webp alongside checkpoints)
app.MapGet("/api/models/preview/{key}", (string key, ModelService models, HttpContext httpContext) =>
{
    var previewPath = models.GetLocalPreviewPathByKey(key);
    if (previewPath == null || !File.Exists(previewPath))
    {
        return Results.NotFound();
    }

    if (!contentTypeProvider.TryGetContentType(previewPath, out var contentType))
    {
        contentType = "image/png";
    }

    httpContext.Response.Headers.CacheControl = "public, max-age=86400";
    return Results.File(previewPath, contentType);
});

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Lifetime.ApplicationStarted.Register(() =>
{
    var urls = string.Join(", ", app.Urls);
    startupLogger.LogInformation("Application listening on: {Urls}", urls);
    if (!consoleLog)
    {
        Console.WriteLine($"DiffusionDeck {AppInfo.DisplayVersion} listening on: {urls}");
        Console.WriteLine($"Log file: {sessionLogWriter.LogFilePath} (pass --console-log to mirror logs to terminal)");
    }

    if (openBrowser)
    {
        var browserUrl = ResolveBrowserUrl(app.Urls);
        if (browserUrl != null)
        {
            startupLogger.LogInformation("Opening browser at {Url}", browserUrl);
            TryOpenBrowser(browserUrl, startupLogger);
        }
    }
});

app.Lifetime.ApplicationStopping.Register(() =>
{
    startupLogger.LogInformation("Application shutting down...");
    if (!consoleLog)
    {
        Console.WriteLine("DiffusionDeck shutting down...");
    }
});

app.Lifetime.ApplicationStopped.Register(() => dataStore.Close());

try
{
    await app.StartAsync();
}
catch (Exception ex) when (ex is AddressInUseException || ex.InnerException is AddressInUseException)
{
    var browserUrl = ResolveBrowserUrl([listenUrl.Url]);
    if (browserUrl != null && await IsDiffusionDeckRunningAsync(browserUrl))
    {
        startupLogger.LogInformation(ex, "Another DiffusionDeck instance is already running at {Url}", browserUrl);
        if (!consoleLog)
        {
            Console.WriteLine($"DiffusionDeck is already running at {browserUrl}");
        }
        if (openBrowser)
        {
            TryOpenBrowser(browserUrl, startupLogger);
        }
        dataStore.Close();
        return;
    }

    startupLogger.LogError(ex, "Failed to bind {Url}: port is used by another application", listenUrl.Url);
    Console.Error.WriteLine($"Port in use: {listenUrl.Url}. Set DIFFUSION_DECK_URL to use a different address.");
    dataStore.Close();
    Environment.ExitCode = 1;
    return;
}

await app.WaitForShutdownAsync();

static (string Url, bool FromDefault) ResolveListenUrl(List<string> hostArgs)
{
    for (var i = 0; i < hostArgs.Count; i++)
    {
        var a = hostArgs[i];
        if (a.StartsWith("--urls=", StringComparison.OrdinalIgnoreCase))
        {
            return (a["--urls=".Length..].Split(';')[0], false);
        }
        if (a.Equals("--urls", StringComparison.OrdinalIgnoreCase) && i + 1 < hostArgs.Count)
        {
            return (hostArgs[i + 1].Split(';')[0], false);
        }
    }

    var aspnetUrls = Environment.GetEnvironmentVariable("ASPNETCORE_URLS");
    if (!string.IsNullOrWhiteSpace(aspnetUrls))
    {
        return (aspnetUrls.Split(';')[0], false);
    }

    var custom = Environment.GetEnvironmentVariable("DIFFUSION_DECK_URL");
    return (!string.IsNullOrWhiteSpace(custom) ? custom.Trim() : "http://127.0.0.1:5050", true);
}

static async Task<bool> IsDiffusionDeckRunningAsync(string baseUrl)
{
    try
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
        var json = await http.GetStringAsync(new Uri(new Uri(baseUrl), "/health"));
        return json.Contains("\"status\":\"ok\"", StringComparison.OrdinalIgnoreCase);
    }
    catch
    {
        return false;
    }
}

static string? ResolveBrowserUrl(ICollection<string> urls)
{
    foreach (var raw in urls)
    {
        if (string.IsNullOrWhiteSpace(raw)) continue;

        var candidate = raw.Trim()
            .Replace("://0.0.0.0:", "://127.0.0.1:", StringComparison.OrdinalIgnoreCase)
            .Replace("://[::]:", "://127.0.0.1:", StringComparison.OrdinalIgnoreCase)
            .Replace("://*:", "://127.0.0.1:", StringComparison.OrdinalIgnoreCase)
            .Replace("://+:", "://127.0.0.1:", StringComparison.OrdinalIgnoreCase);

        if (Uri.TryCreate(candidate, UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            return uri.ToString();
        }
    }

    return null;
}

static void TryOpenBrowser(string url, ILogger logger)
{
    try
    {
        if (OperatingSystem.IsWindows())
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        else if (OperatingSystem.IsMacOS())
        {
            Process.Start(new ProcessStartInfo("open", url) { UseShellExecute = false });
        }
        else if (OperatingSystem.IsLinux())
        {
            Process.Start(new ProcessStartInfo("xdg-open", url)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });
        }
    }
    catch (Exception ex)
    {
        logger.LogWarning(ex, "Failed to open browser automatically for {Url}", url);
    }
}
