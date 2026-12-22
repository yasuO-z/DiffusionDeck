using System.Text;
using SkiaSharp;

namespace DiffusionDeck.IO.Tests;

public class StealthPngTests
{
    [Theory]
    [InlineData(true, false, "masterpiece, 1girl\nNegative prompt: worst quality\nSteps: 20")]
    [InlineData(true, false, "日本語プロンプト 🎨\nSteps: 10")]
    [InlineData(true, true, "compressed alpha payload\nSteps: 25, Sampler: Euler a")]
    [InlineData(false, false, "rgb uncompressed payload\nSteps: 30")]
    [InlineData(false, true, "rgb gzip compressed payload\nSteps: 40")]
    public void Read_ValidStealthPngModes_ExtractsOriginalPayload(bool alphaMode, bool compress, string expected)
    {
        var pngBytes = ImageFactory.CreateStealthPng(expected, alphaMode, compress, width: 64, height: 64);
        using var ms = new MemoryStream(pngBytes);

        var actual = StealthPng.Read(ms);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Read_PlainPngWithoutSignature_ReturnsEmpty()
    {
        var pngBytes = ImageFactory.CreateImage(32, 32, SKEncodedImageFormat.Png);
        using var ms = new MemoryStream(pngBytes);

        Assert.Equal(string.Empty, StealthPng.Read(ms));
    }

    [Fact]
    public void Read_TinyPngTooSmallForSignature_ReturnsEmpty()
    {
        var pngBytes = ImageFactory.CreateImage(2, 2, SKEncodedImageFormat.Png);
        using var ms = new MemoryStream(pngBytes);

        Assert.Equal(string.Empty, StealthPng.Read(ms));
    }

    [Fact]
    public void Read_ValidSignatureWithZeroLength_ReturnsEmpty()
    {
        var pngBytes = ImageFactory.CreateStealthPngRaw("stealth_pnginfo", declaredBitLength: 0, [], alphaMode: true);
        using var ms = new MemoryStream(pngBytes);

        Assert.Equal(string.Empty, StealthPng.Read(ms));
    }

    [Fact]
    public void Read_ValidSignatureWithLengthExceedingCapacity_ReturnsEmpty()
    {
        var pngBytes = ImageFactory.CreateStealthPngRaw("stealth_pnginfo", declaredBitLength: 10_000_000, [1, 2, 3], alphaMode: true);
        using var ms = new MemoryStream(pngBytes);

        Assert.Equal(string.Empty, StealthPng.Read(ms));
    }

    [Fact]
    public void Read_CompressedSignatureWithInvalidGzip_ReturnsEmpty()
    {
        var pngBytes = ImageFactory.CreateStealthPngRaw(
            "stealth_pngcomp",
            declaredBitLength: 64,
            payloadBytes: [0xDE, 0xAD, 0xBE, 0xEF, 0x01, 0x02, 0x03, 0x04],
            alphaMode: true);
        using var ms = new MemoryStream(pngBytes);

        Assert.Equal(string.Empty, StealthPng.Read(ms));
    }

    [Fact]
    public void Read_EmptyOrInvalidStream_ReturnsEmpty()
    {
        using var empty = new MemoryStream([]);
        Assert.Equal(string.Empty, StealthPng.Read(empty));

        using var garbage = new MemoryStream(Encoding.UTF8.GetBytes("not an image"));
        Assert.Equal(string.Empty, StealthPng.Read(garbage));
    }
}
