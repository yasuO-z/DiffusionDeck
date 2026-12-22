using System;
using System.Buffers;
using System.IO;
using System.IO.Hashing;
using System.Security.Cryptography;
using System.Text;

namespace DiffusionDeck.Common;

public static class ByteExtensions
{
    public static string ToHexString(this byte[] input)
    {
        StringBuilder sb = new();
        foreach (byte b in input)
        {
            sb.AppendFormat("{0:x2}", b);
        }
        return sb.ToString();
    }
}


public static class StreamExtensions
{
    public static byte[] CopyAndHash(this Stream inputStream, Stream outputStream)
    {
        using SHA256 sha256 = SHA256.Create();
        byte[] buffer = new byte[8192];
        int bytesRead;

        while ((bytesRead = inputStream.Read(buffer, 0, buffer.Length)) > 0)
        {
            // Feed the buffer to SHA256
            sha256.TransformBlock(buffer, 0, bytesRead, null, 0);

            // Write to the output stream
            outputStream.Write(buffer, 0, bytesRead);
        }

        // Finalize the hash
        sha256.TransformFinalBlock([], 0, 0);

        return sha256.Hash ?? [];
    }
}

public static class Hashing
{
    public static string CalculateHash(string file)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        return CalculateHash(stream);
    }

    public static string CalculateHash(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using SHA256 sha256 = SHA256.Create();
        byte[] hashBytes = sha256.ComputeHash(stream);
        StringBuilder sb = new();
        foreach (byte b in hashBytes)
        {
            sb.AppendFormat("{0:x2}", b);
        }
        return sb.ToString();
    }

    public static string CalculateXxHash64(ReadOnlySpan<byte> data)
    {
        Span<byte> hash = stackalloc byte[8];
        XxHash64.Hash(data, hash);
        return Convert.ToHexStringLower(hash);
    }

    public static string CalculateXxHash64(string text)
    {
        int maxByteCount = Encoding.UTF8.GetMaxByteCount(text.Length);
        if (maxByteCount <= 512)
        {
            Span<byte> buffer = stackalloc byte[maxByteCount];
            int bytesWritten = Encoding.UTF8.GetBytes(text, buffer);
            return CalculateXxHash64(buffer[..bytesWritten]);
        }

        byte[] rented = ArrayPool<byte>.Shared.Rent(maxByteCount);
        try
        {
            int bytesWritten = Encoding.UTF8.GetBytes(text, rented);
            return CalculateXxHash64(rented.AsSpan(0, bytesWritten));
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    public static string CalculateXxHash128(ReadOnlySpan<byte> data)
    {
        Span<byte> hash = stackalloc byte[16];
        XxHash128.Hash(data, hash);
        return Convert.ToHexStringLower(hash);
    }

    public static string CalculateXxHash128(Stream stream)
    {
        var hasher = new XxHash128();
        hasher.Append(stream);
        Span<byte> hash = stackalloc byte[16];
        hasher.GetCurrentHash(hash);
        return Convert.ToHexStringLower(hash);
    }

    public static string CalculateXxHash128(string file)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 65536, FileOptions.SequentialScan);
        return CalculateXxHash128(stream);
    }
}