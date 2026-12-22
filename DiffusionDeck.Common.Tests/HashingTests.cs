using System.IO.Hashing;
using System.Security.Cryptography;
using System.Text;
using DiffusionDeck.Common;

namespace DiffusionDeck.Common.Tests;

public class HashingTests : IDisposable
{
    private readonly string _tempDir;

    public HashingTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"DiffusionDeckCommonTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void ByteExtensions_ToHexString_ValidBytes_ReturnsLowercaseHex()
    {
        byte[] bytes = [0x00, 0x0a, 0xff, 0x10];

        Assert.Equal("000aff10", bytes.ToHexString());
    }

    [Fact]
    public void ByteExtensions_ToHexString_Empty_ReturnsEmptyString()
    {
        Assert.Equal(string.Empty, Array.Empty<byte>().ToHexString());
    }

    [Fact]
    public void ByteExtensions_ToHexString_Null_ThrowsNullReferenceException()
    {
        byte[]? input = null;

        Assert.Throws<NullReferenceException>(() => input!.ToHexString());
    }

    [Fact]
    public void CopyAndHash_EmptyStream_CopiesZeroBytesAndReturnsEmptySha256()
    {
        using var input = new MemoryStream([]);
        using var output = new MemoryStream();

        var hash = input.CopyAndHash(output);

        Assert.Empty(output.ToArray());
        Assert.Equal(SHA256.HashData([]), hash);
    }

    [Fact]
    public void CopyAndHash_SmallAndMultiChunkPayloads_CopyIdenticallyAndMatchSha256()
    {
        byte[] small = Encoding.UTF8.GetBytes("hello world");
        AssertCopyAndHash(small);

        byte[] large = new byte[25_000];
        new Random(42).NextBytes(large);
        AssertCopyAndHash(large);
    }

    private static void AssertCopyAndHash(byte[] data)
    {
        using var input = new MemoryStream(data);
        using var output = new MemoryStream();

        var hash = input.CopyAndHash(output);

        Assert.Equal(data, output.ToArray());
        Assert.Equal(SHA256.HashData(data), hash);
    }

    [Fact]
    public void CopyAndHash_DisposedInputStream_ThrowsObjectDisposedException()
    {
        var input = new MemoryStream([1, 2, 3]);
        input.Dispose();
        using var output = new MemoryStream();

        Assert.Throws<ObjectDisposedException>(() => input.CopyAndHash(output));
    }

    [Fact]
    public void CopyAndHash_NonWritableOutputStream_ThrowsNotSupportedException()
    {
        using var input = new MemoryStream([1, 2, 3]);
        using var output = new MemoryStream([0, 0, 0], writable: false);

        Assert.Throws<NotSupportedException>(() => input.CopyAndHash(output));
    }

    [Fact]
    public void CopyAndHash_NullInputStream_ThrowsNullReferenceException()
    {
        Stream? input = null;
        using var output = new MemoryStream();

        Assert.Throws<NullReferenceException>(() => input!.CopyAndHash(output));
    }

    [Theory]
    [InlineData("", "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855")]
    [InlineData("abc", "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad")]
    public void CalculateHash_KnownVectors_StreamAndFileMatch(string content, string expectedHex)
    {
        var bytes = Encoding.UTF8.GetBytes(content);
        using var stream = new MemoryStream(bytes);
        var streamHash = Hashing.CalculateHash(stream);

        var filePath = Path.Combine(_tempDir, $"sha256_{Guid.NewGuid():N}.bin");
        File.WriteAllBytes(filePath, bytes);
        var fileHash = Hashing.CalculateHash(filePath);

        Assert.Equal(expectedHex, streamHash);
        Assert.Equal(expectedHex, fileHash);
    }

    [Fact]
    public void CalculateHash_NonExistentFile_ThrowsFileNotFoundException()
    {
        var missing = Path.Combine(_tempDir, "missing.bin");

        Assert.Throws<FileNotFoundException>(() => Hashing.CalculateHash(missing));
    }

    [Fact]
    public void CalculateHash_NullStream_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => Hashing.CalculateHash((Stream)null!));
    }

    [Fact]
    public void CalculateXxHash64_EmptyShortLongAndUtf8_MatchExpected()
    {
        string[] samples =
        [
            "",
            "hello world",
            new string('a', 1000),
            "こんにちは🎨"
        ];

        foreach (var text in samples)
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            var expected = Convert.ToHexStringLower(XxHash64.Hash(bytes));

            var spanHash = Hashing.CalculateXxHash64(bytes);
            var textHash = Hashing.CalculateXxHash64(text);

            Assert.Equal(16, spanHash.Length);
            Assert.Equal(expected, spanHash);
            Assert.Equal(expected, textHash);
        }
    }

    [Fact]
    public void CalculateXxHash64_NullString_ThrowsNullReferenceException()
    {
        Assert.Throws<NullReferenceException>(() => Hashing.CalculateXxHash64((string)null!));
    }

    [Fact]
    public void CalculateXxHash128_EmptySmallAndLarge_AllOverloadsMatch()
    {
        byte[] empty = [];
        byte[] small = Encoding.UTF8.GetBytes("diffusion deck");
        byte[] large = new byte[100_000];
        new Random(123).NextBytes(large);

        foreach (var data in new[] { empty, small, large })
        {
            var expected = Convert.ToHexStringLower(XxHash128.Hash(data));

            var spanHash = Hashing.CalculateXxHash128(data);

            using var stream = new MemoryStream(data);
            var streamHash = Hashing.CalculateXxHash128(stream);

            var filePath = Path.Combine(_tempDir, $"xxh128_{Guid.NewGuid():N}.bin");
            File.WriteAllBytes(filePath, data);
            var fileHash = Hashing.CalculateXxHash128(filePath);

            Assert.Equal(32, spanHash.Length);
            Assert.Equal(expected, spanHash);
            Assert.Equal(expected, streamHash);
            Assert.Equal(expected, fileHash);
        }
    }

    [Fact]
    public void CalculateXxHash128_NonExistentFile_ThrowsFileNotFoundException()
    {
        var missing = Path.Combine(_tempDir, "missing128.bin");

        Assert.Throws<FileNotFoundException>(() => Hashing.CalculateXxHash128(missing));
    }

    [Fact]
    public void CalculateXxHash128_NullStream_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => Hashing.CalculateXxHash128((Stream)null!));
    }
}
