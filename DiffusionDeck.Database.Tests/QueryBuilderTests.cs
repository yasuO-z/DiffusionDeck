using DiffusionDeck.Common;
using DiffusionDeck.Common.Query;

namespace DiffusionDeck.Database.Tests;

[Collection("Database")]
public class QueryBuilderTests : IDisposable
{
    public QueryBuilderTests()
    {
        TempDataStore.ResetQueryBuilderStatics();
    }

    public void Dispose()
    {
        TempDataStore.ResetQueryBuilderStatics();
    }

    [Fact]
    public void SetDatabaseSamplers_AndRegisterSamplers_TrimsDedupsAndOrdersByLength()
    {
        QueryBuilder.SetDatabaseSamplers(["  CustomSamplerLong ", "customsamplerlong", "", null, "ZZ"]);
        Assert.Contains("CustomSamplerLong", QueryBuilder.Samplers);
        Assert.Contains("ZZ", QueryBuilder.Samplers);

        // Verify descending length order
        for (int i = 1; i < QueryBuilder.Samplers.Count; i++)
        {
            Assert.True(QueryBuilder.Samplers[i - 1].Length >= QueryBuilder.Samplers[i].Length);
        }

        QueryBuilder.RegisterSamplers(null);
        QueryBuilder.RegisterSamplers(["AnotherCustomSampler", "  ", null]);
        Assert.Contains("AnotherCustomSampler", QueryBuilder.Samplers);
    }

    [Fact]
    public void QueryPrompt_RespectsHideFlags()
    {
        QueryBuilder.HideNSFW = true;
        QueryBuilder.HideDeleted = true;
        QueryBuilder.HideUnavailable = true;

        var (where, bindings, joins) = QueryBuilder.QueryPrompt("exact prompt");

        Assert.Contains("(Prompt = ?)", where);
        Assert.Contains("(NSFW = ? OR NSFW IS NULL)", where);
        Assert.Contains("(ForDeletion = ? OR ForDeletion IS NULL)", where);
        Assert.Contains("(Unavailable = ? OR Unavailable IS NULL)", where);
        Assert.Equal(["exact prompt", false, false, false], bindings);
        Assert.Empty(joins);
    }

    [Fact]
    public void ParseParameters_EmptyOrWhitespace_ReturnsEmpty()
    {
        var (where, bindings, joins, text) = QueryBuilder.ParseParameters("   ");
        Assert.Equal(string.Empty, where);
        Assert.Empty(bindings);
        Assert.Empty(joins);
        Assert.Equal(string.Empty, text);
    }

    [Fact]
    public void ParseParameters_AllSupportedTokens_GenerateExpectedClauses()
    {
        QueryBuilder.SetModels([
            new Model { Filename = "dreamshaper.safetensors", Hash = "aabbcc", SHA256 = "0123456789abcdef" }
        ]);

        var query =
            "album: \"My Album\" folder: \"/imgs\" path: starts with /sub " +
            "seed: 100-200 steps: 20|30 sampler: \"Euler a\" model_hash: deadbeef|cafebabe " +
            "model: dreamshaper cfg: 7|7.5 size: 512x768 aesthetic_score: >=6.5 rating: >=4 " +
            "hypernet: mynet hypernet strength: >0.5 favorite: true for deletion: false " +
            "type: video nsfw: false in_album: true nometa: false remaining text";

        var (where, bindings, joins, text) = QueryBuilder.ParseParameters(query);

        Assert.Contains("(Album.Name = ?)", where);
        Assert.Contains("(Folder.Path = ?)", where);
        Assert.Contains("(m1.Path LIKE ?)", where);
        Assert.Contains("(Seed BETWEEN ? AND ?)", where);
        Assert.Contains("(Steps = ?)", where);
        Assert.Contains("Sampler", where);
        Assert.Contains("ModelHash = ? COLLATE NOCASE", where);
        Assert.Contains("Model LIKE ?", where);
        Assert.Contains("(CFGScale = ?)", where);
        Assert.Contains("(Width = ?)", where);
        Assert.Contains("(Height = ?)", where);
        Assert.Contains("(AestheticScore >= ?)", where);
        Assert.Contains("(Rating >= ?)", where);
        Assert.Contains("(HyperNetwork = ?)", where);
        Assert.Contains("(HyperNetworkStrength > ?)", where);
        Assert.Contains("(Favorite = ?)", where);
        Assert.Contains("(ForDeletion = ?)", where);
        Assert.Contains("Type", where);
        Assert.Contains("(NSFW = ?)", where);
        Assert.Contains("(SELECT COUNT(1) FROM AlbumImage WHERE ImageId = m1.Id) > 0", where);
        Assert.Contains("(NoMetadata = ?)", where);
        Assert.Equal("remaining text", text);
        Assert.NotEmpty(joins);
        Assert.NotEmpty(bindings);
    }

    [Fact]
    public void ParseParameters_PathCriteriaWithWildcard_ThrowsException()
    {
        Assert.Throws<Exception>(() => QueryBuilder.ParseParameters("path: starts with /foo*"));
        Assert.Throws<Exception>(() => QueryBuilder.ParseParameters("path: contains /bar?"));
    }

    [Theory]
    [InlineData("size: 512x?", "(Width = ?)")]
    [InlineData("size: portrait", "(Width < Height)")]
    [InlineData("size: landscape", "(Width > Height)")]
    [InlineData("size: square", "(Width = Height)")]
    [InlineData("size: 16:9", "CAST(Width as REAL)")]
    [InlineData("rating: none", "(Rating IS NULL)")]
    [InlineData("in_album: false", "= 0")]
    public void ParseParameters_SpecialVariants_GenerateExpectedClause(string input, string expectedSnippet)
    {
        var (where, _, _, _) = QueryBuilder.ParseParameters(input);

        Assert.Contains(expectedSnippet, where);
    }

    [Fact]
    public void Parse_PositiveNegativeAndEmptyPrompt_GeneratesExpectedClauses()
    {
        var (emptyWhere, emptyBindings, _, _) = QueryBuilder.Parse("  ");
        Assert.Equal(string.Empty, emptyWhere);
        Assert.Empty(emptyBindings);

        var (where, bindings, _, text) = QueryBuilder.Parse("cat, dog negative: blurry, lowres");
        Assert.Contains("(NegativePrompt LIKE ?)", where);
        Assert.Contains("(Prompt LIKE ?)", where);
        Assert.Equal(["%blurry%", "%lowres%", "%cat%", "%dog%"], bindings);
        Assert.Equal("cat, dog", text);
    }

    [Fact]
    public void PreFilter_AndFilter_HandleAllFilterOptions()
    {
        var (emptyWhere, emptyBindings, emptyJoins) = QueryBuilder.PreFilter(new Filter());
        Assert.Equal(string.Empty, emptyWhere);
        Assert.Empty(emptyBindings);
        Assert.Empty(emptyJoins);

        QueryBuilder.SetModels([
            new Model { Filename = "modelX.ckpt", Hash = "112233", SHA256 = "abcdef0123456789" }
        ]);

        var full = new Filter
        {
            Folder = "/dir",
            Album = "Favs",
            UsePath = true,
            Path = "sub",
            UseForDeletion = true,
            ForDeletion = false,
            UseTypes = true,
            Types = [ImageType.Image, ImageType.Video],
            UseNSFW = true,
            NSFW = true,
            UseNoMetadata = true,
            NoMetadata = false,
            UseFavorite = true,
            Favorite = true,
            UseHyperNet = true,
            HyperNet = "hn1",
            UseHyperNetStr = true,
            HyperNetStrOp = ">=",
            HyperNetStr = 0.5,
            UseAestheticScore = true,
            AestheticScoreOp = ">",
            AestheticScore = 6.0,
            UseRating = true,
            RatingOp = "=",
            Rating = 5,
            UseSize = true,
            SizeOp = "pixels",
            Width = ">=512",
            Height = "512-1024",
            UseCFGScale = true,
            CFGScale = "8-5, <=4, !=3",
            UseSteps = true,
            Steps = "20-40",
            UseSeed = true,
            SeedStart = "100",
            SeedEnd = "200",
            UseModelHash = true,
            ModelHash = "abcd1234",
            UseModelName = true,
            ModelName = "modelX",
            UseSampler = true,
            Sampler = "Euler, dpm*",
            UseInAlbum = true,
            InAlbum = true,
            UseUnavailable = true,
            Unavailable = false,
            UseCreationDate = true,
            Start = new DateTime(2026, 2, 10),
            End = new DateTime(2026, 2, 1) // inverted to test swap
        };

        var (preWhere, preBindings, preJoins) = QueryBuilder.PreFilter(full);
        Assert.Contains("(Folder.Path = ?)", preWhere);
        Assert.Contains("(Album.Name = ?)", preWhere);
        Assert.Contains("(m1.Path LIKE ?)", preWhere);
        Assert.Contains("(CreatedDate BETWEEN ? AND ?)", preWhere);
        Assert.Contains("(CFGScale BETWEEN ? AND ?)", preWhere);
        Assert.Contains("(Steps BETWEEN ? AND ?)", preWhere);
        Assert.Contains("(LOWER(Sampler) = LOWER(?))", preWhere);
        Assert.Contains("(LOWER(Sampler) LIKE LOWER(?))", preWhere);
        Assert.Contains("(Unavailable = 0 OR Unavailable IS NULL)", preWhere);
        Assert.Equal(3, preJoins.Count());
        Assert.NotEmpty(preBindings);

        var promptFilter = new Filter
        {
            UsePrompt = true,
            Prompt = "cat, dog",
            UsePromptEx = true,
            PromptEx = "watermark",
            UseNegativePrompt = true,
            NegativePrompt = "ugly",
            UseNegativePromptEx = true,
            NegativePromptEx = "good"
        };
        var (fWhere, fBindings, _) = QueryBuilder.Filter(promptFilter);
        Assert.Contains("(Prompt LIKE ?)", fWhere);
        Assert.Contains("(Prompt IS NULL OR Prompt NOT LIKE ?)", fWhere);
        Assert.Contains("(NegativePrompt LIKE ?)", fWhere);
        Assert.Contains("(NegativePrompt IS NULL OR NegativePrompt NOT LIKE ?)", fWhere);
        Assert.Equal(["%ugly%", "%cat%", "%dog%", "%good%", "%watermark%"], fBindings);
    }

    [Fact]
    public void PreFilter_SizeRatioAndNullScoreAndUnratedAndSeedWildcardAndDateBounds()
    {
        var filter = new Filter
        {
            UseSize = true,
            SizeOp = "ratio",
            Width = "16",
            Height = "9",
            UseAestheticScore = true,
            NoAestheticScore = true,
            UseRating = true,
            Unrated = true,
            UseSeed = true,
            SeedStart = "123*",
            UseCreationDate = true,
            Start = new DateTime(2026, 1, 1)
        };
        var (where, _, _) = QueryBuilder.PreFilter(filter);
        Assert.Contains("ABS((CAST(Width AS REAL) / CAST(Height AS REAL)) - ?) < 0.015", where);
        Assert.Contains("(AestheticScore IS NULL)", where);
        Assert.Contains("(Rating IS NULL)", where);
        Assert.Contains("(Seed LIKE ?)", where);
        Assert.Contains("(CreatedDate >= ?)", where);

        var endOnly = QueryBuilder.PreFilter(new Filter
        {
            UseCreationDate = true,
            End = new DateTime(2026, 1, 31)
        });
        Assert.Contains("(CreatedDate <= ?)", endOnly.WhereClause);

        var emptySeed = QueryBuilder.PreFilter(new Filter { UseSeed = true, SeedStart = "" });
        Assert.Equal(string.Empty, emptySeed.WhereClause);
    }
}
