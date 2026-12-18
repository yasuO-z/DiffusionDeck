using System.Security.Cryptography;

namespace DiffusionDeck.IO;

public static class HashFunctions
{
    public static string CalculateHash(string file)
    {
        var buffer = new byte[0x10000];
        int bytesRead;
        using (var f = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            if (f.Length > 0x100000)
            {
                f.Seek(0x100000, SeekOrigin.Begin);
            }
            bytesRead = f.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
        }

        byte[] hash = SHA256.HashData(buffer.AsSpan(0, bytesRead));
        return Convert.ToHexString(hash).ToLowerInvariant()[..8];
    }

    public static string CalculateSHA256(string file, CancellationToken cancellationToken = default)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var f = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        var buffer = new byte[1024 * 1024];

        int br;
        while ((br = f.Read(buffer, 0, buffer.Length)) > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            sha.AppendData(buffer, 0, br);
        }

        return Convert.ToHexString(sha.GetCurrentHash()).ToLowerInvariant();
    }
}