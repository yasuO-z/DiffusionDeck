using DiffusionDeck.Common;
using DiffusionDeck.Common.Query;
using DiffusionDeck.Database.Models;
using ComfyNode = DiffusionDeck.ComfyUI.Node;
using ComfyInput = DiffusionDeck.ComfyUI.Input;

namespace DiffusionDeck.Database.Tests;

[Collection("Database")]
public class DataStoreMetadataAndSearchTests
{
    [Fact]
    public async Task ImageFlags_SetAndQuery()
    {
        using var tds = await TempDataStore.CreateAsync();
        var root = tds.CreateSubDir("root");
        var rootId = tds.Store.AddRootFolder(root, true, true);
        var id1 = tds.SeedImage(tds.MakeImage(rootId, root, "1.png"));
        var id2 = tds.SeedImage(tds.MakeImage(rootId, root, "2.png"));

        tds.Store.SetFavorite(id1, true);
        tds.Store.SetFavorite([id1, id2], false);
        Assert.False(tds.Store.GetImage(id1).Favorite);

        tds.Store.SetDeleted(id1, true);
        Assert.Single(tds.Store.GetImagesTaggedForDeletion());
        // Shared read-only connection must remain open after GetImagesTaggedForDeletion()
        Assert.NotNull(tds.Store.GetImage(id1));
        tds.Store.SetDeleted([id1, id2], false);
        Assert.Empty(tds.Store.GetImagesTaggedForDeletion());

        tds.Store.SetNSFW(id1, true);
        tds.Store.SetNSFW([id1, id2], false, preserve: true);
        Assert.True(tds.Store.GetImage(id1).NSFW);
        tds.Store.SetNSFW([id1, id2], false, preserve: false);
        Assert.False(tds.Store.GetImage(id1).NSFW);

        tds.Store.SetRating(id1, 4);
        Assert.Equal(4, tds.Store.GetImage(id1).Rating);
        tds.Store.SetRating([id1, id2], null);
        Assert.Null(tds.Store.GetImage(id1).Rating);

        tds.Store.SetUnavailable([id1], true);
        Assert.Equal(1, tds.Store.CountUnavailable());
        Assert.Single(tds.Store.GetUnavailable(true));
        Assert.Single(tds.Store.GetUnavailable(false));

        // Empty lists are no-ops
        tds.Store.SetDeleted([], true);
        tds.Store.SetFavorite([], true);
        tds.Store.SetNSFW([], true);
        tds.Store.SetRating([], 5);
        tds.Store.SetUnavailable([], true);
    }

    [Fact]
    public async Task ComfyNodes_AddUpdateAndDistinctLookups()
    {
        using var tds = await TempDataStore.CreateAsync();
        var root = tds.CreateSubDir("root");
        var rootId = tds.Store.AddRootFolder(root, true, true);
        var img = tds.MakeImage(rootId, root, "n.png");
        tds.SeedImage(img);

        using var db = tds.Store.OpenConnection();
        var timing = new DbWriteTiming();

        var nodes = new[]
        {
            new ComfyNode
            {
                Id = "1",
                Name = "KSampler",
                ImageRef = img,
                Inputs = [new ComfyInput("steps", 20), new ComfyInput("sampler_name", "euler")]
            },
            new ComfyNode
            {
                Id = "2",
                Name = "CLIPTextEncode",
                ImageRef = img,
                Inputs = [new ComfyInput("text", "mountain lake")]
            }
        };

        tds.Store.AddNodes(db, [], CancellationToken.None);
        tds.Store.AddNodes(db, nodes, CancellationToken.None, timing);
        Assert.True(timing.NodePropertyChunks >= 1);

        var names = tds.Store.GetDistinctNodeNames();
        Assert.Contains("KSampler", names);
        Assert.Contains("CLIPTextEncode", names);

        Assert.Equal(3, tds.Store.GetDistinctNodeProperties().Count);
        Assert.Equal(new[] { "steps", "sampler_name" }.OrderBy(x => x),
            tds.Store.GetDistinctNodeProperties("KSampler").OrderBy(x => x));
        Assert.Equal(["text"], tds.Store.GetDistinctNodeProperties("CLIP*"));

        Assert.Equal(["mountain lake"],
            tds.Store.GetDistinctNodePropertyValues("CLIP*", "t*", "mount"));

        // UpdateNodes replaces previous nodes completely
        var replacement = new[]
        {
            new ComfyNode
            {
                Id = "9",
                Name = "CheckpointLoaderSimple",
                ImageRef = img,
                Inputs = [new ComfyInput("ckpt_name", "sdxl.safetensors")]
            }
        };
        tds.Store.UpdateNodes(db, replacement, CancellationToken.None);
        Assert.Equal(["CheckpointLoaderSimple"], tds.Store.GetDistinctNodeNames());
        Assert.Equal(["sdxl.safetensors"], tds.Store.GetDistinctNodePropertyValues("CheckpointLoaderSimple", "ckpt_name"));
    }

    [Fact]
    public async Task Search_LibraryModels_AndPromptStats_EndToEnd()
    {
        using var tds = await TempDataStore.CreateAsync();
        var root = tds.CreateSubDir("root");
        var rootId = tds.Store.AddRootFolder(root, true, true);

        var img1 = tds.MakeImage(rootId, root, "cat.png",
            prompt: "cute cat sitting",
            negativePrompt: "blurry lowres",
            steps: 25,
            model: "dreamshaper",
            modelHash: "aaa111",
            fileSize: 1000,
            favorite: true,
            createdDate: new DateTime(2026, 1, 10));
        var img2 = tds.MakeImage(rootId, root, "dog.png",
            prompt: "cute dog running",
            negativePrompt: "watermark",
            steps: 30,
            model: "animagine",
            modelHash: "bbb222",
            fileSize: 2000,
            nsfw: true,
            createdDate: new DateTime(2026, 1, 20));
        var img3 = tds.MakeImage(rootId, root, "bird.png",
            prompt: "blue bird flying",
            negativePrompt: "blurry lowres",
            steps: 20,
            model: "dreamshaper",
            modelHash: "aaa111",
            fileSize: 3000,
            forDeletion: true,
            createdDate: new DateTime(2026, 1, 30));

        tds.SeedImage(img1);
        tds.SeedImage(img2);
        tds.SeedImage(img3);

        using (var db = tds.Store.OpenConnection())
        {
            tds.Store.AddNodes(db,
            [
                new ComfyNode
                {
                    Id = "1", Name = "CLIPTextEncode", ImageRef = img1,
                    Inputs = [new ComfyInput("text", "golden sunset")]
                },
                new ComfyNode
                {
                    Id = "2", Name = "CheckpointLoader", ImageRef = img1,
                    Inputs = [new ComfyInput("ckpt_name", "comfy_model.safetensors")]
                }
            ], CancellationToken.None);
        }

        var album = tds.Store.CreateAlbum(new Album { Name = "Pets" });
        tds.Store.AddImagesToAlbum(album.Id, [img1.Id]);
        var tagA = tds.Store.CreateTag("animal");
        var tagB = tds.Store.CreateTag("outdoor");
        tds.Store.AddImageTag(img1.Id, tagA);
        tds.Store.AddImageTag(img1.Id, tagB);
        tds.Store.AddImageTag(img2.Id, tagA);

        Assert.Equal(3, tds.Store.GetTotal());

        var cs = tds.Store.CountAndFileSizeEx(new QueryOptions { HideNSFW = true, HideDeleted = true });
        Assert.Equal(1, cs.Total);
        Assert.Equal(1000, cs.Size);

        // SearchEx with paging & sorting
        var allSorted = tds.Store.SearchEx(new QueryOptions(), new Sorting("File Size", "Z-A"), new Paging { PageSize = 2, Offset = 0 }).ToList();
        Assert.Equal(2, allSorted.Count);
        Assert.Equal(img3.Id, allSorted[0].Id);
        Assert.Equal(img2.Id, allSorted[1].Id);

        // SearchEx with Tags AND vs OR
        var andResults = tds.Store.SearchEx(new QueryOptions { TagIds = [tagA, tagB], TagsMode = TagsMode.AND }, new Sorting("Name", "A-Z")).ToList();
        Assert.Single(andResults);
        Assert.Equal(img1.Id, andResults[0].Id);

        var orResults = tds.Store.SearchEx(new QueryOptions { TagIds = [tagA, tagB], TagsMode = TagsMode.OR }, new Sorting("Name", "A-Z")).ToList();
        Assert.Equal(2, orResults.Count);

        // SearchEx with AlbumIds + Favorites + Filter + ComfyUI NodeFilter
        var nodeFiltered = tds.Store.Search(
            new Filter { NodeFilters = [new NodeFilter { IsActive = true, Node = "CLIPTextEncode", Property = "text", Value = "sunset", Comparison = NodeComparison.Contains }] },
            new QueryOptions { AlbumIds = [album.Id], SearchView = SearchView.Favorites },
            new Sorting("Name", "A-Z")).ToList();
        Assert.Single(nodeFiltered);
        Assert.Equal(img1.Id, nodeFiltered[0].Id);

        // Library models include both Metadata and ComfyUI sources
        var models = tds.Store.GetLibraryModels(hideNsfw: true, hideDeleted: true, hideUnavailable: true);
        Assert.Contains(models, m => m.Source == "Metadata" && m.Name == "dreamshaper");
        Assert.Contains(models, m => m.Source == "ComfyUI" && m.Name == "comfy_model.safetensors");
        Assert.DoesNotContain(models, m => m.Name == "animagine");

        // Prompt stats across all 3 sources
        var posStats = tds.Store.GetPromptStats("cute", DataStore.PromptSourceKind.Prompt, fullText: false, distance: 0, false, false, false);
        Assert.Equal(2, posStats.Count);

        var fuzzyStats = tds.Store.GetPromptStats("cute cat sittin!", DataStore.PromptSourceKind.Prompt, fullText: true, distance: 2, false, false, false);
        Assert.Single(fuzzyStats);
        Assert.Equal("cute cat sitting", fuzzyStats[0].Prompt);

        var negStats = tds.Store.GetPromptStats("blurry", DataStore.PromptSourceKind.NegativePrompt, fullText: false, distance: 0, false, false, false);
        Assert.Single(negStats);
        Assert.Equal(2, negStats[0].Usage);

        var comfyStats = tds.Store.GetPromptStats("golden sunset", DataStore.PromptSourceKind.ComfyNode, fullText: true, distance: 0, true, true, true);
        Assert.Single(comfyStats);
        Assert.Equal(1, comfyStats[0].Usage);

        // Exact prompt count & paged list
        Assert.Equal(2, tds.Store.CountImagesByExactPrompt("blurry lowres", DataStore.PromptSourceKind.NegativePrompt, false, false, false));
        Assert.Equal(1, tds.Store.CountImagesByExactPrompt("golden sunset", DataStore.PromptSourceKind.ComfyNode, true, true, true));
        Assert.Single(tds.Store.GetImagesByExactPrompt("blurry lowres", DataStore.PromptSourceKind.NegativePrompt, false, false, false, pageSize: 1, offset: 0));
        Assert.Single(tds.Store.GetImagesByExactPrompt("golden sunset", DataStore.PromptSourceKind.ComfyNode, true, true, true, pageSize: 10, offset: 0));
    }

    [Fact]
    public async Task ThumbnailInfo_FolderPath_DirectQueryPlans_AndPoolClose()
    {
        using var tds = await TempDataStore.CreateAsync();
        var root = tds.CreateSubDir("root");
        var sub = tds.CreateSubDir("root/sub");
        var rootId = tds.Store.AddRootFolder(root, true, true);

        var modDate = new DateTime(2026, 2, 1, 12, 34, 56, DateTimeKind.Utc);
        var img1 = tds.MakeImage(rootId, root, "a.png", fileSize: 1234, favorite: true, createdDate: new DateTime(2026, 1, 1));
        img1.ModifiedDate = modDate;
        img1.Type = ImageType.Image;

        var vid = tds.MakeImage(rootId, sub, "b.mp4", fileSize: 5678, createdDate: new DateTime(2026, 1, 2));
        vid.Type = ImageType.Video;

        var deleted = tds.MakeImage(rootId, root, "c.png", fileSize: 999, forDeletion: true, createdDate: new DateTime(2026, 1, 3));
        var unavail = tds.MakeImage(rootId, root, "d.png", fileSize: 111, createdDate: new DateTime(2026, 1, 4));

        tds.SeedImage(img1);
        tds.SeedImage(vid);
        tds.SeedImage(deleted);
        tds.SeedImage(unavail);
        tds.Store.SetUnavailable([unavail.Id], true);

        // Lightweight thumbnail info & folder path
        var thumbInfo = tds.Store.GetImageThumbnailInfo(img1.Id);
        Assert.NotNull(thumbInfo);
        Assert.Equal(img1.Id, thumbInfo.Id);
        Assert.Equal(rootId, thumbInfo.RootFolderId);
        Assert.Equal(img1.Path, thumbInfo.Path);
        Assert.Equal(ImageType.Image, thumbInfo.Type);
        Assert.Equal(modDate, thumbInfo.ModifiedDate);
        Assert.Equal(1234, thumbInfo.FileSize);
        Assert.False(thumbInfo.Unavailable);
        Assert.Null(tds.Store.GetImageThumbnailInfo(999999));

        Assert.Equal(root, tds.Store.GetFolderPath(rootId));
        Assert.Null(tds.Store.GetFolderPath(0));
        Assert.Null(tds.Store.GetFolderPath(999999));

        // Direct query fast path across views
        var defaultOpts = new QueryOptions { HideNSFW = true, HideDeleted = true, HideUnavailable = true };
        Assert.Equal(2, tds.Store.CountAndFileSizeEx(defaultOpts).Total);
        Assert.Equal(1234 + 5678, tds.Store.CountAndFileSizeEx(defaultOpts).Size);
        Assert.Equal(2, tds.Store.SearchEx(defaultOpts, new Sorting("Date Created", "Z-A"), new Paging { PageSize = 10, Offset = 0 }).Count());

        var favOpts = new QueryOptions { SearchView = SearchView.Favorites, HideDeleted = true, HideUnavailable = true };
        Assert.Single(tds.Store.SearchEx(favOpts, new Sorting("Date Created", "Z-A")));

        var delOpts = new QueryOptions { SearchView = SearchView.Deleted };
        Assert.Single(tds.Store.SearchEx(delOpts, new Sorting("Date Created", "Z-A")));

        var unavailOpts = new QueryOptions { SearchView = SearchView.Unavailable };
        Assert.Single(tds.Store.SearchEx(unavailOpts, new Sorting("Date Created", "Z-A")));

        var videoOpts = new QueryOptions { Query = "type:video", HideDeleted = true, HideUnavailable = true };
        Assert.Single(tds.Store.SearchEx(videoOpts, new Sorting("Date Created", "Z-A")));

        var folderOpts = new QueryOptions { SearchView = SearchView.Folder, Folder = sub, HideDeleted = true, HideUnavailable = true };
        var folderItems = tds.Store.SearchEx(folderOpts, new Sorting("Date Created", "Z-A")).ToList();
        Assert.Single(folderItems);
        Assert.Equal(vid.Id, folderItems[0].Id);
        Assert.Equal(5678, tds.Store.CountAndFileSizeEx(folderOpts).Size);

        // SearchThumbnailInfosEx matches SearchEx ordering and metadata on both direct & fallback paths
        var directThumbInfos = tds.Store.SearchThumbnailInfosEx(defaultOpts, new Sorting("Date Created", "Z-A"), new Paging { PageSize = 10, Offset = 0 });
        var directIds = tds.Store.SearchEx(defaultOpts, new Sorting("Date Created", "Z-A"), new Paging { PageSize = 10, Offset = 0 }).Select(i => i.Id).ToList();
        Assert.Equal(directIds, directThumbInfos.Select(i => i.Id).ToList());
        var fetchedImg1 = directThumbInfos.Single(i => i.Id == img1.Id);
        Assert.Equal(modDate, fetchedImg1.ModifiedDate);
        Assert.Equal(1234, fetchedImg1.FileSize);
        Assert.Equal(ImageType.Image, fetchedImg1.Type);
        Assert.Equal(rootId, fetchedImg1.RootFolderId);
        Assert.False(fetchedImg1.Unavailable);

        var fallbackOpts = new QueryOptions { Query = "a.png", HideDeleted = true, HideUnavailable = true };
        Assert.False(QueryCombiner.TryBuildDirectQuery(fallbackOpts, "main", out _, out _, out _));
        var fallbackThumbInfos = tds.Store.SearchThumbnailInfosEx(fallbackOpts, new Sorting("Date Created", "Z-A"), new Paging { PageSize = 10, Offset = 0 });
        var fallbackIds = tds.Store.SearchEx(fallbackOpts, new Sorting("Date Created", "Z-A"), new Paging { PageSize = 10, Offset = 0 }).Select(i => i.Id).ToList();
        Assert.Equal(fallbackIds, fallbackThumbInfos.Select(i => i.Id).ToList());

        // Verify EXPLAIN QUERY PLAN for default listing has no INTERSECT / COMPOUND SUBQUERIES or TEMP B-TREE FOR ORDER BY
        Assert.True(QueryCombiner.TryBuildDirectQuery(defaultOpts, "main", out var dJoin, out var dWhere, out var dBind));
        using (var db = tds.Store.OpenConnection())
        {
            var plan = db.Query<QueryPlanRow>(
                $"EXPLAIN QUERY PLAN SELECT main.Id FROM Image main {dJoin} WHERE {dWhere} ORDER BY main.CreatedDate DESC LIMIT 10",
                [.. dBind]);
            var details = string.Join(" | ", plan.Select(p => p.detail));
            Assert.DoesNotContain("COMPOUND", details, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("TEMP B-TREE FOR ORDER BY", details, StringComparison.OrdinalIgnoreCase);
        }

        // Pool Close() drains connections cleanly and allows subsequent reads
        tds.Store.Close();
        Assert.NotNull(tds.Store.GetImageThumbnailInfo(img1.Id));
        Assert.Equal(root, tds.Store.GetFolderPath(rootId));
    }

    private sealed class QueryPlanRow
    {
        public int id { get; set; }
        public int parent { get; set; }
        public int notused { get; set; }
        public string detail { get; set; } = string.Empty;
    }
}
