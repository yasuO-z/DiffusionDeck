using DiffusionDeck.Common.Query;

namespace DiffusionDeck.Database.Tests;

public class ComfyUIQueryBuilderTests
{
    [Fact]
    public void IsEffectiveNodeFilter_AndHasActiveNodeFilters_ValidateCorrectly()
    {
        Assert.False(ComfyUIQueryBuilder.IsEffectiveNodeFilter(null));
        Assert.False(ComfyUIQueryBuilder.IsEffectiveNodeFilter(new NodeFilter { IsActive = false, Node = "KSampler" }));
        Assert.False(ComfyUIQueryBuilder.IsEffectiveNodeFilter(new NodeFilter { IsActive = true, Node = "  ", Property = "", Value = "\t" }));

        Assert.True(ComfyUIQueryBuilder.IsEffectiveNodeFilter(new NodeFilter { IsActive = true, Node = "KSampler" }));
        Assert.True(ComfyUIQueryBuilder.IsEffectiveNodeFilter(new NodeFilter { IsActive = true, Property = "steps" }));
        Assert.True(ComfyUIQueryBuilder.IsEffectiveNodeFilter(new NodeFilter { IsActive = true, Value = "20" }));

        Assert.False(ComfyUIQueryBuilder.HasActiveNodeFilters(null));
        Assert.False(ComfyUIQueryBuilder.HasActiveNodeFilters(new Filter()));
        Assert.True(ComfyUIQueryBuilder.HasActiveNodeFilters(new Filter
        {
            NodeFilters = [new NodeFilter { IsActive = true, Node = "CLIP" }]
        }));
    }

    [Fact]
    public void Parse_EmptyAndTokensAndSearchProperties_BuildsExpectedQuery()
    {
        var opts = new QueryOptions { SearchNodes = true };

        var (emptySql, emptyBindings) = ComfyUIQueryBuilder.Parse("   ", opts);
        Assert.Contains("cmfyp.Value LIKE ? OR cmfyp.Value IS NULL", emptySql);
        Assert.Equal(["%%"], emptyBindings);

        opts.ComfyQueryOptions = new ComfyQueryOptions { SearchProperties = ["text", "prompt"] };
        var (propSql, propBindings) = ComfyUIQueryBuilder.Parse("cat, dog", opts);
        Assert.Contains("(cmfyp.Name = ?) OR (cmfyp.Name = ?)", propSql);
        Assert.Equal(["text", "prompt", "%cat%", "%dog%"], propBindings);
    }

    [Fact]
    public void Filter_NodeOnlyVsPropertyValue_EscapesLikeAndSupportsWildcards()
    {
        var nodeOnly = ComfyUIQueryBuilder.Filter(new Filter
        {
            NodeFilters = [new NodeFilter { IsActive = true, Node = "KSampler" }]
        });
        Assert.DoesNotContain("INNER JOIN NodeProperty", nodeOnly.Query);
        Assert.Contains("cmfyn.Name = ? COLLATE NOCASE", nodeOnly.Query);
        Assert.Equal(["KSampler"], nodeOnly.Bindings);

        var wildcard = ComfyUIQueryBuilder.Filter(new Filter
        {
            NodeFilters =
            [
                new NodeFilter
                {
                    IsActive = true,
                    Node = "CLIP_*%",
                    Property = "text_\\*",
                    Value = "100%_raw\\",
                    Comparison = NodeComparison.Contains
                }
            ]
        });
        Assert.Contains("INNER JOIN NodeProperty", wildcard.Query);
        Assert.Contains("ESCAPE '\\'", wildcard.Query);
        Assert.Equal([@"CLIP\_%\%", @"text\_\\%", @"%100\%\_raw\\%"], wildcard.Bindings);
    }

    [Theory]
    [InlineData(NodeComparison.Contains, "%abc%", "LIKE ?")]
    [InlineData(NodeComparison.StartsWith, "abc%", "LIKE ?")]
    [InlineData(NodeComparison.EndsWith, "%abc", "LIKE ?")]
    [InlineData(NodeComparison.Equals, "abc", "= ? COLLATE NOCASE")]
    public void Filter_AllComparisonModes_ProduceExpectedOperatorAndBinding(
        NodeComparison comparison, string expectedBinding, string expectedSnippet)
    {
        var (sql, bindings) = ComfyUIQueryBuilder.Filter(new Filter
        {
            NodeFilters = [new NodeFilter { IsActive = true, Value = "abc", Comparison = comparison }]
        });

        Assert.Contains(expectedSnippet, sql);
        Assert.Equal([expectedBinding], bindings);
    }

    [Fact]
    public void Filter_MultipleOperationsAndLeadingExcept_CombinesProperly()
    {
        var (sql, bindings) = ComfyUIQueryBuilder.Filter(new Filter
        {
            NodeFilters =
            [
                new NodeFilter { IsActive = true, Operation = NodeOperation.EXCEPT, Node = "A" },
                new NodeFilter { IsActive = true, Operation = NodeOperation.UNION, Node = "B" },
                new NodeFilter { IsActive = true, Operation = NodeOperation.INTERSECT, Node = "C" }
            ]
        });

        Assert.StartsWith("SELECT Id FROM Image EXCEPT ", sql);
        Assert.Contains(" UNION ", sql);
        Assert.Contains(" INTERSECT ", sql);
        Assert.Equal(["A", "B", "C"], bindings);
    }
}
