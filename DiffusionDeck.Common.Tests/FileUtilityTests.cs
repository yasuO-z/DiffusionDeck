using DiffusionDeck.Common;

namespace DiffusionDeck.Common.Tests;

public class FileUtilityTests
{
    [Fact]
    public void ToIECPrefix_BoundaryAndNormalValues_ReturnsExpectedScaleAndFormatting()
    {
        AssertIEC(0, 0d, $"{0d:n} B");
        AssertIEC(1023, 1023d, $"{1023d:n} B");
        AssertIEC(1024, 1d, $"{1d:n2} KiB");

        var kibMax = 1048575d / 1024d;
        AssertIEC(1048575, kibMax, $"{kibMax:n2} KiB");
        AssertIEC(1048576, 1d, $"{1d:n2} MiB");

        var mibMax = 1073741823d / 1048576d;
        AssertIEC(1073741823, mibMax, $"{mibMax:n2} MiB");
        AssertIEC(1073741824, 1d, $"{1d:n2} GiB");

        // double preserves precision for 1073741825L (no float rounding back to 1073741824)
        var gibPlus1 = 1073741825d / 1073741824d;
        AssertIEC(1073741825, gibPlus1, $"{gibPlus1:n2} GiB");

        AssertIEC(2147483648, 2d, $"{2d:n2} GiB");
        AssertIEC(-100, -100d, $"{-100d:n} B");
    }

    private static void AssertIEC(long size, double expectedScaled, string expectedFormatted)
    {
        var (scaled, formatted) = FileUtility.ToIECPrefix(size);

        Assert.Equal(expectedScaled, scaled, precision: 9);
        Assert.Equal(expectedFormatted, formatted);
    }

    [Theory]
    [InlineData("test.png")]
    [InlineData("my_file-01.jpg")]
    [InlineData("日本語ファイル.png")]
    [InlineData("a")]
    [InlineData(".hidden")]
    [InlineData("file..name.txt")]
    public void IsValidFilename_ValidFilenames_ReturnsTrue(string filename)
    {
        Assert.True(FileUtility.IsValidFilename(filename));
    }

    [Theory]
    [InlineData("CON")]
    [InlineData("con")]
    [InlineData("Prn")]
    [InlineData("AUX")]
    [InlineData("NUL")]
    [InlineData("COM1")]
    [InlineData("COM9")]
    [InlineData("LPT1")]
    [InlineData("LPT9")]
    [InlineData(".")]
    [InlineData("..")]
    public void IsValidFilename_ReservedNames_ReturnsFalse(string filename)
    {
        Assert.False(FileUtility.IsValidFilename(filename));
    }

    [Fact]
    public void IsValidFilename_InvalidChars_ReturnsFalse()
    {
        foreach (var ch in Path.GetInvalidFileNameChars())
        {
            Assert.False(FileUtility.IsValidFilename($"file{ch}name.png"));
        }
    }

    [Theory]
    [InlineData(" test.png")]
    [InlineData("test.png ")]
    [InlineData("\ttest.png")]
    [InlineData("test.png\n")]
    public void IsValidFilename_LeadingOrTrailingWhitespace_ReturnsFalse(string filename)
    {
        Assert.False(FileUtility.IsValidFilename(filename));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t")]
    public void IsValidFilename_EmptyOrWhitespace_ReturnsFalse(string filename)
    {
        Assert.False(FileUtility.IsValidFilename(filename));
    }

    [Fact]
    public void IsValidFilename_Null_ThrowsNullReferenceException()
    {
        Assert.Throws<NullReferenceException>(() => FileUtility.IsValidFilename(null!));
    }
}
