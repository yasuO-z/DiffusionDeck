using System.Buffers;
using System.IO.Compression;
using System.Text;
using SkiaSharp;

namespace DiffusionDeck.IO
{
    public static class StealthPng
    {
        private enum StealthMode : byte
        {
            None,
            Alpha,
            Rgb
        }

        private const int SignatureBytes = 15;
        private const int SignatureBits = SignatureBytes * 8;
        private const int ParamLengthBits = 32;
        private const int MaxPayloadBytes = 16 * 1024 * 1024;

        private static ReadOnlySpan<byte> SigAlphaInfo => "stealth_pnginfo"u8;
        private static ReadOnlySpan<byte> SigAlphaComp => "stealth_pngcomp"u8;
        private static ReadOnlySpan<byte> SigRgbInfo => "stealth_rgbinfo"u8;
        private static ReadOnlySpan<byte> SigRgbComp => "stealth_rgbcomp"u8;

        public static string Read(Stream stream)
        {
            using var skStream = new SKManagedStream(stream, false);
            using var codec = SKCodec.Create(skStream);
            if (codec == null)
            {
                return string.Empty;
            }

            var alphaType = codec.Info.AlphaType == SKAlphaType.Opaque ? SKAlphaType.Opaque : SKAlphaType.Unpremul;
            var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, alphaType);
            using var bitmap = new SKBitmap(info);
            if (codec.GetPixels(info, bitmap.GetPixels()) != SKCodecResult.Success)
            {
                return string.Empty;
            }

            ReadOnlySpan<byte> pixels = bitmap.GetPixelSpan();
            int width = info.Width;
            int height = info.Height;
            int rowBytes = info.RowBytes;
            bool hasAlpha = alphaType != SKAlphaType.Opaque;

            Span<byte> sigA = stackalloc byte[SignatureBytes];
            Span<byte> sigRgb = stackalloc byte[SignatureBytes];
            int bitA = 0;
            int bitRgb = 0;

            bool confirmingSignature = true;
            bool readingParamLen = false;
            bool readingParam = false;
            bool compressed = false;
            StealthMode mode = StealthMode.None;

            uint lenAccum = 0;
            int lenBitsRead = 0;
            int paramLenBits = 0;

            byte[]? payloadBuffer = null;
            int payloadByteCount = 0;
            int payloadBitsRead = 0;
            int currentPayloadByte = 0;

            try
            {
                long totalPixels = (long)width * height;

                for (int x = 0; x < width; x++)
                {
                    for (int y = 0; y < height; y++)
                    {
                        int offset = y * rowBytes + x * 4;
                        int r = pixels[offset];
                        int g = pixels[offset + 1];
                        int b = pixels[offset + 2];
                        int a = pixels[offset + 3];

                        if (confirmingSignature)
                        {
                            if (hasAlpha)
                            {
                                WriteBit(sigA, bitA++, a & 1);
                            }

                            if (bitRgb < SignatureBits)
                            {
                                WriteBit(sigRgb, bitRgb++, r & 1);
                                WriteBit(sigRgb, bitRgb++, g & 1);
                                WriteBit(sigRgb, bitRgb++, b & 1);

                                if (bitRgb == SignatureBits)
                                {
                                    if (sigRgb.SequenceEqual(SigRgbInfo))
                                    {
                                        confirmingSignature = false;
                                        readingParamLen = true;
                                        mode = StealthMode.Rgb;
                                        compressed = false;
                                    }
                                    else if (sigRgb.SequenceEqual(SigRgbComp))
                                    {
                                        confirmingSignature = false;
                                        readingParamLen = true;
                                        mode = StealthMode.Rgb;
                                        compressed = true;
                                    }
                                    else if (!hasAlpha)
                                    {
                                        return string.Empty;
                                    }
                                }
                            }

                            if (confirmingSignature && hasAlpha && bitA == SignatureBits)
                            {
                                if (sigA.SequenceEqual(SigAlphaInfo))
                                {
                                    confirmingSignature = false;
                                    readingParamLen = true;
                                    mode = StealthMode.Alpha;
                                    compressed = false;
                                }
                                else if (sigA.SequenceEqual(SigAlphaComp))
                                {
                                    confirmingSignature = false;
                                    readingParamLen = true;
                                    mode = StealthMode.Alpha;
                                    compressed = true;
                                }
                                else
                                {
                                    return string.Empty;
                                }
                            }
                        }
                        else if (mode == StealthMode.Alpha)
                        {
                            if (ProcessBit(a & 1, totalPixels, isRgb: false,
                                ref readingParamLen, ref readingParam,
                                ref lenAccum, ref lenBitsRead, ref paramLenBits,
                                ref payloadBuffer, ref payloadByteCount,
                                ref payloadBitsRead, ref currentPayloadByte,
                                out bool failed))
                            {
                                goto Done;
                            }
                            if (failed) return string.Empty;
                        }
                        else if (mode == StealthMode.Rgb)
                        {
                            if (ProcessBit(r & 1, totalPixels, isRgb: true,
                                ref readingParamLen, ref readingParam,
                                ref lenAccum, ref lenBitsRead, ref paramLenBits,
                                ref payloadBuffer, ref payloadByteCount,
                                ref payloadBitsRead, ref currentPayloadByte,
                                out bool failed))
                            {
                                goto Done;
                            }
                            if (failed) return string.Empty;

                            if (ProcessBit(g & 1, totalPixels, isRgb: true,
                                ref readingParamLen, ref readingParam,
                                ref lenAccum, ref lenBitsRead, ref paramLenBits,
                                ref payloadBuffer, ref payloadByteCount,
                                ref payloadBitsRead, ref currentPayloadByte,
                                out failed))
                            {
                                goto Done;
                            }
                            if (failed) return string.Empty;

                            if (ProcessBit(b & 1, totalPixels, isRgb: true,
                                ref readingParamLen, ref readingParam,
                                ref lenAccum, ref lenBitsRead, ref paramLenBits,
                                ref payloadBuffer, ref payloadByteCount,
                                ref payloadBitsRead, ref currentPayloadByte,
                                out failed))
                            {
                                goto Done;
                            }
                            if (failed) return string.Empty;
                        }
                        else
                        {
                            return string.Empty;
                        }
                    }
                }

            Done:
                if (payloadBuffer != null && payloadByteCount > 0 && payloadBitsRead == paramLenBits)
                {
                    try
                    {
                        if (compressed)
                        {
                            return DecompressGzip(payloadBuffer, payloadByteCount);
                        }
                        return Encoding.UTF8.GetString(payloadBuffer, 0, payloadByteCount);
                    }
                    catch (Exception)
                    {
                        return string.Empty;
                    }
                }

                return string.Empty;
            }
            finally
            {
                if (payloadBuffer != null)
                {
                    ArrayPool<byte>.Shared.Return(payloadBuffer);
                }
            }
        }

        private static void WriteBit(Span<byte> target, int bitIndex, int bit)
        {
            int byteIndex = bitIndex >> 3;
            int shift = 7 - (bitIndex & 7);
            if (shift == 7)
            {
                target[byteIndex] = (byte)(bit << 7);
            }
            else
            {
                target[byteIndex] |= (byte)(bit << shift);
            }
        }

        private static bool ProcessBit(
            int bit,
            long totalPixels,
            bool isRgb,
            ref bool readingParamLen,
            ref bool readingParam,
            ref uint lenAccum,
            ref int lenBitsRead,
            ref int paramLenBits,
            ref byte[]? payloadBuffer,
            ref int payloadByteCount,
            ref int payloadBitsRead,
            ref int currentPayloadByte,
            out bool failed)
        {
            failed = false;
            if (readingParamLen)
            {
                lenAccum = (lenAccum << 1) | (uint)bit;
                lenBitsRead++;
                if (lenBitsRead == ParamLengthBits)
                {
                    long maxBits = totalPixels * (isRgb ? 3 : 1) - SignatureBits - ParamLengthBits;
                    long byteCount = lenAccum / 8;
                    if (lenAccum == 0 || lenAccum > maxBits || byteCount <= 0 || byteCount > MaxPayloadBytes)
                    {
                        failed = true;
                        return false;
                    }

                    paramLenBits = (int)lenAccum;
                    payloadByteCount = (int)byteCount;
                    payloadBuffer = ArrayPool<byte>.Shared.Rent(payloadByteCount);
                    readingParamLen = false;
                    readingParam = true;
                    payloadBitsRead = 0;
                    currentPayloadByte = 0;
                }
                return false;
            }

            if (readingParam)
            {
                currentPayloadByte = (currentPayloadByte << 1) | bit;
                payloadBitsRead++;
                if ((payloadBitsRead & 7) == 0)
                {
                    int byteIdx = (payloadBitsRead >> 3) - 1;
                    if (byteIdx < payloadByteCount)
                    {
                        payloadBuffer![byteIdx] = (byte)currentPayloadByte;
                    }
                    currentPayloadByte = 0;
                }

                return payloadBitsRead >= paramLenBits;
            }

            failed = true;
            return false;
        }

        private static string DecompressGzip(byte[] compressedData, int length)
        {
            using var inputStream = new MemoryStream(compressedData, 0, length, writable: false);
            using var gZipStream = new GZipStream(inputStream, CompressionMode.Decompress);
            using var reader = new StreamReader(gZipStream, Encoding.UTF8);
            return reader.ReadToEnd();
        }
    }
}
