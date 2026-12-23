using DiffusionDeck.Common;
using DiffusionDeck.Common.Query;

namespace DiffusionDeck.Database.Tests;

[Collection("Database")]
public class QueryCombinerTests : IDisposable
{
    public QueryCombinerTests() => TempDataStore.ResetQueryBuilderStatics();
    public void Dispose() => TempDataStore.ResetQueryBuilderStatics();

    [Fact]
    public void GetInitialWhereClause_RespectsFlagsAndOverrides()
    {
        var allOn = new QueryOptions { HideNSFW = true, HideDeleted = true, HideUnavailable = true };
        var clause = QueryCombiner.GetInitialWhereClause("main", allOn);
        Assert.Contains("(main.NSFW = 0 OR main.NSFW IS NULL)", clause);
        Assert.Contains("(main.ForDeletion = 0)", clause);
        Assert.Contains("(main.Unavailable = 0)", clause);

        var overridden = new QueryOptions
        {
            HideNSFW = true,
            HideDeleted = true,
            HideUnavailable = true,
            Filter = new Filter { UseNSFW = true, UseForDeletion = true, UseUnavailable = true }
        };
        Assert.Equal(string.Empty, QueryCombiner.GetInitialWhereClause("main", overridden));

        var deletedView = new QueryOptions { HideDeleted = true, SearchView = SearchView.Deleted };
        Assert.Equal(string.Empty, QueryCombiner.GetInitialWhereClause("main", deletedView));

        var unavailableView = new QueryOptions { HideUnavailable = true, SearchView = SearchView.Unavailable };
        Assert.Equal(string.Empty, QueryCombiner.GetInitialWhereClause("main", unavailableView));
    }

    [Fact]
    public void SearchRawData_DisabledVsEnabled_AppendsUnionClause()
    {
        var (disabledSql, disabledBindings) = QueryCombiner.SearchRawData("cat", "BASE", [1], new QueryOptions { SearchRawData = false });
        Assert.Equal("BASE", disabledSql);
        Assert.Equal([1], disabledBindings);

        var (enabledSql, enabledBindings) = QueryCombiner.SearchRawData("cat, dog", "BASE", [1], new QueryOptions { SearchRawData = true });
        Assert.Contains("UNION SELECT m1.Id FROM Image m1 WHERE (Workflow LIKE ?) AND (Workflow LIKE ?)", enabledSql);
        Assert.Equal([1, "%cat%", "%dog%"], enabledBindings);
    }

    [Fact]
    public void ParseEx_QueryOnlyFilterOnlyAndCombined()
    {
        var qOnly = QueryCombiner.ParseEx(new QueryOptions { Query = "sunset" });
        Assert.DoesNotContain("INTERSECT SELECT Id FROM", qOnly.Query);
        Assert.Contains("%sunset%", qOnly.Bindings);

        var fOnly = QueryCombiner.ParseEx(new QueryOptions { Filter = new Filter { UseFavorite = true, Favorite = true } });
        Assert.Contains("(Favorite = ?)", fOnly.Query);

        var both = QueryCombiner.ParseEx(new QueryOptions
        {
            Query = "sunset",
            Filter = new Filter { UseFavorite = true, Favorite = true }
        });
        Assert.StartsWith("SELECT Id FROM (", both.Query);
        Assert.Contains(") INTERSECT SELECT Id FROM (", both.Query);
    }

    [Fact]
    public void Parse_AppliesViewsAlbumsTagsAndModels()
    {
        var optsOr = new QueryOptions
        {
            Query = "cat",
            SearchView = SearchView.Favorites,
            AlbumIds = [1, 2],
            TagIds = [10, 20],
            TagsMode = TagsMode.OR,
            Models = [new ModelInfo { Name = "modelA", Hash = "h1" }]
        };
        var (sqlOr, bindOr) = QueryCombiner.Parse(optsOr);
        Assert.Contains("m1.Favorite = 1", sqlOr);
        Assert.Contains("a.Id IN (?,?)", sqlOr);
        Assert.Contains("t.Id IN (?,?)", sqlOr);
        Assert.Contains("m1.ModelHash IN (?)", sqlOr);
        Assert.Contains("m1.Model IN (?)", sqlOr);
        Assert.Contains("modelA", bindOr);
        Assert.Contains("h1", bindOr);

        var optsAnd = new QueryOptions
        {
            Query = "cat",
            SearchView = SearchView.Folder,
            Folder = "/my/folder",
            TagIds = [10, 20],
            TagsMode = TagsMode.AND
        };
        var (sqlAnd, bindAnd) = QueryCombiner.Parse(optsAnd);
        Assert.Contains("f.Path = ?", sqlAnd);
        Assert.Contains("it.TagId = ?", sqlAnd);
        Assert.Contains("/my/folder", bindAnd);
    }

    [Fact]
    public void Filter_InDeletedViewClearsUseForDeletion()
    {
        var filter = new Filter { UseForDeletion = true, ForDeletion = false };
        var opts = new QueryOptions { SearchView = SearchView.Deleted };

        var (sql, _) = QueryCombiner.Filter(filter, opts);

        Assert.False(filter.UseForDeletion);
        Assert.Contains("m1.ForDeletion = 1", sql);
    }

    [Fact]
    public void TryBuildDirectQuery_HandlesSupportedViewsAndRejectsComplexQueries()
    {
        // Empty options -> direct query
        Assert.True(QueryCombiner.TryBuildDirectQuery(
            new QueryOptions { HideNSFW = true, HideDeleted = true, HideUnavailable = true },
            "main", out var j1, out var w1, out var b1));
        Assert.Equal(string.Empty, j1);
        Assert.Contains("(main.NSFW = 0 OR main.NSFW IS NULL)", w1);
        Assert.Contains("(main.ForDeletion = 0)", w1);
        Assert.Contains("(main.Unavailable = 0)", w1);
        Assert.Empty(b1);

        // Favorites + type:video + Album + Tag AND
        Assert.True(QueryCombiner.TryBuildDirectQuery(
            new QueryOptions
            {
                Query = "type:video",
                SearchView = SearchView.Favorites,
                AlbumIds = [3, 4],
                TagIds = [10, 20],
                TagsMode = TagsMode.AND
            },
            "main", out var j2, out var w2, out var b2));
        Assert.Equal(string.Empty, j2);
        Assert.Contains("(main.Type = ?)", w2);
        Assert.Contains("(main.Favorite = 1)", w2);
        Assert.Contains("EXISTS (SELECT 1 FROM AlbumImage ai WHERE ai.ImageId = main.Id AND ai.AlbumId IN (?,?))", w2);
        Assert.Equal(2, w2.Split("EXISTS (SELECT 1 FROM ImageTag it WHERE it.ImageId = main.Id AND it.TagId = ?)").Length - 1);
        Assert.Equal([(int)ImageType.Video, 3, 4, 10, 20], b2.Select(x => (int)x));

        // Folder + type:image + Tag OR
        Assert.True(QueryCombiner.TryBuildDirectQuery(
            new QueryOptions
            {
                Query = "type: image",
                SearchView = SearchView.Folder,
                Folder = "/my/folder",
                TagIds = [7, 8],
                TagsMode = TagsMode.OR
            },
            "main", out var j3, out var w3, out var b3));
        Assert.Equal("INNER JOIN Folder f ON f.Id = main.FolderId", j3);
        Assert.Contains("(f.Path = ?)", w3);
        Assert.Contains("(main.Type = ?)", w3);
        Assert.Contains("EXISTS (SELECT 1 FROM ImageTag it WHERE it.ImageId = main.Id AND it.TagId IN (?,?))", w3);
        Assert.Contains("/my/folder", b3);
        Assert.Contains((int)ImageType.Image, b3);

        // Deleted & Unavailable views
        Assert.True(QueryCombiner.TryBuildDirectQuery(
            new QueryOptions { SearchView = SearchView.Deleted },
            "main", out _, out var wDel, out _));
        Assert.Contains("(main.ForDeletion = 1)", wDel);

        Assert.True(QueryCombiner.TryBuildDirectQuery(
            new QueryOptions { SearchView = SearchView.Unavailable },
            "main", out _, out var wUnavail, out _));
        Assert.Contains("(main.Unavailable = 1)", wUnavail);

        // Unsupported cases -> false
        Assert.False(QueryCombiner.TryBuildDirectQuery(
            new QueryOptions { Query = "sunset" }, "main", out _, out _, out _));
        Assert.False(QueryCombiner.TryBuildDirectQuery(
            new QueryOptions { Query = "type:video sunset" }, "main", out _, out _, out _));
        Assert.False(QueryCombiner.TryBuildDirectQuery(
            new QueryOptions { Filter = new Filter { UseFavorite = true, Favorite = true } }, "main", out _, out _, out _));
        Assert.False(QueryCombiner.TryBuildDirectQuery(
            new QueryOptions { Models = [new ModelInfo { Name = "m" }] }, "main", out _, out _, out _));
        Assert.False(QueryCombiner.TryBuildDirectQuery(
            new QueryOptions { SearchView = SearchView.Folder, Folder = null }, "main", out _, out _, out _));
    }
}
