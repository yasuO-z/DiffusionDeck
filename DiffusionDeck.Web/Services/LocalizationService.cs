using System.Globalization;
using System.Text.Json;

namespace DiffusionDeck.Web.Services;

public record LanguageOption(string Code, string Name);

public class LocalizationService
{
    private readonly SettingsService _settingsService;
    private readonly ILogger<LocalizationService> _logger;
    private readonly Dictionary<string, Dictionary<string, string>> _dictionaries = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<LanguageOption> _languages = [];

    public IReadOnlyList<LanguageOption> AvailableLanguages => _languages;
    public string ConfiguredLanguage => string.IsNullOrWhiteSpace(_settingsService.Current.Language) ? "auto" : _settingsService.Current.Language;
    public string ActiveLanguageCode { get; private set; } = "en-US";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public event Action? OnLanguageChanged;

    public LocalizationService(SettingsService settingsService, ILogger<LocalizationService> logger)
    {
        _settingsService = settingsService;
        _logger = logger;
        LoadAllDictionaries();
        ApplyLanguageFromSettings();
        _settingsService.OnChanged += HandleSettingsChanged;
    }

    public string this[string key]
    {
        get
        {
            if (_dictionaries.TryGetValue(ActiveLanguageCode, out var active) && active.TryGetValue(key, out var val))
            {
                return val;
            }
            if (_dictionaries.TryGetValue("en-US", out var en) && en.TryGetValue(key, out var enVal))
            {
                return enVal;
            }
            return key;
        }
    }

    public string Format(string key, params (string Name, object? Value)[] args)
    {
        var text = this[key];
        foreach (var (name, value) in args)
        {
            text = text.Replace($"{{{name}}}", value?.ToString() ?? string.Empty);
        }
        return text;
    }

    public void SetLanguage(string code)
    {
        var normalized = string.IsNullOrWhiteSpace(code) ? "auto" : code.Trim();
        _settingsService.Update(s => s.Language = normalized);
        ApplyLanguageFromSettings();
    }

    public void ToggleQuickLanguage()
    {
        var next = ActiveLanguageCode.Equals("ja-JP", StringComparison.OrdinalIgnoreCase) ? "en-US" : "ja-JP";
        SetLanguage(next);
    }

    private void HandleSettingsChanged()
    {
        ApplyLanguageFromSettings();
    }

    private void ApplyLanguageFromSettings()
    {
        var configured = ConfiguredLanguage;
        string resolved;
        if (configured.Equals("auto", StringComparison.OrdinalIgnoreCase))
        {
            var uiCulture = CultureInfo.CurrentUICulture.Name;
            resolved = uiCulture.StartsWith("ja", StringComparison.OrdinalIgnoreCase) ? "ja-JP" : "en-US";
            if (!_dictionaries.ContainsKey(resolved))
            {
                resolved = "en-US";
            }
        }
        else if (_dictionaries.ContainsKey(configured))
        {
            resolved = configured;
        }
        else
        {
            resolved = _dictionaries.Keys.FirstOrDefault(k => k.StartsWith(configured, StringComparison.OrdinalIgnoreCase)) ?? "en-US";
        }

        if (!string.Equals(ActiveLanguageCode, resolved, StringComparison.OrdinalIgnoreCase))
        {
            ActiveLanguageCode = resolved;
            _logger.LogInformation("Active UI language switched to {Language} (configured={Configured})", ActiveLanguageCode, configured);
            OnLanguageChanged?.Invoke();
        }
    }

    private void LoadAllDictionaries()
    {
        var locDir = Path.Combine(AppContext.BaseDirectory, "Localization");
        if (!Directory.Exists(locDir))
        {
            locDir = Path.Combine(Directory.GetCurrentDirectory(), "Localization");
        }

        if (!Directory.Exists(locDir))
        {
            _logger.LogWarning("Localization directory not found at {Dir}", locDir);
            _languages.Add(new LanguageOption("auto", "Auto (System)"));
            _languages.Add(new LanguageOption("en-US", "English"));
            return;
        }

        var langFile = Path.Combine(locDir, "languages.json");
        if (File.Exists(langFile))
        {
            try
            {
                var parsed = JsonSerializer.Deserialize<List<LanguageOption>>(File.ReadAllText(langFile), JsonOptions);
                if (parsed is { Count: > 0 })
                {
                    _languages.AddRange(parsed);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to read languages.json");
            }
        }

        foreach (var file in Directory.EnumerateFiles(locDir, "*.json"))
        {
            var name = Path.GetFileNameWithoutExtension(file);
            if (name.Equals("languages", StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file));
                if (dict != null)
                {
                    _dictionaries[name] = new Dictionary<string, string>(dict, StringComparer.OrdinalIgnoreCase);
                    if (!_languages.Any(l => l.Code.Equals(name, StringComparison.OrdinalIgnoreCase)))
                    {
                        _languages.Add(new LanguageOption(name, name));
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to load localization file {File}", file);
            }
        }

        if (!_languages.Any(l => l.Code.Equals("auto", StringComparison.OrdinalIgnoreCase)))
        {
            _languages.Insert(0, new LanguageOption("auto", "Auto (System)"));
        }

        _logger.LogInformation("Loaded {Count} localization dictionary(s): {Languages}",
            _dictionaries.Count, string.Join(", ", _dictionaries.Keys));
    }
}
