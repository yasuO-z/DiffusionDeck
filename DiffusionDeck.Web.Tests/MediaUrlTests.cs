using DiffusionDeck.Web.Services;

namespace DiffusionDeck.Web.Tests;

public class MediaUrlTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void PathToken_NullOrEmpty_ReturnsZero(string? path)
    {
        Assert.Equal("0", MediaUrl.PathToken(path));
    }

    [Fact]
    public void PathToken_IsDeterministic16HexAndDistinctPerPath()
    {
        var pathA = $"/images/{Guid.NewGuid():N}/a.png";
        var pathB = $"/images/{Guid.NewGuid():N}/b.png";

        var tokenA1 = MediaUrl.PathToken(pathA);
        var tokenA2 = MediaUrl.PathToken(pathA);
        var tokenB = MediaUrl.PathToken(pathB);

        Assert.Equal(16, tokenA1.Length);
        Assert.Equal(tokenA1, tokenA2);
        Assert.NotEqual(tokenA1, tokenB);
        Assert.All(tokenA1, c => Assert.True(Uri.IsHexDigit(c) && !char.IsUpper(c)));
    }

    [Fact]
    public void Touch_IncrementsRevision_AndIgnoresNullOrEmpty()
    {
        MediaUrl.Touch(null);
        MediaUrl.Touch(string.Empty);
        Assert.Equal("0", MediaUrl.PathToken(null));

        var path = $"/images/{Guid.NewGuid():N}/touched.png";
        var baseToken = MediaUrl.PathToken(path);

        MediaUrl.Touch(path);
        Assert.Equal($"{baseToken}_1", MediaUrl.PathToken(path));

        MediaUrl.Touch(path);
        Assert.Equal($"{baseToken}_2", MediaUrl.PathToken(path));
    }

    [Fact]
    public void ThumbAndFull_FormatExpectedApiUrls()
    {
        var path = $"/images/{Guid.NewGuid():N}/pic.png";
        var token = MediaUrl.PathToken(path);

        Assert.Equal($"/api/images/42/thumb?size=224&v={token}", MediaUrl.Thumb(42, path, 224));
        Assert.Equal($"/api/images/42/full?v={token}", MediaUrl.Full(42, path));
    }
}
