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
}
