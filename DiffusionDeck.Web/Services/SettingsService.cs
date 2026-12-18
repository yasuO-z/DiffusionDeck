using DiffusionDeck.Common;
using DiffusionDeck.Web.Models;

namespace DiffusionDeck.Web.Services;

public class SettingsService
{
    private readonly Configuration<WebSettings> _config;
    private readonly ILogger<SettingsService> _logger;
    private readonly string _settingsPath;
    private readonly object _lock = new();

    public WebSettings Current { get; private set; }
    public event Action? OnChanged;

    public SettingsService(ILogger<SettingsService> logger)
    {
        _logger = logger;
        var settingsDir = AppInfo.DataDir;
        _settingsPath = Path.Combine(settingsDir, "web-config.json");
        _config = new Configuration<WebSettings>(_settingsPath, AppInfo.IsPortable);

        if (_config.TryLoad(out var loaded) && loaded != null)
        {
            Current = loaded;
            _logger.LogInformation("Loaded settings from {Path} (schema={Schema}, extensions='{Extensions}')",
                _settingsPath, Current.SchemaVersion, Current.FileExtensions);
            MigrateSettingsIfNeeded();
        }
        else
        {
            Current = new WebSettings { SchemaVersion = WebSettings.CurrentSchemaVersion };
            Save();
            _logger.LogInformation("Created default settings at {Path} (extensions='{Extensions}')",
                _settingsPath, Current.FileExtensions);
        }
    }

    private void MigrateSettingsIfNeeded()
    {
        if (Current.SchemaVersion < WebSettings.CurrentSchemaVersion)
        {
            var oldSchema = Current.SchemaVersion;
            var exts = Current.FileExtensions
                .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToList();

            foreach (var videoExt in new[] { ".mp4", ".webm" })
            {
                if (!exts.Any(e => e.Equals(videoExt, StringComparison.OrdinalIgnoreCase)))
                {
                    exts.Add(videoExt);
                }
            }

            Current.FileExtensions = string.Join(", ", exts);
            Current.SchemaVersion = WebSettings.CurrentSchemaVersion;
            Save();
            _logger.LogInformation("Migrated settings schema {Old} -> {New} (extensions='{Extensions}')",
                oldSchema, Current.SchemaVersion, Current.FileExtensions);
        }
    }

    public void Save()
    {
        lock (_lock)
        {
            _config.Save(Current);
        }
        OnChanged?.Invoke();
    }

    public void Update(Action<WebSettings> mutate)
    {
        lock (_lock)
        {
            mutate(Current);
            _config.Save(Current);
        }
        _logger.LogInformation("Updated settings (extensions='{Extensions}', pageSize={PageSize}, darkMode={DarkMode}, storeWorkflow={StoreWorkflow})",
            Current.FileExtensions, Current.PageSize, Current.DarkMode, Current.StoreWorkflow);
        OnChanged?.Invoke();
    }

    public void ResetToDefaults()
    {
        lock (_lock)
        {
            Current = new WebSettings { SchemaVersion = WebSettings.CurrentSchemaVersion };
            _config.Save(Current);
        }
        _logger.LogWarning("Reset settings to defaults at {Path}", _settingsPath);
        OnChanged?.Invoke();
    }
}
