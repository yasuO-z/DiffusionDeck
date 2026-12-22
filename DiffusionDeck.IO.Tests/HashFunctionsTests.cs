using System.Security.Cryptography;
using System.Text;

namespace DiffusionDeck.IO.Tests;

public class HashFunctionsTests : IDisposable
{
    private readonly string _tempDir = TestHelpers.CreateTempDir();

    public void Dispose() => TestHelpers.DeleteTempDir(_tempDir);

    private string WriteFile(string name, byte[] data)
    {
        var path = Path.Combine(_tempDir, name);
        File.WriteAllBytes(path, data);
        return path;
    }

    [Fact]
    public void CalculateHash_EmptyAndSmallFiles_HashesAllBytes()
    {
        var emptyPath = WriteFile("empty.bin", []);
        Assert.Equal(ShortSha256([]), HashFunctions.CalculateHash(emptyPath));

        var small = Encoding.UTF8.GetBytes("hello diffusion deck");
        var smallPath = WriteFile("small.bin", small);
        Assert.Equal(ShortSha256(small), HashFunctions.CalculateHash(smallPath));
    }

    [Fact]
    public void CalculateHash_FileBetween64KiBAnd1MiB_HashesFirst64KiBOnly()
    {
        var data = CreatePattern(0x100000); // exact 1 MiB boundary
        var path1 = WriteFile("exact_1mib_a.bin", data);
        var hash1 = HashFunctions.CalculateHash(path1);

        var expected = ShortSha256(data.AsSpan(0, 0x10000));
        Assert.Equal(expected, hash1);

        // Mutate bytes past 0x10000; hash should remain identical
        data[0x10000] ^= 0xFF;
        data[^1] ^= 0xAA;
        var path2 = WriteFile("exact_1mib_b.bin", data);
        Assert.Equal(hash1, HashFunctions.CalculateHash(path2));
    }

    [Fact]
    public void CalculateHash_FileLargerThan1MiB_SeeksTo1MiBAndHashesUpTo64KiB()
    {
        var fullData = CreatePattern(0x100000 + 0x10000 + 128);
        var path = WriteFile("large.bin", fullData);

        var expected = ShortSha256(fullData.AsSpan(0x100000, 0x10000));
        Assert.Equal(expected, HashFunctions.CalculateHash(path));
    }

    [Fact]
    public void CalculateHash_FileSlightlyLargerThan1MiB_HashesRemainingBytes()
    {
        var data = CreatePattern(0x100000 + 16);
        var path = WriteFile("slightly_over_1mib.bin", data);

        var expected = ShortSha256(data.AsSpan(0x100000, 16));
        Assert.Equal(expected, HashFunctions.CalculateHash(path));
    }

    [Fact]
    public void CalculateHash_MissingFile_ThrowsFileNotFoundException()
    {
        var missing = Path.Combine(_tempDir, "missing.bin");

        Assert.Throws<FileNotFoundException>(() => HashFunctions.CalculateHash(missing));
    }

    [Theory]
    [InlineData("", "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855")]
    [InlineData("abc", "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad")]
    public void CalculateSHA256_KnownVectors_MatchesExpected(string content, string expected)
    {
        var path = WriteFile($"sha_{Guid.NewGuid():N}.txt", Encoding.UTF8.GetBytes(content));

        Assert.Equal(expected, HashFunctions.CalculateSHA256(path));
    }

    [Fact]
    public void CalculateSHA256_MultiChunkFile_MatchesFullSha256()
    {
        var data = CreatePattern(1_200_000);
        var path = WriteFile("multichunk.bin", data);

        var expected = Convert.ToHexStringLower(SHA256.HashData(data));
        Assert.Equal(expected, HashFunctions.CalculateSHA256(path));
    }

    [Fact]
    public void CalculateSHA256_CanceledTokenOnNonEmptyFile_ThrowsOperationCanceledException()
    {
        var path = WriteFile("cancel.bin", [1, 2, 3, 4]);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.Throws<OperationCanceledException>(() => HashFunctions.CalculateSHA256(path, cts.Token));
    }

    [Fact]
    public void CalculateSHA256_CanceledTokenOnEmptyFile_ReturnsEmptyHash()
    {
        var path = WriteFile("empty_cancel.bin", []);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.Equal("e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855",
            HashFunctions.CalculateSHA256(path, cts.Token));
    }

    [Fact]
    public void CalculateSHA256_MissingFile_ThrowsFileNotFoundException()
    {
        var missing = Path.Combine(_tempDir, "missing_sha.bin");

        Assert.Throws<FileNotFoundException>(() => HashFunctions.CalculateSHA256(missing));
    }

    private static string ShortSha256(ReadOnlySpan<byte> data) =>
        Convert.ToHexStringLower(SHA256.HashData(data))[..8];

    private static byte[] CreatePattern(int length)
    {
        var data = new byte[length];
        new Random(42).NextBytes(data);
        return data;
    }
}
