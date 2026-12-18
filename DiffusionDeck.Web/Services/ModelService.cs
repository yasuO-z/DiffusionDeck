using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using DiffusionDeck.Common;
using DiffusionDeck.Database;
using DiffusionDeck.IO;
using CommonModel = DiffusionDeck.Common.Model;

namespace DiffusionDeck.Web.Services;

public class CivitaiModelInfo
{
    public long ModelId { get; set; }
    public long VersionId { get; set; }
    public string? ModelName { get; set; }
    public string? VersionName { get; set; }
    public string? ModelType { get; set; }
    public string? BaseModel { get; set; }
    public List<string> TrainedWords { get; set; } = new();
    public string? PreviewImageUrl { get; set; }
    public bool PreviewIsVideo { get; set; }
    public bool PreviewNsfw { get; set; }
    public bool NotFound { get; set; }
    public string SourceHost { get; set; } = "civitai.com";
    public bool TriedRedFallback { get; set; }
    public string? QueriedHash { get; set; }
    public DateTime SyncedAtUtc { get; set; }

    public string PageUrl => ModelId > 0
        ? $"https://{(string.IsNullOrWhiteSpace(SourceHost) ? "civitai.com" : SourceHost)}/models/{ModelId}{(VersionId > 0 ? $"?modelVersionId={VersionId}" : string.Empty)}"
        : string.Empty;
}

public class LocalModelRecord
{
    public string FullPath { get; set; } = string.Empty;
    public string RelativePath { get; set; } = string.Empty;
    public string RootFolder { get; set; } = string.Empty;
    public string? Category { get; set; }
    public string Filename { get; set; } = string.Empty;
    public string Extension { get; set; } = string.Empty;
    public long FileSize { get; set; }
    public long LastWriteTicks { get; set; }
    public string? LegacyHash { get; set; }
    public string? Sha256 { get; set; }
    public string? AutoV2 => !string.IsNullOrEmpty(Sha256) && Sha256.Length >= 10 ? Sha256[..10] : null;
    public string? LocalPreviewPath { get; set; }
    public string? MetadataBaseModel { get; set; }
    public List<string> MetadataTags { get; set; } = new();
    public CivitaiModelInfo? Civitai { get; set; }
    public string PreviewKey => MediaUrl.PathToken(FullPath);
}

public record ModelTaskStatus(bool IsBusy, int Processed, int Total, string Message);

public class ModelService : IDisposable
{
    private static readonly string[] ModelExtensions = [".safetensors", ".ckpt", ".pt", ".pth", ".gguf"];
    private static readonly JsonSerializerOptions CacheJsonOptions = new() { WriteIndented = true };

    private sealed class ModelCachePayload
    {
        public List<LocalModelRecord> LocalModels { get; set; } = new();
        public Dictionary<string, CivitaiModelInfo> HashCivitai { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private readonly SettingsService _settingsService;
    private readonly ILogger<ModelService> _logger;
    private readonly HttpClient _httpClient;
    private readonly string _cachePath;
    private readonly object _lock = new();

    private List<LocalModelRecord> _localModels = new();
    private Dictionary<string, CivitaiModelInfo> _hashCivitai = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? _cts;

    public ModelTaskStatus Status { get; private set; } = new(false, 0, 0, "Idle");
    public event Action? OnChanged;

    public ModelService(SettingsService settingsService, ILogger<ModelService> logger)
    {
        _settingsService = settingsService;
        _logger = logger;
        var baseDir = AppInfo.DataDir;
        Directory.CreateDirectory(baseDir);
        _cachePath = Path.Combine(baseDir, "model-cache.json");

        _httpClient = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(25)
        };
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd($"DiffusionDeck/{AppInfo.VersionString}");

        LoadCache();
        PushModelsToQueryBuilder();
    }

    public List<LocalModelRecord> GetLocalModels()
    {
        lock (_lock)
        {
            return _localModels.ToList();
        }
    }

    public string? GetLocalPreviewPathByKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key)) return null;
        lock (_lock)
        {
            var rec = _localModels.FirstOrDefault(m => string.Equals(m.PreviewKey, key, StringComparison.OrdinalIgnoreCase));
            if (rec != null && !string.IsNullOrEmpty(rec.LocalPreviewPath) && File.Exists(rec.LocalPreviewPath))
            {
                return rec.LocalPreviewPath;
            }
            return null;
        }
    }

    public CivitaiModelInfo? GetCachedCivitaiByHash(string? hash)
    {
        if (string.IsNullOrWhiteSpace(hash)) return null;
        var norm = hash.Trim().ToLowerInvariant();
        lock (_lock)
        {
            if (_hashCivitai.TryGetValue(norm, out var direct)) return direct;
            if (norm.Length >= 10 && _hashCivitai.TryGetValue(norm[..10], out var autoV2)) return autoV2;
            return null;
        }
    }

    public (LocalModelRecord? Local, CivitaiModelInfo? Civitai) MatchLibraryModel(string? name, string? hash)
    {
        var normHash = string.IsNullOrWhiteSpace(hash) ? null : hash.Trim().ToLowerInvariant();
        var normStem = string.IsNullOrWhiteSpace(name) ? null : Path.GetFileNameWithoutExtension(name.Trim());

        lock (_lock)
        {
            LocalModelRecord? local = null;

            if (!string.IsNullOrEmpty(normHash))
            {
                local = _localModels.FirstOrDefault(m =>
                    string.Equals(m.AutoV2, normHash, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(m.LegacyHash, normHash, StringComparison.OrdinalIgnoreCase)
                    || (!string.IsNullOrEmpty(m.Sha256) && m.Sha256.StartsWith(normHash, StringComparison.OrdinalIgnoreCase)));
            }

            if (local == null && !string.IsNullOrEmpty(normStem))
            {
                local = _localModels.FirstOrDefault(m =>
                    string.Equals(m.Filename, normStem, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(Path.GetFileName(m.FullPath), name?.Trim(), StringComparison.OrdinalIgnoreCase));
            }

            CivitaiModelInfo? civitai = local?.Civitai;
            if (civitai == null && !string.IsNullOrEmpty(normHash))
            {
                _hashCivitai.TryGetValue(normHash, out civitai);
            }

            return (local, civitai);
        }
    }

    public void AddModelFolder(string folderPath, string? category = null)
    {
        if (string.IsNullOrWhiteSpace(folderPath)) return;
        var norm = NormalizePath(folderPath);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        _settingsService.Update(s =>
        {
            s.ModelFolders ??= new List<string>();
            s.ModelFolderCategories ??= new Dictionary<string, string>();
            if (!s.ModelFolders.Any(f => string.Equals(NormalizePath(f), norm, comparison)))
            {
                s.ModelFolders.Add(norm);
            }
            if (!string.IsNullOrWhiteSpace(category))
            {
                s.ModelFolderCategories[norm] = category.Trim();
            }
        });
        _logger.LogInformation("Added model folder: {Path} (category={Category})", norm, category ?? "-");
    }

    public int ImportModelFolders(IEnumerable<(string Path, string? Category)> entries, string? yamlSourcePath = null)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        int added = 0;

        _settingsService.Update(s =>
        {
            s.ModelFolders ??= new List<string>();
            s.ModelFolderCategories ??= new Dictionary<string, string>();
            if (!string.IsNullOrWhiteSpace(yamlSourcePath))
            {
                s.ExtraModelPathsYaml = yamlSourcePath.Trim();
            }

            foreach (var (rawPath, category) in entries)
            {
                if (string.IsNullOrWhiteSpace(rawPath)) continue;
                var norm = NormalizePath(rawPath);
                if (!s.ModelFolders.Any(f => string.Equals(NormalizePath(f), norm, comparison)))
                {
                    s.ModelFolders.Add(norm);
                    added++;
                }
                if (!string.IsNullOrWhiteSpace(category))
                {
                    s.ModelFolderCategories[norm] = category.Trim();
                }
            }
        });

        _logger.LogInformation("Imported {Added} model folder(s) (yaml={Yaml})", added, yamlSourcePath ?? "-");
        OnChanged?.Invoke();
        return added;
    }

    public string? GetFolderCategory(string folderPath)
    {
        var norm = NormalizePath(folderPath);
        var map = _settingsService.Current.ModelFolderCategories;
        if (map == null || map.Count == 0) return null;
        if (map.TryGetValue(norm, out var exact)) return exact;
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return map.FirstOrDefault(kv => string.Equals(NormalizePath(kv.Key), norm, comparison)).Value;
    }

    public void RemoveModelFolder(string folderPath)
    {
        var norm = NormalizePath(folderPath);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        _settingsService.Update(s =>
        {
            s.ModelFolders?.RemoveAll(f => string.Equals(NormalizePath(f), norm, comparison));
            if (s.ModelFolderCategories != null)
            {
                var toRemove = s.ModelFolderCategories.Keys
                    .Where(k => string.Equals(NormalizePath(k), norm, comparison))
                    .ToList();
                foreach (var k in toRemove) s.ModelFolderCategories.Remove(k);
            }
        });
        lock (_lock)
        {
            _localModels.RemoveAll(m => string.Equals(NormalizePath(m.RootFolder), norm, comparison));
            SaveCacheLocked();
        }
        PushModelsToQueryBuilder();
        _logger.LogInformation("Removed model folder: {Path}", norm);
        OnChanged?.Invoke();
    }

    public void Cancel()
    {
        lock (_lock)
        {
            _cts?.Cancel();
        }
    }

    public bool TryStartScanFolders(bool computeSha256 = false)
    {
        CancellationToken token;
        lock (_lock)
        {
            if (Status.IsBusy) return false;
            _cts = new CancellationTokenSource();
            token = _cts.Token;
            UpdateStatusLocked(new ModelTaskStatus(true, 0, 0, "Discovering checkpoint files..."));
        }
        OnChanged?.Invoke();

        _ = Task.Run(() => RunScanFoldersAsync(computeSha256, token), CancellationToken.None);
        return true;
    }

    public bool TryStartComputeAllSha256()
    {
        CancellationToken token;
        lock (_lock)
        {
            if (Status.IsBusy) return false;
            _cts = new CancellationTokenSource();
            token = _cts.Token;
            UpdateStatusLocked(new ModelTaskStatus(true, 0, 0, "Preparing SHA256 calculation..."));
        }
        OnChanged?.Invoke();

        _ = Task.Run(() => RunComputeAllSha256Async(token), CancellationToken.None);
        return true;
    }

    public bool TryStartSyncAllWithCivitai(bool forceRefresh = false)
    {
        CancellationToken token;
        lock (_lock)
        {
            if (Status.IsBusy) return false;
            _cts = new CancellationTokenSource();
            token = _cts.Token;
            UpdateStatusLocked(new ModelTaskStatus(true, 0, 0, "Starting Civitai sync..."));
        }
        OnChanged?.Invoke();

        _ = Task.Run(() => RunSyncAllCivitaiAsync(forceRefresh, token), CancellationToken.None);
        return true;
    }

    public async Task<string?> ComputeSingleSha256Async(string fullPath, CancellationToken ct = default)
    {
        if (!File.Exists(fullPath)) return null;
        var sw = Stopwatch.StartNew();
        var sha = await Task.Run(() => HashFunctions.CalculateSHA256(fullPath, ct), ct);
        sw.Stop();

        lock (_lock)
        {
            var rec = _localModels.FirstOrDefault(m => m.FullPath == fullPath);
            if (rec != null)
            {
                rec.Sha256 = sha;
                if (rec.Civitai == null && !string.IsNullOrEmpty(rec.AutoV2) && _hashCivitai.TryGetValue(rec.AutoV2, out var cached))
                {
                    rec.Civitai = cached;
                }
                SaveCacheLocked();
            }
        }

        PushModelsToQueryBuilder();
        _logger.LogInformation("Computed SHA256 for {File} in {ElapsedMs}ms (AutoV2={AutoV2})",
            Path.GetFileName(fullPath), sw.ElapsedMilliseconds, sha[..10]);
        OnChanged?.Invoke();
        return sha;
    }

    public async Task<(CivitaiModelInfo? Info, string? Error)> LookupCivitaiByHashAsync(
        string hash,
        bool forceRefresh = false,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(hash)) return (null, "Hash is empty.");
        var normHash = hash.Trim().ToLowerInvariant();

        if (!forceRefresh)
        {
            var cached = GetCachedCivitaiByHash(normHash);
            if (cached != null)
            {
                bool needsRetry = (!cached.TriedRedFallback && (cached.NotFound || string.IsNullOrEmpty(cached.PreviewImageUrl)))
                    || (normHash.Length == 64 && cached.NotFound && (cached.QueriedHash?.Length ?? 0) < 64);
                if (!needsRetry)
                {
                    AttachCivitaiToMatchingLocal(normHash, cached);
                    return (cached, null);
                }
            }
        }

        var (comInfo, comNotFound, comErr) = await QueryCivitaiHostAsync("civitai.com", normHash, ct);

        // If civitai.com matched AND returned a preview image, we're done
        if (comInfo != null && !string.IsNullOrEmpty(comInfo.PreviewImageUrl))
        {
            comInfo.QueriedHash = normHash;
            StoreCivitaiResult(normHash, comInfo);
            _logger.LogInformation("Civitai matched hash={Hash} on civitai.com => '{Model}' ({Version}, base={Base})",
                normHash, comInfo.ModelName ?? "-", comInfo.VersionName ?? "-", comInfo.BaseModel ?? "-");
            return (comInfo, null);
        }

        // Otherwise (404, error, or missing preview image), automatically retry on civitai.red
        var reason = comInfo != null
            ? "missing preview image"
            : (comNotFound ? "404 on civitai.com" : $"error on civitai.com ({comErr})");
        _logger.LogInformation("Retrying Civitai lookup on civitai.red for hash={Hash} ({Reason})", normHash, reason);

        var (redInfo, redNotFound, redErr) = await QueryCivitaiHostAsync("civitai.red", normHash, ct);

        if (redInfo != null)
        {
            var finalInfo = MergeCivitaiResults(comInfo, redInfo);
            finalInfo.TriedRedFallback = true;
            finalInfo.QueriedHash = normHash;
            StoreCivitaiResult(normHash, finalInfo);
            _logger.LogInformation("Civitai matched hash={Hash} via civitai.red => '{Model}' ({Version}, base={Base}, hasImage={HasImage})",
                normHash, finalInfo.ModelName ?? "-", finalInfo.VersionName ?? "-", finalInfo.BaseModel ?? "-", !string.IsNullOrEmpty(finalInfo.PreviewImageUrl));
            return (finalInfo, null);
        }

        if (comInfo != null)
        {
            comInfo.TriedRedFallback = true;
            comInfo.QueriedHash = normHash;
            StoreCivitaiResult(normHash, comInfo);
            _logger.LogInformation("Civitai matched hash={Hash} on civitai.com without preview image (civitai.red also had no image)", normHash);
            return (comInfo, null);
        }

        if (comNotFound && redNotFound)
        {
            var notFound = new CivitaiModelInfo
            {
                NotFound = true,
                TriedRedFallback = true,
                QueriedHash = normHash,
                SyncedAtUtc = DateTime.UtcNow
            };
            StoreCivitaiResult(normHash, notFound);
            _logger.LogInformation("Civitai lookup 404 on both civitai.com and civitai.red for hash={Hash}", normHash);
            return (notFound, null);
        }

        return (null, redErr ?? comErr ?? "Civitai lookup failed.");
    }

    private async Task<(CivitaiModelInfo? Info, bool IsNotFound, string? Error)> QueryCivitaiHostAsync(
        string host,
        string normHash,
        CancellationToken ct)
    {
        try
        {
            var url = $"https://{host}/api/v1/model-versions/by-hash/{Uri.EscapeDataString(normHash)}";
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            var apiKey = _settingsService.Current.CivitaiApiKey;
            if (!string.IsNullOrWhiteSpace(apiKey))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());
            }

            using var resp = await _httpClient.SendAsync(req, ct);
            if (resp.StatusCode == HttpStatusCode.NotFound)
            {
                return (null, true, null);
            }

            if (!resp.IsSuccessStatusCode)
            {
                var err = $"{host}: HTTP {(int)resp.StatusCode} ({resp.ReasonPhrase})";
                _logger.LogWarning("Civitai lookup failed for hash={Hash}: {Error}", normHash, err);
                return (null, false, err);
            }

            var json = await resp.Content.ReadAsStringAsync(ct);
            var info = ParseCivitaiVersionJson(json, host);
            return (info, false, null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Civitai lookup error on {Host} for hash={Hash}", host, normHash);
            return (null, false, $"{host}: {ex.Message}");
        }
    }

    public static CivitaiModelInfo MergeCivitaiResults(CivitaiModelInfo? primary, CivitaiModelInfo fallbackRed)
    {
        if (primary == null)
        {
            fallbackRed.SourceHost = "civitai.red";
            fallbackRed.TriedRedFallback = true;
            return fallbackRed;
        }

        bool useRedPreview = !string.IsNullOrWhiteSpace(fallbackRed.PreviewImageUrl);
        return new CivitaiModelInfo
        {
            ModelId = primary.ModelId > 0 ? primary.ModelId : fallbackRed.ModelId,
            VersionId = primary.VersionId > 0 ? primary.VersionId : fallbackRed.VersionId,
            ModelName = !string.IsNullOrWhiteSpace(primary.ModelName) ? primary.ModelName : fallbackRed.ModelName,
            VersionName = !string.IsNullOrWhiteSpace(primary.VersionName) ? primary.VersionName : fallbackRed.VersionName,
            ModelType = !string.IsNullOrWhiteSpace(primary.ModelType) ? primary.ModelType : fallbackRed.ModelType,
            BaseModel = !string.IsNullOrWhiteSpace(primary.BaseModel) ? primary.BaseModel : fallbackRed.BaseModel,
            TrainedWords = primary.TrainedWords.Count > 0 ? primary.TrainedWords : fallbackRed.TrainedWords,
            PreviewImageUrl = useRedPreview ? fallbackRed.PreviewImageUrl : primary.PreviewImageUrl,
            PreviewIsVideo = useRedPreview ? fallbackRed.PreviewIsVideo : primary.PreviewIsVideo,
            PreviewNsfw = primary.PreviewNsfw || fallbackRed.PreviewNsfw,
            SourceHost = useRedPreview ? "civitai.red" : primary.SourceHost,
            NotFound = false,
            TriedRedFallback = true,
            SyncedAtUtc = DateTime.UtcNow
        };
    }

    public static CivitaiModelInfo ParseCivitaiVersionJson(string json, string sourceHost = "civitai.com")
    {
        var info = new CivitaiModelInfo
        {
            SourceHost = sourceHost,
            SyncedAtUtc = DateTime.UtcNow
        };
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        if (root.TryGetProperty("id", out var vid) && vid.TryGetInt64(out var versionId))
            info.VersionId = versionId;
        if (root.TryGetProperty("modelId", out var mid) && mid.TryGetInt64(out var modelId))
            info.ModelId = modelId;
        if (root.TryGetProperty("name", out var vname) && vname.ValueKind == JsonValueKind.String)
            info.VersionName = vname.GetString();
        if (root.TryGetProperty("baseModel", out var bm) && bm.ValueKind == JsonValueKind.String)
            info.BaseModel = bm.GetString();

        var triggerSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var propName in new[] { "triggerWords", "trainedWords" })
        {
            if (root.TryGetProperty(propName, out var tw) && tw.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in tw.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String)
                    {
                        var raw = item.GetString();
                        if (string.IsNullOrWhiteSpace(raw)) continue;
                        foreach (var piece in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                        {
                            if (triggerSet.Add(piece))
                            {
                                info.TrainedWords.Add(piece);
                            }
                        }
                    }
                }
            }
        }

        if (root.TryGetProperty("model", out var modelObj) && modelObj.ValueKind == JsonValueKind.Object)
        {
            if (modelObj.TryGetProperty("name", out var mname) && mname.ValueKind == JsonValueKind.String)
                info.ModelName = mname.GetString();
            if (modelObj.TryGetProperty("type", out var mtype) && mtype.ValueKind == JsonValueKind.String)
                info.ModelType = mtype.GetString();
            if (modelObj.TryGetProperty("nsfw", out var nsfwEl) && nsfwEl.ValueKind is JsonValueKind.True or JsonValueKind.False)
                info.PreviewNsfw = nsfwEl.GetBoolean();
        }

        if (root.TryGetProperty("images", out var imgs) && imgs.ValueKind == JsonValueKind.Array)
        {
            string? fallbackUrl = null;
            bool fallbackNsfw = false;

            foreach (var img in imgs.EnumerateArray())
            {
                if (!img.TryGetProperty("url", out var urlEl) || urlEl.ValueKind != JsonValueKind.String)
                {
                    continue;
                }

                var u = urlEl.GetString();
                if (string.IsNullOrWhiteSpace(u)) continue;

                bool isNsfw = false;
                if (img.TryGetProperty("nsfwLevel", out var lvl) && lvl.TryGetInt32(out var lvlInt) && lvlInt >= 4)
                {
                    isNsfw = true;
                }

                bool isVideo = (img.TryGetProperty("type", out var typeEl) && typeEl.ValueKind == JsonValueKind.String
                                && string.Equals(typeEl.GetString(), "video", StringComparison.OrdinalIgnoreCase))
                               || u.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase)
                               || u.EndsWith(".webm", StringComparison.OrdinalIgnoreCase);

                if (!isVideo)
                {
                    info.PreviewImageUrl = u;
                    info.PreviewIsVideo = false;
                    if (isNsfw) info.PreviewNsfw = true;
                    break;
                }

                if (fallbackUrl == null)
                {
                    fallbackUrl = u;
                    fallbackNsfw = isNsfw;
                }
            }

            if (string.IsNullOrEmpty(info.PreviewImageUrl) && fallbackUrl != null)
            {
                info.PreviewImageUrl = fallbackUrl;
                info.PreviewIsVideo = true;
                if (fallbackNsfw) info.PreviewNsfw = true;
            }
        }

        return info;
    }

    private void StoreCivitaiResult(string normHash, CivitaiModelInfo info)
    {
        lock (_lock)
        {
            _hashCivitai[normHash] = info;
            if (normHash.Length >= 10)
            {
                _hashCivitai[normHash[..10]] = info;
            }
            AttachCivitaiLocked(normHash, info);
            SaveCacheLocked();
        }
        OnChanged?.Invoke();
    }

    private void AttachCivitaiToMatchingLocal(string normHash, CivitaiModelInfo info)
    {
        lock (_lock)
        {
            AttachCivitaiLocked(normHash, info);
            SaveCacheLocked();
        }
        OnChanged?.Invoke();
    }

    private void AttachCivitaiLocked(string normHash, CivitaiModelInfo info)
    {
        foreach (var m in _localModels)
        {
            if (string.Equals(m.AutoV2, normHash, StringComparison.OrdinalIgnoreCase)
                || string.Equals(m.Sha256, normHash, StringComparison.OrdinalIgnoreCase)
                || string.Equals(m.LegacyHash, normHash, StringComparison.OrdinalIgnoreCase))
            {
                m.Civitai = info;
            }
        }
    }

    private async Task RunScanFoldersAsync(bool computeSha256, CancellationToken token)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var folders = (_settingsService.Current.ModelFolders ?? new List<string>())
                .Where(f => !string.IsNullOrWhiteSpace(f))
                .Select(NormalizePath)
                .Distinct(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal)
                .ToList();

            var existingByPath = new Dictionary<string, LocalModelRecord>(
                OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
            lock (_lock)
            {
                foreach (var m in _localModels)
                {
                    existingByPath[m.FullPath] = m;
                }
            }

            var discovered = new List<(string Root, string FilePath)>();
            var enumOpts = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                MatchCasing = MatchCasing.CaseInsensitive
            };

            foreach (var root in folders)
            {
                if (token.IsCancellationRequested) break;
                if (!Directory.Exists(root))
                {
                    _logger.LogWarning("Model folder does not exist: {Path}", root);
                    continue;
                }

                foreach (var file in Directory.EnumerateFiles(root, "*", enumOpts))
                {
                    if (token.IsCancellationRequested) break;
                    var ext = Path.GetExtension(file);
                    if (ModelExtensions.Any(e => e.Equals(ext, StringComparison.OrdinalIgnoreCase)))
                    {
                        discovered.Add((root, file));
                    }
                }
            }

            var total = discovered.Count;
            var results = new List<LocalModelRecord>(total);
            int processed = 0;

            SetStatus(new ModelTaskStatus(true, 0, total, $"Scanning 0 / {total} model file(s)..."));

            foreach (var (root, filePath) in discovered)
            {
                if (token.IsCancellationRequested) break;

                try
                {
                    var fi = new FileInfo(filePath);
                    if (!fi.Exists) continue;

                    var category = GetFolderCategory(root);
                    LocalModelRecord rec;
                    if (existingByPath.TryGetValue(filePath, out var cached)
                        && cached.FileSize == fi.Length
                        && cached.LastWriteTicks == fi.LastWriteTimeUtc.Ticks)
                    {
                        rec = cached;
                        rec.Category = category;
                    }
                    else
                    {
                        rec = new LocalModelRecord
                        {
                            FullPath = filePath,
                            RelativePath = Path.GetRelativePath(root, filePath),
                            RootFolder = root,
                            Category = category,
                            Filename = Path.GetFileNameWithoutExtension(filePath),
                            Extension = fi.Extension.ToLowerInvariant(),
                            FileSize = fi.Length,
                            LastWriteTicks = fi.LastWriteTimeUtc.Ticks
                        };
                    }

                    if (string.IsNullOrEmpty(rec.LegacyHash))
                    {
                        rec.LegacyHash = HashFunctions.CalculateHash(filePath);
                    }

                    EnrichFromLocalSidecars(rec);

                    if (computeSha256 && string.IsNullOrEmpty(rec.Sha256))
                    {
                        SetStatus(new ModelTaskStatus(true, processed, total, $"Hashing {rec.Filename} ({processed + 1}/{total})..."));
                        rec.Sha256 = HashFunctions.CalculateSHA256(filePath, token);
                    }

                    if (rec.Civitai == null)
                    {
                        rec.Civitai = GetCachedCivitaiByHash(rec.Sha256)
                            ?? GetCachedCivitaiByHash(rec.AutoV2)
                            ?? GetCachedCivitaiByHash(rec.LegacyHash);
                    }

                    results.Add(rec);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to scan model file {Path}", filePath);
                }

                processed++;
                if (processed % 5 == 0 || processed == total)
                {
                    SetStatus(new ModelTaskStatus(true, processed, total, $"Scanned {processed} / {total} model file(s)..."));
                }
            }

            if (!token.IsCancellationRequested)
            {
                lock (_lock)
                {
                    _localModels = results.OrderBy(m => m.Filename, StringComparer.OrdinalIgnoreCase).ToList();
                    SaveCacheLocked();
                }
                PushModelsToQueryBuilder();
            }

            sw.Stop();
            var msg = token.IsCancellationRequested
                ? $"Model scan cancelled ({processed}/{total})"
                : $"Scanned {results.Count} model(s) in {sw.Elapsed.TotalSeconds:F1}s";
            _logger.LogInformation("{Message}", msg);
            SetStatus(new ModelTaskStatus(false, processed, total, msg));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Model scan failed");
            SetStatus(new ModelTaskStatus(false, 0, 0, $"Scan failed: {ex.Message}"));
        }
        finally
        {
            CleanupCts();
        }

        await Task.CompletedTask;
    }

    private async Task RunComputeAllSha256Async(CancellationToken token)
    {
        var sw = Stopwatch.StartNew();
        int done = 0;
        try
        {
            List<LocalModelRecord> targets;
            lock (_lock)
            {
                targets = _localModels
                    .Where(m => string.IsNullOrEmpty(m.Sha256) && File.Exists(m.FullPath))
                    .ToList();
            }

            int total = targets.Count;
            if (total == 0)
            {
                SetStatus(new ModelTaskStatus(false, 0, 0, "All scanned models already have SHA256 hashes."));
                return;
            }

            foreach (var rec in targets)
            {
                if (token.IsCancellationRequested) break;
                SetStatus(new ModelTaskStatus(true, done, total, $"Computing SHA256 ({done + 1}/{total}): {rec.Filename}"));

                try
                {
                    var sha = HashFunctions.CalculateSHA256(rec.FullPath, token);
                    lock (_lock)
                    {
                        rec.Sha256 = sha;
                        if (rec.Civitai == null && !string.IsNullOrEmpty(rec.AutoV2) && _hashCivitai.TryGetValue(rec.AutoV2, out var cached))
                        {
                            rec.Civitai = cached;
                        }
                        SaveCacheLocked();
                    }
                    done++;
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "SHA256 calculation failed for {Path}", rec.FullPath);
                }
            }

            PushModelsToQueryBuilder();
            sw.Stop();
            var msg = token.IsCancellationRequested
                ? $"SHA256 cancelled ({done}/{total})"
                : $"Computed SHA256 for {done} model(s) in {sw.Elapsed.TotalSeconds:F1}s";
            _logger.LogInformation("{Message}", msg);
            SetStatus(new ModelTaskStatus(false, done, total, msg));
        }
        finally
        {
            CleanupCts();
        }

        await Task.CompletedTask;
    }

    private async Task RunSyncAllCivitaiAsync(bool forceRefresh, CancellationToken token)
    {
        int matched = 0, notFound = 0, failed = 0, processed = 0;
        try
        {
            List<LocalModelRecord> targets;
            lock (_lock)
            {
                targets = _localModels
                    .Where(m => File.Exists(m.FullPath)
                                && (forceRefresh
                                    || m.Civitai == null
                                    || (m.Civitai.NotFound && (m.Civitai.QueriedHash?.Length ?? 0) < 64)
                                    || (!m.Civitai.TriedRedFallback && (m.Civitai.NotFound || string.IsNullOrEmpty(m.Civitai.PreviewImageUrl)))))
                    .ToList();
            }

            int total = targets.Count;
            if (total == 0)
            {
                SetStatus(new ModelTaskStatus(false, 0, 0, "All models are already synced with Civitai."));
                return;
            }

            foreach (var rec in targets)
            {
                if (token.IsCancellationRequested) break;

                // Always ensure full 64-char SHA256 before querying Civitai (same as rgthree-comfy)
                if (string.IsNullOrEmpty(rec.Sha256))
                {
                    SetStatus(new ModelTaskStatus(true, processed, total, $"Hashing SHA256 ({processed + 1}/{total}): {rec.Filename}"));
                    try
                    {
                        var sha = HashFunctions.CalculateSHA256(rec.FullPath, token);
                        lock (_lock)
                        {
                            rec.Sha256 = sha;
                            SaveCacheLocked();
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "SHA256 calculation failed before Civitai sync for {Path}", rec.FullPath);
                        failed++;
                        processed++;
                        continue;
                    }
                }

                var hashToUse = rec.Sha256!;
                SetStatus(new ModelTaskStatus(true, processed, total, $"Syncing Civitai ({processed + 1}/{total}): {rec.Filename}"));

                var shouldRefresh = forceRefresh
                    || (rec.Civitai != null && (!rec.Civitai.TriedRedFallback || (rec.Civitai.QueriedHash?.Length ?? 0) < 64));
                var (info, err) = await LookupCivitaiByHashAsync(hashToUse, shouldRefresh, token);
                if (err != null) failed++;
                else if (info?.NotFound == true) notFound++;
                else if (info != null) matched++;

                processed++;
                if (processed < total && !token.IsCancellationRequested)
                {
                    await Task.Delay(350, token);
                }
            }

            PushModelsToQueryBuilder();
            var msg = token.IsCancellationRequested
                ? $"Civitai sync cancelled ({processed}/{total})"
                : $"Civitai sync complete: {matched} matched, {notFound} not on Civitai, {failed} error(s)";
            _logger.LogInformation("{Message}", msg);
            SetStatus(new ModelTaskStatus(false, processed, total, msg));
        }
        catch (OperationCanceledException)
        {
            SetStatus(new ModelTaskStatus(false, processed, 0, "Civitai sync cancelled."));
        }
        finally
        {
            CleanupCts();
        }
    }

    public static void EnrichFromLocalSidecars(LocalModelRecord rec)
    {
        rec.LocalPreviewPath = FindLocalPreviewImage(rec.FullPath);
        TryLoadSidecarInfo(rec);
        if (rec.Extension.Equals(".safetensors", StringComparison.OrdinalIgnoreCase))
        {
            TryReadSafetensorsMetadata(rec);
        }
    }

    public static string? FindLocalPreviewImage(string modelPath)
    {
        var dir = Path.GetDirectoryName(modelPath);
        if (string.IsNullOrEmpty(dir)) return null;
        var stem = Path.Combine(dir, Path.GetFileNameWithoutExtension(modelPath));

        string[] candidates =
        [
            $"{stem}.preview.png",
            $"{stem}.preview.jpeg",
            $"{stem}.preview.jpg",
            $"{stem}.preview.webp",
            $"{stem}.png",
            $"{stem}.jpg",
            $"{stem}.jpeg",
            $"{stem}.webp",
            $"{modelPath}.preview.png",
            $"{modelPath}.png"
        ];

        foreach (var path in candidates)
        {
            if (File.Exists(path)) return path;
        }
        return null;
    }

    public static void TryLoadSidecarInfo(LocalModelRecord rec)
    {
        var dir = Path.GetDirectoryName(rec.FullPath);
        if (string.IsNullOrEmpty(dir)) return;
        var stem = Path.Combine(dir, Path.GetFileNameWithoutExtension(rec.FullPath));

        string[] sidecars =
        [
            $"{rec.FullPath}.rgthree-info.json",
            $"{stem}.civitai.info",
            $"{stem}.cm-info.json",
            $"{stem}.json"
        ];

        foreach (var path in sidecars)
        {
            if (!File.Exists(path)) continue;
            try
            {
                var json = File.ReadAllText(path);
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object) continue;

                // Extract SHA256 if available in sidecar
                if (string.IsNullOrEmpty(rec.Sha256))
                {
                    if (root.TryGetProperty("sha256", out var shaEl) && shaEl.ValueKind == JsonValueKind.String)
                    {
                        var s = shaEl.GetString()?.Trim().ToLowerInvariant();
                        if (s is { Length: 64 }) rec.Sha256 = s;
                    }
                    else if (root.TryGetProperty("files", out var filesEl) && filesEl.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var f in filesEl.EnumerateArray())
                        {
                            if (f.TryGetProperty("hashes", out var hashesEl) && hashesEl.ValueKind == JsonValueKind.Object
                                && hashesEl.TryGetProperty("SHA256", out var fSha) && fSha.ValueKind == JsonValueKind.String)
                            {
                                var s = fSha.GetString()?.Trim().ToLowerInvariant();
                                if (s is { Length: 64 }) { rec.Sha256 = s; break; }
                            }
                        }
                    }
                }

                // Extract Civitai info if rec.Civitai is missing or incomplete
                if (rec.Civitai == null || rec.Civitai.NotFound || string.IsNullOrEmpty(rec.Civitai.PreviewImageUrl))
                {
                    // rgthree-info.json nests raw Civitai response at raw.civitai
                    if (root.TryGetProperty("raw", out var rawEl) && rawEl.ValueKind == JsonValueKind.Object
                        && rawEl.TryGetProperty("civitai", out var rawCivitai) && rawCivitai.ValueKind == JsonValueKind.Object
                        && rawCivitai.TryGetProperty("modelId", out _))
                    {
                        var parsed = ParseCivitaiVersionJson(rawCivitai.GetRawText(), "civitai.com");
                        parsed.QueriedHash = rec.Sha256;
                        if (parsed.ModelId > 0) rec.Civitai = parsed;
                    }
                    // .civitai.info / .cm-info.json holds the model-version JSON at root
                    else if (root.TryGetProperty("modelId", out _))
                    {
                        var parsed = ParseCivitaiVersionJson(json, "civitai.com");
                        parsed.QueriedHash = rec.Sha256;
                        if (parsed.ModelId > 0) rec.Civitai = parsed;
                    }
                }
            }
            catch
            {
                // Ignore malformed or unrelated sidecar json
            }
        }
    }

    public static void TryReadSafetensorsMetadata(LocalModelRecord rec)
    {
        if (!string.IsNullOrEmpty(rec.MetadataBaseModel) && rec.MetadataTags.Count > 0) return;
        try
        {
            using var fs = File.Open(rec.FullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            Span<byte> lenBytes = stackalloc byte[8];
            if (fs.ReadAtLeast(lenBytes, 8, throwOnEndOfStream: false) < 8) return;

            var headerLen = BitConverter.ToUInt64(lenBytes);
            if (headerLen == 0 || headerLen > 32UL * 1024 * 1024) return;

            var headerBytes = new byte[(int)headerLen];
            if (fs.ReadAtLeast(headerBytes, headerBytes.Length, throwOnEndOfStream: false) < headerBytes.Length) return;

            using var doc = JsonDocument.Parse(headerBytes);
            if (!doc.RootElement.TryGetProperty("__metadata__", out var meta) || meta.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            if (string.IsNullOrEmpty(rec.MetadataBaseModel))
            {
                foreach (var key in new[] { "modelspec.architecture", "ss_base_model_version", "ss_sd_model_name" })
                {
                    if (meta.TryGetProperty(key, out var valEl) && valEl.ValueKind == JsonValueKind.String)
                    {
                        var val = valEl.GetString()?.Trim();
                        if (!string.IsNullOrEmpty(val))
                        {
                            rec.MetadataBaseModel = val;
                            break;
                        }
                    }
                }
            }

            if (rec.MetadataTags.Count == 0 && meta.TryGetProperty("ss_tag_frequency", out var tagFreqEl) && tagFreqEl.ValueKind == JsonValueKind.String)
            {
                var tagFreqJson = tagFreqEl.GetString();
                if (!string.IsNullOrWhiteSpace(tagFreqJson) && tagFreqJson.TrimStart().StartsWith('{'))
                {
                    var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                    using var tfDoc = JsonDocument.Parse(tagFreqJson);
                    foreach (var bucket in tfDoc.RootElement.EnumerateObject())
                    {
                        if (bucket.Value.ValueKind != JsonValueKind.Object) continue;
                        foreach (var tagProp in bucket.Value.EnumerateObject())
                        {
                            var tag = tagProp.Name.Trim();
                            if (string.IsNullOrEmpty(tag)) continue;
                            var cnt = tagProp.Value.TryGetInt32(out var c) ? c : 1;
                            counts[tag] = counts.GetValueOrDefault(tag) + cnt;
                        }
                    }

                    rec.MetadataTags = counts
                        .OrderByDescending(kv => kv.Value)
                        .Take(12)
                        .Select(kv => kv.Key)
                        .ToList();
                }
            }
        }
        catch
        {
            // Ignore unreadable headers
        }
    }

    private void PushModelsToQueryBuilder()
    {
        List<CommonModel> commonModels;
        lock (_lock)
        {
            commonModels = _localModels.Select(m => new CommonModel
            {
                Path = m.RelativePath,
                Filename = m.Filename,
                Hash = m.LegacyHash ?? string.Empty,
                SHA256 = m.Sha256,
                IsLocal = true
            }).ToList();
        }
        QueryBuilder.SetModels(commonModels);
    }

    private void LoadCache()
    {
        if (!File.Exists(_cachePath)) return;
        try
        {
            var json = File.ReadAllText(_cachePath);
            var payload = JsonSerializer.Deserialize<ModelCachePayload>(json);
            if (payload != null)
            {
                lock (_lock)
                {
                    _localModels = payload.LocalModels ?? new List<LocalModelRecord>();
                    _hashCivitai = payload.HashCivitai != null
                        ? new Dictionary<string, CivitaiModelInfo>(payload.HashCivitai, StringComparer.OrdinalIgnoreCase)
                        : new Dictionary<string, CivitaiModelInfo>(StringComparer.OrdinalIgnoreCase);
                }
                _logger.LogInformation("Loaded model cache: {LocalCount} local models, {CivitaiCount} Civitai entries",
                    _localModels.Count, _hashCivitai.Count);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to load model-cache.json; starting with empty model cache");
        }
    }

    private void SaveCacheLocked()
    {
        try
        {
            var payload = new ModelCachePayload
            {
                LocalModels = _localModels,
                HashCivitai = _hashCivitai
            };
            var json = JsonSerializer.Serialize(payload, CacheJsonOptions);
            File.WriteAllText(_cachePath, json);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to save model-cache.json");
        }
    }

    private void UpdateStatusLocked(ModelTaskStatus status) => Status = status;

    private void SetStatus(ModelTaskStatus status)
    {
        lock (_lock)
        {
            Status = status;
        }
        OnChanged?.Invoke();
    }

    private void CleanupCts()
    {
        lock (_lock)
        {
            _cts?.Dispose();
            _cts = null;
        }
        OnChanged?.Invoke();
    }

    private static string NormalizePath(string path)
    {
        var sep = Path.DirectorySeparatorChar;
        var trimmed = path.TrimEnd(sep, Path.AltDirectorySeparatorChar);
        return string.IsNullOrEmpty(trimmed) ? sep.ToString() : trimmed;
    }

    public void Dispose()
    {
        _httpClient.Dispose();
    }
}
