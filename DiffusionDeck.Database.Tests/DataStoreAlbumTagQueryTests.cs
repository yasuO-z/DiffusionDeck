using DiffusionDeck.Common.Query;
using DiffusionDeck.Database.Models;

namespace DiffusionDeck.Database.Tests;

[Collection("Database")]
public class DataStoreAlbumTagQueryTests
{
    [Fact]
    public async Task AlbumCrud_AndImageMembership_AndCounts()
    {
        using var tds = await TempDataStore.CreateAsync();
        var root = tds.CreateSubDir("root");
        var rootId = tds.Store.AddRootFolder(root, true, true);
        var img1 = tds.SeedImage(tds.MakeImage(rootId, root, "1.png"));
        var img2 = tds.SeedImage(tds.MakeImage(rootId, root, "2.png"));

        Assert.Null(tds.Store.GetAlbum(999));
        Assert.False(tds.Store.AddImagesToAlbum(999, [img1]));

        var album = tds.Store.CreateAlbum(new Album { Name = "Summer" });
        Assert.True(album.Id > 0);
        Assert.Equal("Summer", tds.Store.GetAlbum(album.Id)?.Name);

        tds.Store.RenameAlbum(album.Id, "Vacation");
        Assert.Equal("Vacation", tds.Store.GetAlbum(album.Id)?.Name);

        // Add images twice to confirm duplicate protection
        Assert.True(tds.Store.AddImagesToAlbum(album.Id, [img1, img2]));
        Assert.True(tds.Store.AddImagesToAlbum(album.Id, [img1]));

        var view = tds.Store.GetAlbumsView().Single();
        Assert.Equal("Vacation", view.Name);
        Assert.Equal(2, view.ImageCount);

        Assert.Single(tds.Store.GetImageAlbums(img1));
        Assert.Single(tds.Store.GetImageAlbums([img1, img2]));

        Assert.Empty(tds.Store.GetAlbumCountsForImages([]));
        var counts = tds.Store.GetAlbumCountsForImages([img1, img2]);
        Assert.Equal(2, counts[album.Id]);

        Assert.Equal(1, tds.Store.RemoveImagesFromAlbum(album.Id, [img2]));
        Assert.Equal(1, tds.Store.GetAlbumsView().Single().ImageCount);

        tds.Store.RemoveAlbum(album.Id);
        Assert.Null(tds.Store.GetAlbum(album.Id));
        Assert.Empty(tds.Store.GetImageAlbums(img1));
    }

    [Fact]
    public async Task TagCrud_AndImageMembership_AndCounts()
    {
        using var tds = await TempDataStore.CreateAsync();
        var root = tds.CreateSubDir("root");
        var rootId = tds.Store.AddRootFolder(root, true, true);
        var img1 = tds.SeedImage(tds.MakeImage(rootId, root, "1.png"));
        var img2 = tds.SeedImage(tds.MakeImage(rootId, root, "2.png"));

        var tagId1 = tds.Store.CreateTag("Landscape");
        var tagIdDup = tds.Store.CreateTag("landscape"); // case-insensitive dedup
        Assert.Equal(tagId1, tagIdDup);

        tds.Store.UpdateTag(tagId1, "Nature");
        Assert.Equal("Nature", tds.Store.GetTags().Single().Name);

        tds.Store.AddImageTag(img1, tagId1);
        tds.Store.AddImageTag(img1, tagId1); // idempotent
        tds.Store.AddImagesTag([], tagId1);
        tds.Store.AddImagesTag([img1, img2], tagId1);

        Assert.Single(tds.Store.GetImageTags(img1));
        Assert.Equal(2, tds.Store.GetTagsWithCount().Single().Count);
        Assert.Empty(tds.Store.GetTagCountsForImages([]));
        Assert.Equal(2, tds.Store.GetTagCountsForImages([img1, img2])[tagId1]);

        tds.Store.RemoveImageTag(img1, tagId1);
        Assert.Empty(tds.Store.GetImageTags(img1));

        tds.Store.RemoveImagesTag([], tagId1);
        tds.Store.RemoveImagesTag([img2], tagId1);
        Assert.Equal(0, tds.Store.GetTagsWithCount().Single().Count);

        tds.Store.AddImageTag(img1, tagId1);
        tds.Store.RemoveTag(tagId1);
        Assert.Empty(tds.Store.GetTags());
        Assert.Empty(tds.Store.GetImageTags(img1));
    }

    [Fact]
    public async Task SavedQueryCrud_UpsertRenameRemove()
    {
        using var tds = await TempDataStore.CreateAsync();

        Assert.False(tds.Store.QueryExists("Favs"));
        Assert.Null(tds.Store.GetQuery(999));

        var opts1 = new QueryOptions { Query = "cat", HideNSFW = true };
        tds.Store.CreateOrUpdateQuery("Favs", opts1);
        Assert.True(tds.Store.QueryExists("Favs"));

        var items = tds.Store.GetQueries().ToList();
        Assert.Single(items);
        var loaded1 = tds.Store.GetQuery(items[0].Id);
        Assert.Equal("cat", loaded1?.Query);
        Assert.True(loaded1?.HideNSFW);

        // Upsert updates existing query
        var opts2 = new QueryOptions { Query = "dog", HideDeleted = true };
        tds.Store.CreateOrUpdateQuery("Favs", opts2);
        Assert.Single(tds.Store.GetQueries());
        var loaded2 = tds.Store.GetQuery(items[0].Id);
        Assert.Equal("dog", loaded2?.Query);
        Assert.True(loaded2?.HideDeleted);

        tds.Store.RenameQuery(items[0].Id, "Dogs");
        Assert.False(tds.Store.QueryExists("Favs"));
        Assert.True(tds.Store.QueryExists("Dogs"));

        tds.Store.RemoveQuery(items[0].Id);
        Assert.Empty(tds.Store.GetQueries());
    }
}
