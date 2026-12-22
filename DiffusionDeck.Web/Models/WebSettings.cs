namespace DiffusionDeck.Web.Models;

public class WebSettings
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = 0;
    public string FileExtensions { get; set; } = ".png, .jpg, .jpeg, .webp, .mp4, .webm";
    public int PageSize { get; set; } = 100;
    public int ThumbnailSize { get; set; } = 224;
    public bool DarkMode { get; set; } = true;
    public bool BlurNsfw { get; set; } = true;
    public bool HideNsfw { get; set; } = false;
    public bool HideDeleted { get; set; } = true;
    public bool HideUnavailable { get; set; } = true;
    public bool ShowFilenames { get; set; } = false;
    public bool LoopVideo { get; set; } = true;
    public string SortBy { get; set; } = "Date Created";
    public string SortDirection { get; set; } = "Z-A";
    public List<string> NsfwTags { get; set; } = ["nsfw", "nude", "naked", "explicit"];
    public bool AutoTagNsfw { get; set; } = false;
    public bool StoreWorkflow { get; set; } = true;
    public bool EnableFolderWatch { get; set; } = true;
    public bool AutoRefreshOnWatch { get; set; } = true;
    public bool FolderWatchInitialized { get; set; } = false;
    public List<string> QuickCopyFolders { get; set; } = new();
    public List<string> ModelFolders { get; set; } = new();
    public Dictionary<string, string> ModelFolderCategories { get; set; } = new();
    public string ExtraModelPathsYaml { get; set; } = string.Empty;
    public string CivitaiApiKey { get; set; } = string.Empty;
    public string Language { get; set; } = "auto";
    public bool AutoCheckUpdates { get; set; } = true;
    public DateTime? LastUpdateCheckUtc { get; set; }
}
