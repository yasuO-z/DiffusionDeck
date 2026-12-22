using DiffusionDeck.Common;
using DiffusionDeck.Database.Models;
using SQLite;

namespace DiffusionDeck.Database.Tests;

[CollectionDefinition("Database", DisableParallelization = true)]
public class DatabaseCollection { }

internal sealed class TempDataStore : IDisposable
{
    public string TempDir { get; }
    public string DbPath { get; }
    public DataStore Store { get; }

    private TempDataStore()
    {
        Logger.Configure(null, _ => { });
        TempDir = Path.Combine(Path.GetTempPath(), $"DiffusionDeckDbTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(TempDir);
        DbPath = Path.Combine(TempDir, "test.db");
        Store = new DataStore(DbPath);
        ResetQueryBuilderStatics();
    }

    public static async Task<TempDataStore> CreateAsync()
    {
        var tds = new TempDataStore();
        await tds.Store.Create(() => new object(), _ => { });
        return tds;
    }

    public static void ResetQueryBuilderStatics()
    {
        QueryBuilder.HideNSFW = false;
        QueryBuilder.HideDeleted = false;
        QueryBuilder.HideUnavailable = false;
        QueryBuilder.SetModels(null);
        QueryBuilder.SetDatabaseSamplers(null);
    }

    public string CreateSubDir(params string[] parts)
    {
        var full = Path.Combine([TempDir, .. parts]);
        Directory.CreateDirectory(full);
        return full;
    }

    public Image MakeImage(
        int rootFolderId,
        string dir,
        string fileName,
        string? prompt = "a cute cat",
        string? negativePrompt = "bad quality",
        int steps = 20,
        string? sampler = "Euler",
        decimal cfgScale = 7.0m,
        long seed = 12345,
        int width = 512,
        int height = 768,
        string? model = "dreamshaper.safetensors",
        string? modelHash = "deadbeef01",
        long fileSize = 1024,
        bool favorite = false,
        bool forDeletion = false,
        bool nsfw = false,
        bool unavailable = false,
        int? rating = null,
        decimal? aestheticScore = null,
        string? workflow = null,
        DateTime? createdDate = null,
        ImageType type = ImageType.Image)
    {
        return new Image
        {
            RootFolderId = rootFolderId,
            Path = Path.Combine(dir, fileName),
            FileName = fileName,
            Prompt = prompt,
            NegativePrompt = negativePrompt,
            Steps = steps,
            Sampler = sampler,
            CFGScale = cfgScale,
            Seed = seed,
            Width = width,
            Height = height,
            Model = model,
            ModelHash = modelHash,
            FileSize = fileSize,
            Favorite = favorite,
            ForDeletion = forDeletion,
            NSFW = nsfw,
            Unavailable = unavailable,
            Rating = rating,
            AestheticScore = aestheticScore,
            Workflow = workflow,
            CreatedDate = createdDate ?? new DateTime(2026, 1, 15, 12, 0, 0),
            ModifiedDate = new DateTime(2026, 1, 15, 12, 0, 0),
            Type = type
        };
    }

    public int SeedImage(Image image, params string[] extraIncludeProperties)
    {
        using var db = Store.OpenConnection();
        var cache = new Dictionary<string, Folder>();
        Store.AddImages(db, [image], extraIncludeProperties, cache, CancellationToken.None);
        return image.Id;
    }

    public void Dispose()
    {
        try
        {
            Store.Close();
        }
        finally
        {
            ResetQueryBuilderStatics();
            Logger.Configure(null, null);
            try
            {
                if (Directory.Exists(TempDir))
                {
                    Directory.Delete(TempDir, recursive: true);
                }
            }
            catch
            {
                // Ignore transient cleanup issues
            }
        }
    }
}
