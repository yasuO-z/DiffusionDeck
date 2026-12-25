using DiffusionDeck.Database.Models;
using ComfyNode = DiffusionDeck.ComfyUI.Node;
using ComfyInput = DiffusionDeck.ComfyUI.Input;

namespace DiffusionDeck.Database.Tests;

[Collection("Database")]
public class DataStoreFolderAndImageTests
{
    [Fact]
    public async Task Create_CreatesNestedDirectoryAndIsIdempotent()
    {
        using var tds = await TempDataStore.CreateAsync();
        Assert.True(File.Exists(tds.DbPath));

        // Second Create call should succeed cleanly without errors
        await tds.Store.Create(() => new object(), _ => { });
        Assert.Equal(0, tds.Store.GetTotal());
    }

    [Fact]
    public async Task FolderCrud_AndFlags_AndUpsert()
    {
        using var tds = await TempDataStore.CreateAsync();
        var rootPath = tds.CreateSubDir("root1");

        var id1 = tds.Store.AddRootFolder(rootPath, watched: false, recursive: false);
        Assert.True(id1 > 0);

        // Upsert same path updates flags and preserves id
        var id2 = tds.Store.AddRootFolder(rootPath, watched: true, recursive: true);
        Assert.Equal(id1, id2);

        var roots = tds.Store.GetRootFolders().ToList();
        Assert.Single(roots);
        Assert.True(roots[0].Watched);
        Assert.True(roots[0].Recursive);

        tds.Store.SetFolderWatched(id1, false);
        tds.Store.SetFolderRecursive(id1, false);
        var snapshot = tds.Store.GetFoldersSnapshot();
        Assert.Single(snapshot);
        Assert.False(snapshot[0].Watched);
        Assert.False(snapshot[0].Recursive);

        var folders = tds.Store.GetFolders().ToList();
        Assert.Single(folders);
    }

    [Fact]
    public async Task FolderCrud_PopulatesFolderDbTiming()
    {
        using var tds = await TempDataStore.CreateAsync();
        var rootPath = tds.CreateSubDir("timed_root");

        var addTiming = new FolderDbTiming();
        var id = tds.Store.AddRootFolder(rootPath, watched: true, recursive: true, timing: addTiming);
        Assert.True(id > 0);
        Assert.Equal(1, addTiming.RowCount);
        Assert.True(addTiming.OpenConnectionTicks >= 0);
        Assert.True(addTiming.LockWaitTicks >= 0);
        Assert.True(addTiming.SqlExecuteTicks >= 0);
        Assert.True(addTiming.CloseTicks >= 0);
        Assert.True(addTiming.TotalMeasuredTicks > 0);

        var rootsTiming = new FolderDbTiming();
        var roots = tds.Store.GetRootFolders(rootsTiming).ToList();
        Assert.Single(roots);
        Assert.Equal(1, rootsTiming.RowCount);
        Assert.True(rootsTiming.TotalMeasuredTicks > 0);

        var foldersTiming = new FolderDbTiming();
        var folders = tds.Store.GetFolders(foldersTiming).ToList();
        Assert.Single(folders);
        Assert.Equal(1, foldersTiming.RowCount);
        Assert.True(foldersTiming.TotalMeasuredTicks > 0);

        var snapshotTiming = new FolderDbTiming();
        var snapshot = tds.Store.GetFoldersSnapshot(snapshotTiming);
        Assert.Single(snapshot);
        Assert.Equal(1, snapshotTiming.RowCount);
        Assert.True(snapshotTiming.TotalMeasuredTicks > 0);

        var watchedTiming = new FolderDbTiming();
        tds.Store.SetFolderWatched(id, false, watchedTiming);
        Assert.Equal(1, watchedTiming.RowCount);
        Assert.True(watchedTiming.TotalMeasuredTicks > 0);

        var recursiveTiming = new FolderDbTiming();
        tds.Store.SetFolderRecursive(id, false, recursiveTiming);
        Assert.Equal(1, recursiveTiming.RowCount);
        Assert.True(recursiveTiming.TotalMeasuredTicks > 0);

        tds.SeedImage(tds.MakeImage(id, rootPath, "img.png"));
        var removeTiming = new FolderDbTiming();
        var removedImages = tds.Store.RemoveFolder(id, removeTiming);
        Assert.Equal(1, removedImages);
        Assert.Equal(1, removeTiming.RowCount);
        Assert.True(removeTiming.TotalMeasuredTicks > 0);
    }

    [Fact]
    public async Task EnsureFolderExists_AndExt_CreatesNestedFoldersAndCachesAndRejectsOutsideRoot()
    {
        using var tds = await TempDataStore.CreateAsync();
        var rootPath = tds.CreateSubDir("root");
        var rootId = tds.Store.AddRootFolder(rootPath, watched: true, recursive: true);

        var deepPath = Path.Combine(rootPath, "a", "b", "c");
        var outsidePath = Path.Combine(tds.TempDir, "outside");

        using var db = tds.Store.OpenConnection();
        var cache = new Dictionary<string, Folder>();

        Assert.False(tds.Store.EnsureFolderExists(db, outsidePath, cache, out var badId));
        Assert.Equal(-1, badId);

        Assert.True(tds.Store.EnsureFolderExists(db, rootPath, cache, out var gotRootId));
        Assert.Equal(rootId, gotRootId);

        var timing = new DbWriteTiming();
        Assert.True(tds.Store.EnsureFolderExists(db, deepPath, cache, out var deepId, timing));
        Assert.True(deepId > 0);
        Assert.Equal(1, timing.EnsureFolderCalls);

        // Cache hit
        Assert.True(tds.Store.EnsureFolderExists(db, deepPath, cache, out var cachedId));
        Assert.Equal(deepId, cachedId);

        // Mark unavailable and ensure it flips back to available via cache
        tds.Store.SetSubfoldersUnavailableByPrefix(Path.Combine(rootPath, "a"), unavailable: true);
        cache[deepPath].Unavailable = true;
        Assert.True(tds.Store.EnsureFolderExists(db, deepPath, cache, out var restoredId));
        Assert.Equal(deepId, restoredId);
        Assert.False(cache[deepPath].Unavailable);

        // Static EnsureFolderExistsExt
        var extPath = Path.Combine(rootPath, "x", "y");
        Assert.False(DataStore.EnsureFolderExistsExt(db, outsidePath, cache, out var extBad));
        Assert.Equal(-1, extBad);
        Assert.True(DataStore.EnsureFolderExistsExt(db, extPath, cache, out var extId));
        Assert.True(extId > 0);
    }

    [Fact]
    public async Task SubfolderAvailability_SetPrefixPruneAndSync()
    {
        using var tds = await TempDataStore.CreateAsync();
        var rootPath = tds.CreateSubDir("root");
        var rootId = tds.Store.AddRootFolder(rootPath, true, true);
        var existingSub = tds.CreateSubDir("root", "existing");
        var missingEmptySub = Path.Combine(rootPath, "missing_empty");
        var missingWithImg = Path.Combine(rootPath, "missing_with_img");

        using (var db = tds.Store.OpenConnection())
        {
            var cache = new Dictionary<string, Folder>();
            tds.Store.EnsureFolderExists(db, existingSub, cache, out _);
            tds.Store.EnsureFolderExists(db, missingEmptySub, cache, out _);
            tds.Store.EnsureFolderExists(db, missingWithImg, cache, out _);
        }

        tds.SeedImage(tds.MakeImage(rootId, missingWithImg, "keep.png"));

        Assert.Equal(0, tds.Store.SetSubfoldersUnavailableByPrefix("", true));
        Assert.Equal(0, tds.Store.SetSubfoldersUnavailableByPrefix(Path.DirectorySeparatorChar.ToString(), true));

        var marked = tds.Store.SetSubfoldersUnavailableByPrefix(missingWithImg, true);
        Assert.Equal(1, marked);

        // Sync marks missingWithImg unavailable and prunes missingEmptySub
        var changed = tds.Store.SyncSubfolderAvailability([rootId]);
        Assert.True(changed >= 1);

        var remainingPaths = tds.Store.GetFoldersSnapshot().ConvertAll(f => f.Path);
        Assert.Contains(existingSub, remainingPaths);
        Assert.Contains(missingWithImg, remainingPaths);
        Assert.DoesNotContain(missingEmptySub, remainingPaths);
    }

    [Fact]
    public async Task ImageCrud_AddUpdateMovePrefixRemoveAndCascadeFolder()
    {
        using var tds = await TempDataStore.CreateAsync();
        var rootPath = tds.CreateSubDir("root");
        var subPath = tds.CreateSubDir("root", "sub_100%");
        var rootId = tds.Store.AddRootFolder(rootPath, true, true);

        using var db = tds.Store.OpenConnection();
        var cache = new Dictionary<string, Folder>();

        // Empty AddImages returns 0
        Assert.Equal(0, tds.Store.AddImages(db, [], [], cache, CancellationToken.None));

        var img1 = tds.MakeImage(rootId, subPath, "one.png", prompt: "p1", sampler: "CustomDbSampler");
        var dup = tds.MakeImage(rootId, subPath, "one.png", prompt: "p1-dup");
        var orphan = tds.MakeImage(rootId, Path.Combine(tds.TempDir, "orphan"), "orphan.png");

        var timing = new DbWriteTiming();
        var added = tds.Store.AddImages(db, [img1, dup, orphan], [], cache, CancellationToken.None, timing);
        Assert.Equal(2, added); // duplicate path skipped while Id assignment remains aligned
        Assert.True(img1.Id > 0);
        Assert.Equal(0, dup.Id);
        Assert.True(orphan.Id > 0);
        Assert.NotEqual(img1.Id, orphan.Id);
        Assert.True(orphan.HasError);
        Assert.Contains("CustomDbSampler", QueryBuilder.Samplers);
        Assert.True(timing.ImageInsertSqlTicks >= 0);

        // Inserting a duplicate of an already-persisted image returns 0 and leaves Id unset
        var alreadyExists = tds.MakeImage(rootId, subPath, "one.png", prompt: "p1-dup2");
        Assert.Equal(0, tds.Store.AddImages(db, [alreadyExists], [], cache, CancellationToken.None));
        Assert.Equal(0, alreadyExists.Id);

        // Canceled token adds 0
        using (var cts = new CancellationTokenSource())
        {
            cts.Cancel();
            var cancelledImg = tds.MakeImage(rootId, subPath, "cancelled.png");
            Assert.Equal(0, tds.Store.AddImages(db, [cancelledImg], [], cache, cts.Token));
        }

        // Existence and state lookup
        Assert.True(tds.Store.ImageExists(img1.Path));
        Assert.False(tds.Store.ImageExists(Path.Combine(subPath, "nope.png")));
        Assert.NotNull(tds.Store.GetImage(img1.Id));
        Assert.NotNull(tds.Store.GetImageFileStateByPath(img1.Path));
        Assert.Single(tds.Store.GetImagesUnderDirectoryPrefix(subPath));
        Assert.Empty(tds.Store.GetImagesUnderDirectoryPrefix("   "));
        Assert.NotEmpty(tds.Store.GetImagePaths());
        Assert.Single(tds.Store.GetImagePaths([img1.Id]));

        // UpdateImagesByPath preserves Favorite/Rating unless included
        tds.Store.SetFavorite(img1.Id, true);
        tds.Store.SetRating(img1.Id, 5);
        tds.Store.SetNSFW(img1.Id, true);

        var updatedModel = tds.MakeImage(rootId, subPath, "one.png", prompt: "p1-updated", favorite: false, rating: 1, nsfw: false);
        var updatedCount = tds.Store.UpdateImagesByPath(db, [updatedModel], [nameof(Image.NSFW)], cache, CancellationToken.None);
        Assert.Equal(1, updatedCount);

        var reloaded = tds.Store.GetImage(img1.Id);
        Assert.Equal("p1-updated", reloaded.Prompt);
        Assert.True(reloaded.Favorite);
        Assert.Equal(5, reloaded.Rating);
        Assert.True(reloaded.NSFW); // NSFW uses OR when included

        // MoveImage (both overloads)
        var newPath1 = Path.Combine(rootPath, "moved1.png");
        tds.Store.MoveImage(img1.Id, newPath1, cache);
        Assert.Equal(newPath1, tds.Store.GetImage(img1.Id).Path);

        var newPath2 = Path.Combine(subPath, "moved2.png");
        tds.Store.MoveImage(db, img1.Id, newPath2, cache);
        Assert.Equal(newPath2, tds.Store.GetImage(img1.Id).Path);

        // Attach a node to img1 to verify cascading delete on RemoveFolder
        var node = new ComfyNode { Id = "1", Name = "KSampler", ImageRef = img1, Inputs = [new ComfyInput("steps", 20)] };
        tds.Store.AddNodes(db, [node], CancellationToken.None);

        // RemoveImages empty is a no-op
        tds.Store.RemoveImages([]);
        tds.Store.RemoveImage(orphan.Id);
        Assert.False(tds.Store.ImageExists(orphan.Path));

        // RemoveFolder cascades images, nodes, properties, subfolders
        var removedCount = tds.Store.RemoveFolder(rootId);
        Assert.Equal(1, removedCount);
        Assert.Equal(0, tds.Store.GetTotal());
        Assert.Empty(tds.Store.GetFoldersSnapshot());
        Assert.Empty(tds.Store.GetDistinctNodeNames());
    }
}
