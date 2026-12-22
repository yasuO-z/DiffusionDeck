using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using DiffusionDeck.ComfyUI;
using SkiaSharp;

namespace DiffusionDeck.IO.Tests;

internal sealed class FakeNodePropertyCache : INodePropertyCache
{
    public Dictionary<string, List<string>> GetPropertiesLookup() => new();
}

internal static class TestHelpers
{
    public static ComfyUIParser CreateParser() => new(new FakeNodePropertyCache());

    public static string CreateTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"DiffusionDeckIOTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    public static void DeleteTempDir(string dir)
    {
        if (Directory.Exists(dir))
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}

internal sealed class PngBuilder
{
    private static ReadOnlySpan<byte> Signature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private readonly MemoryStream _ms = new();

    public PngBuilder(int width = 16, int height = 16)
    {
        _ms.Write(Signature);
        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0, 4), width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4, 4), height);
        ihdr[8] = 8; // bit depth
        ihdr[9] = 6; // color type RGBA
        WriteChunk("IHDR"u8, ihdr);
    }

    public PngBuilder AddText(string key, string value, bool useUtf8 = false)
    {
        var keyBytes = Encoding.Latin1.GetBytes(key);
        var valBytes = useUtf8 ? Encoding.UTF8.GetBytes(value) : Encoding.Latin1.GetBytes(value);
        var data = new byte[keyBytes.Length + 1 + valBytes.Length];
        keyBytes.CopyTo(data, 0);
        data[keyBytes.Length] = 0;
        valBytes.CopyTo(data, keyBytes.Length + 1);
        WriteChunk("tEXt"u8, data);
        return this;
    }

    public PngBuilder AddZtxt(string key, string value)
    {
        var keyBytes = Encoding.Latin1.GetBytes(key);
        var compressed = CompressZlib(Encoding.UTF8.GetBytes(value));
        var data = new byte[keyBytes.Length + 2 + compressed.Length];
        keyBytes.CopyTo(data, 0);
        data[keyBytes.Length] = 0;     // NUL separator
        data[keyBytes.Length + 1] = 0; // compression method: deflate/zlib
        compressed.CopyTo(data, keyBytes.Length + 2);
        WriteChunk("zTXt"u8, data);
        return this;
    }

    public PngBuilder AddItxt(string key, string value, bool compressed = false, string languageTag = "", string translatedKeyword = "")
    {
        var keyBytes = Encoding.Latin1.GetBytes(key);
        var langBytes = Encoding.Latin1.GetBytes(languageTag);
        var transBytes = Encoding.UTF8.GetBytes(translatedKeyword);
        var textBytes = Encoding.UTF8.GetBytes(value);
        var payload = compressed ? CompressZlib(textBytes) : textBytes;

        using var buf = new MemoryStream();
        buf.Write(keyBytes);
        buf.WriteByte(0);
        buf.WriteByte(compressed ? (byte)1 : (byte)0);
        buf.WriteByte(0); // compression method
        buf.Write(langBytes);
        buf.WriteByte(0);
        buf.Write(transBytes);
        buf.WriteByte(0);
        buf.Write(payload);

        WriteChunk("iTXt"u8, buf.ToArray());
        return this;
    }

    public PngBuilder AddExif(byte[]? payload = null)
    {
        WriteChunk("eXIf"u8, payload ?? [0x4D, 0x4D, 0x00, 0x2A, 0x00, 0x00, 0x00, 0x08]);
        return this;
    }

    public PngBuilder AddTruncatedChunk(ReadOnlySpan<byte> chunkType, uint declaredLength, ReadOnlySpan<byte> partialData)
    {
        Span<byte> header = stackalloc byte[8];
        BinaryPrimitives.WriteUInt32BigEndian(header[..4], declaredLength);
        chunkType.CopyTo(header[4..]);
        _ms.Write(header);
        _ms.Write(partialData);
        return this;
    }

    public byte[] Build()
    {
        WriteChunk("IEND"u8, []);
        return _ms.ToArray();
    }

    public byte[] BuildWithoutIend() => _ms.ToArray();

    private void WriteChunk(ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> header = stackalloc byte[8];
        BinaryPrimitives.WriteUInt32BigEndian(header[..4], (uint)data.Length);
        type.CopyTo(header[4..]);
        _ms.Write(header);
        _ms.Write(data);
        _ms.Write([0, 0, 0, 0]); // placeholder CRC
    }

    private static byte[] CompressZlib(byte[] raw)
    {
        using var outMs = new MemoryStream();
        using (var zlib = new ZLibStream(outMs, CompressionMode.Compress, leaveOpen: true))
        {
            zlib.Write(raw);
        }
        return outMs.ToArray();
    }
}

internal static class ImageFactory
{
    public static byte[] CreateImage(int width, int height, SKEncodedImageFormat format, int quality = 90)
    {
        var info = new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque);
        using var bitmap = new SKBitmap(info);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(new SKColor(100, 150, 200, 255));
        }
        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(format, quality);
        return encoded.ToArray();
    }

    public static byte[] CreateStealthPng(string payload, bool alphaMode, bool compress, int width = 64, int height = 64)
    {
        var sigStr = (alphaMode, compress) switch
        {
            (true, false) => "stealth_pnginfo",
            (true, true) => "stealth_pngcomp",
            (false, false) => "stealth_rgbinfo",
            (false, true) => "stealth_rgbcomp"
        };

        var payloadBytes = Encoding.UTF8.GetBytes(payload);
        if (compress)
        {
            using var ms = new MemoryStream();
            using (var gz = new GZipStream(ms, CompressionMode.Compress, leaveOpen: true))
            {
                gz.Write(payloadBytes);
            }
            payloadBytes = ms.ToArray();
        }

        return CreateStealthPngRaw(sigStr, (uint)(payloadBytes.Length * 8), payloadBytes, alphaMode, width, height);
    }

    public static byte[] CreateStealthPngRaw(
        string signature,
        uint declaredBitLength,
        byte[] payloadBytes,
        bool alphaMode,
        int width = 64,
        int height = 64)
    {
        var sigBytes = Encoding.ASCII.GetBytes(signature);
        var lenBytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(lenBytes, declaredBitLength);

        var streamBytes = new byte[sigBytes.Length + lenBytes.Length + payloadBytes.Length];
        sigBytes.CopyTo(streamBytes, 0);
        lenBytes.CopyTo(streamBytes, sigBytes.Length);
        payloadBytes.CopyTo(streamBytes, sigBytes.Length + lenBytes.Length);

        var bits = new List<int>(streamBytes.Length * 8);
        foreach (var b in streamBytes)
        {
            for (int i = 7; i >= 0; i--)
            {
                bits.Add((b >> i) & 1);
            }
        }

        var alphaType = alphaMode ? SKAlphaType.Unpremul : SKAlphaType.Opaque;
        var info = new SKImageInfo(width, height, SKColorType.Rgba8888, alphaType);
        using var bitmap = new SKBitmap(info);
        var pixels = bitmap.GetPixelSpan();
        int rowBytes = info.RowBytes;

        // Initialize all pixels so PNG retains alpha channel when alphaMode is true
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int offset = y * rowBytes + x * 4;
                pixels[offset] = 128;
                pixels[offset + 1] = 128;
                pixels[offset + 2] = 128;
                pixels[offset + 3] = alphaMode ? (byte)254 : (byte)255;
            }
        }

        int bitIdx = 0;
        for (int x = 0; x < width && bitIdx < bits.Count; x++)
        {
            for (int y = 0; y < height && bitIdx < bits.Count; y++)
            {
                int offset = y * rowBytes + x * 4;
                if (alphaMode)
                {
                    pixels[offset + 3] = (byte)(254 | bits[bitIdx++]);
                }
                else
                {
                    if (bitIdx < bits.Count)
                        pixels[offset] = (byte)((pixels[offset] & 0xFE) | bits[bitIdx++]);
                    if (bitIdx < bits.Count)
                        pixels[offset + 1] = (byte)((pixels[offset + 1] & 0xFE) | bits[bitIdx++]);
                    if (bitIdx < bits.Count)
                        pixels[offset + 2] = (byte)((pixels[offset + 2] & 0xFE) | bits[bitIdx++]);
                }
            }
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
    }
}
