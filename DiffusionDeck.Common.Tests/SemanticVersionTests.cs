using DiffusionDeck.Common;

namespace DiffusionDeck.Common.Tests;

public class SemanticVersionTests
{
    [Theory]
    [InlineData("1.2.3")]
    [InlineData("v1.2.3")]
    [InlineData("0.0.0")]
    [InlineData("1.2")]
    [InlineData("v10.20.30")]
    [InlineData("release v1.2.3-rc1")]
    public void IsSemanticVersion_ValidInputs_ReturnsTrue(string input)
    {
        Assert.True(SemanticVersion.IsSemanticVersion(input));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("1")]
    [InlineData("abc")]
    [InlineData("v1")]
    public void IsSemanticVersion_InvalidInputs_ReturnsFalse(string input)
    {
        Assert.False(SemanticVersion.IsSemanticVersion(input));
    }

    [Fact]
    public void IsSemanticVersion_LeadingDotWithTwoDigits_MatchesInnerVersion()
    {
        // Note: VersionRegex is unanchored, so ".1.2" matches "1.2".
        // Verify current behavior matches TryParse contract.
        var matched = SemanticVersion.IsSemanticVersion(".1.2");
        Assert.True(matched);
    }

    [Fact]
    public void IsSemanticVersion_Null_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => SemanticVersion.IsSemanticVersion(null!));
    }

    [Theory]
    [InlineData("1.2.3", 1, 2, 3)]
    [InlineData("v2.5", 2, 5, 0)]
    [InlineData("v0.3.6", 0, 3, 6)]
    public void Parse_ValidInputs_ReturnsExpectedComponents(string input, int major, int minor, int build)
    {
        var version = SemanticVersion.Parse(input);

        Assert.Equal(major, version.Major);
        Assert.Equal(minor, version.Minor);
        Assert.Equal(build, version.Build);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("1")]
    public void Parse_InvalidFormat_ThrowsFormatException(string input)
    {
        Assert.Throws<FormatException>(() => SemanticVersion.Parse(input));
    }

    [Fact]
    public void Parse_Overflow_ThrowsOverflowException()
    {
        Assert.Throws<OverflowException>(() => SemanticVersion.Parse("99999999999999999999.1.0"));
    }

    [Fact]
    public void Parse_Null_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => SemanticVersion.Parse(null!));
    }

    [Theory]
    [InlineData("1.2.3", 1, 2, 3)]
    [InlineData("v1.2", 1, 2, 0)]
    [InlineData("0.3.6-alpha+meta", 0, 3, 6)]
    public void TryParse_ValidInputs_ReturnsTrueAndParsedVersion(string input, int major, int minor, int build)
    {
        var result = SemanticVersion.TryParse(input, out var version);

        Assert.True(result);
        Assert.Equal(major, version.Major);
        Assert.Equal(minor, version.Minor);
        Assert.Equal(build, version.Build);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("invalid")]
    [InlineData("1")]
    public void TryParse_InvalidOrNullInputs_ReturnsFalseAndDefaultVersion(string? input)
    {
        var result = SemanticVersion.TryParse(input, out var version);

        Assert.False(result);
        Assert.Equal(0, version.Major);
        Assert.Equal(0, version.Minor);
        Assert.Equal(0, version.Build);
    }

    [Fact]
    public void TryParse_Overflow_ReturnsFalseAndDefaultVersion()
    {
        var result = SemanticVersion.TryParse("99999999999999999999.1.0", out var version);

        Assert.False(result);
        Assert.Equal(0, version.Major);
        Assert.Equal(0, version.Minor);
        Assert.Equal(0, version.Build);
    }

    [Theory]
    [InlineData(1, 2, 3, "v1.2.3")]
    [InlineData(1, 2, 0, "v1.2")]
    [InlineData(1, 2, -1, "v1.2")]
    [InlineData(0, 0, 0, "v0.0")]
    public void ToString_ReturnsExpectedFormat(int major, int minor, int build, string expected)
    {
        var version = new SemanticVersion { Major = major, Minor = minor, Build = build };

        Assert.Equal(expected, version.ToString());
    }

    [Fact]
    public void CompareTo_SameReference_ReturnsZero()
    {
        var v = new SemanticVersion { Major = 1, Minor = 2, Build = 3 };

        Assert.Equal(0, v.CompareTo(v));
    }

    [Fact]
    public void CompareTo_Null_ReturnsPositive()
    {
        var v = new SemanticVersion { Major = 1, Minor = 0, Build = 0 };

        Assert.Equal(1, v.CompareTo(null));
        Assert.True(v > null!);
        Assert.False(v < null!);
    }

    [Fact]
    public void CompareTo_EqualValues_ReturnsZeroAndOperatorsFalse()
    {
        var a = new SemanticVersion { Major = 1, Minor = 2, Build = 3 };
        var b = new SemanticVersion { Major = 1, Minor = 2, Build = 3 };

        Assert.Equal(0, a.CompareTo(b));
        Assert.False(a > b);
        Assert.False(a < b);
    }

    [Theory]
    [InlineData(1, 0, 0, 2, 0, 0)]
    [InlineData(1, 1, 0, 1, 2, 0)]
    [InlineData(1, 2, 3, 1, 2, 4)]
    public void CompareTo_AndOperators_OrderByMajorMinorBuild(
        int aMajor, int aMinor, int aBuild,
        int bMajor, int bMinor, int bBuild)
    {
        var smaller = new SemanticVersion { Major = aMajor, Minor = aMinor, Build = aBuild };
        var larger = new SemanticVersion { Major = bMajor, Minor = bMinor, Build = bBuild };

        Assert.True(smaller.CompareTo(larger) < 0);
        Assert.True(larger.CompareTo(smaller) > 0);
        Assert.True(smaller < larger);
        Assert.False(smaller > larger);
        Assert.True(larger > smaller);
        Assert.False(larger < smaller);
    }
}
