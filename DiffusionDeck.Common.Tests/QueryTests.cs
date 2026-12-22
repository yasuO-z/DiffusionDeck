using System.Text.Json;
using DiffusionDeck.Common;
using DiffusionDeck.Common.Query;

namespace DiffusionDeck.Common.Tests;

public class QueryTests
{
    [Fact]
    public void Filter_Default_IsEmptyAndUseFlagsAreFalse()
    {
        var filter = new Filter();

        Assert.True(filter.IsEmpty);
        Assert.False(filter.UseFolder);
        Assert.False(filter.UseAlbum);
    }

    [Theory]
    [InlineData(nameof(Filter.UsePrompt))]
    [InlineData(nameof(Filter.UsePromptEx))]
    [InlineData(nameof(Filter.UseNegativePrompt))]
    [InlineData(nameof(Filter.UseNegativePromptEx))]
    [InlineData(nameof(Filter.UseSteps))]
    [InlineData(nameof(Filter.UseSampler))]
    [InlineData(nameof(Filter.UseSeed))]
    [InlineData(nameof(Filter.UseCFGScale))]
    [InlineData(nameof(Filter.UseSize))]
    [InlineData(nameof(Filter.UseModelHash))]
    [InlineData(nameof(Filter.UseModelName))]
    [InlineData(nameof(Filter.UseFavorite))]
    [InlineData(nameof(Filter.UseRating))]
    [InlineData(nameof(Filter.Unrated))]
    [InlineData(nameof(Filter.UseTypes))]
    [InlineData(nameof(Filter.UseNSFW))]
    [InlineData(nameof(Filter.UseForDeletion))]
    [InlineData(nameof(Filter.UseBatchSize))]
    [InlineData(nameof(Filter.UseBatchPos))]
    [InlineData(nameof(Filter.NoAestheticScore))]
    [InlineData(nameof(Filter.UseAestheticScore))]
    [InlineData(nameof(Filter.UsePath))]
    [InlineData(nameof(Filter.UseCreationDate))]
    [InlineData(nameof(Filter.UseHyperNet))]
    [InlineData(nameof(Filter.UseHyperNetStr))]
    [InlineData(nameof(Filter.UseNoMetadata))]
    [InlineData(nameof(Filter.UseInAlbum))]
    [InlineData(nameof(Filter.UseUnavailable))]
    public void Filter_SingleBooleanFlagEnabled_IsNotEmpty(string propertyName)
    {
        var filter = new Filter();
        var prop = typeof(Filter).GetProperty(propertyName);
        Assert.NotNull(prop);

        prop.SetValue(filter, true);

        Assert.False(filter.IsEmpty);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("/images", true)]
    public void Filter_Folder_UpdatesUseFolderAndIsEmpty(string? folder, bool expectedActive)
    {
        var filter = new Filter { Folder = folder };

        Assert.Equal(expectedActive, filter.UseFolder);
        Assert.Equal(!expectedActive, filter.IsEmpty);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("Favorites", true)]
    public void Filter_Album_UpdatesUseAlbumAndIsEmpty(string? album, bool expectedActive)
    {
        var filter = new Filter { Album = album };

        Assert.Equal(expectedActive, filter.UseAlbum);
        Assert.Equal(!expectedActive, filter.IsEmpty);
    }

    [Fact]
    public void Filter_AlbumIds_NullOrEmptyIsEmpty_NonEmptyIsNotEmpty()
    {
        Assert.True(new Filter { AlbumIds = null }.IsEmpty);
        Assert.True(new Filter { AlbumIds = [] }.IsEmpty);
        Assert.False(new Filter { AlbumIds = [1] }.IsEmpty);
    }

    [Fact]
    public void Filter_NodeFilters_RespectsIsActiveAndNonWhitespaceFields()
    {
        Assert.True(new Filter { NodeFilters = null }.IsEmpty);
        Assert.True(new Filter { NodeFilters = [] }.IsEmpty);

        Assert.True(new Filter
        {
            NodeFilters =
            [
                new NodeFilter { IsActive = false, Node = "KSampler", Property = "steps", Value = "20" }
            ]
        }.IsEmpty);

        Assert.True(new Filter
        {
            NodeFilters =
            [
                new NodeFilter { IsActive = true, Node = "  ", Property = "", Value = "\t" }
            ]
        }.IsEmpty);

        Assert.False(new Filter
        {
            NodeFilters = [new NodeFilter { IsActive = true, Node = "KSampler" }]
        }.IsEmpty);

        Assert.False(new Filter
        {
            NodeFilters = [new NodeFilter { IsActive = true, Property = "steps" }]
        }.IsEmpty);

        Assert.False(new Filter
        {
            NodeFilters = [new NodeFilter { IsActive = true, Value = "20" }]
        }.IsEmpty);
    }

    [Fact]
    public void QueryOptions_Default_InitializesPropertiesAndIsEmpty()
    {
        var options = new QueryOptions();

        Assert.NotNull(options.Filter);
        Assert.NotNull(options.ComfyQueryOptions);
        Assert.Equal(SearchView.Search, options.SearchView);
        Assert.True(options.IsEmpty);
        Assert.False(options.HasQuery);
        Assert.False(options.HasFilter);
    }

    [Fact]
    public void QueryOptions_QueryAndFilterCombinations_ReportExpectedFlags()
    {
        var queryOnly = new QueryOptions { Query = "cat" };
        Assert.True(queryOnly.HasQuery);
        Assert.False(queryOnly.HasFilter);
        Assert.False(queryOnly.IsEmpty);

        var whitespaceQuery = new QueryOptions { Query = "   " };
        Assert.True(whitespaceQuery.HasQuery);
        Assert.False(whitespaceQuery.IsEmpty);

        var filterOnly = new QueryOptions { Filter = new Filter { UseFavorite = true } };
        Assert.False(filterOnly.HasQuery);
        Assert.True(filterOnly.HasFilter);
        Assert.False(filterOnly.IsEmpty);

        var both = new QueryOptions
        {
            Query = "cat",
            Filter = new Filter { UseFavorite = true }
        };
        Assert.False(both.HasQuery);
        Assert.True(both.HasFilter);
        Assert.False(both.IsEmpty);
    }

    [Fact]
    public void QueryOptions_JsonSerialization_OmitsIgnoredPropertiesAndRoundTrips()
    {
        var options = new QueryOptions
        {
            Query = "landscape",
            HideDeleted = true,
            HideNSFW = true,
            SearchView = SearchView.Favorites,
            TagsMode = TagsMode.OR,
            AlbumIds = [1, 2]
        };

        var json = JsonSerializer.Serialize(options);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        Assert.False(root.TryGetProperty(nameof(QueryOptions.HasQuery), out _));
        Assert.False(root.TryGetProperty(nameof(QueryOptions.HasFilter), out _));
        Assert.False(root.TryGetProperty(nameof(QueryOptions.IsEmpty), out _));
        Assert.False(root.GetProperty(nameof(QueryOptions.Filter)).TryGetProperty(nameof(Filter.IsEmpty), out _));

        var restored = JsonSerializer.Deserialize<QueryOptions>(json);
        Assert.NotNull(restored);
        Assert.Equal("landscape", restored.Query);
        Assert.True(restored.HideDeleted);
        Assert.True(restored.HideNSFW);
        Assert.Equal(SearchView.Favorites, restored.SearchView);
        Assert.Equal(TagsMode.OR, restored.TagsMode);
        Assert.Equal([1, 2], restored.AlbumIds);
    }
}
