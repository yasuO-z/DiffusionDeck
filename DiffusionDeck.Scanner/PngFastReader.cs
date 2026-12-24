using System.Buffers;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Unicode;
using DiffusionDeck.ComfyUI;

namespace DiffusionDeck.IO;

internal static class PngFastReader
{
    private enum TextChunkKind : byte
    {
        Text,
        Ztxt,
        Itxt
    }

    private static ReadOnlySpan<byte> PngSignature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    public static bool Read(
        Stream stream,
        string file,
        ComfyUIParser parser,
        MetadataReadTiming? timing,
        out FileParameters? fileParameters,
        out int headerWidth,
        out int headerHeight)
    {
        fileParameters = null;
        headerWidth = 0;
        headerHeight = 0;

        long tContainer = timing != null ? Stopwatch.GetTimestamp() : 0;

        Span<byte> sig = stackalloc byte[8];
        if (stream.ReadAtLeast(sig, 8, throwOnEndOfStream: false) < 8 || !sig.SequenceEqual(PngSignature))
        {
            timing?.ContainerReadTicks += Stopwatch.GetTimestamp() - tContainer;
            return false;
        }

        var textTags = new List<(string Key, string Value)>(8);
        bool hasExifChunk = false;
        bool hasPrimaryMetadata = false;

        long deferredWorkflowOffset = -1;
        int deferredWorkflowLength = 0;
        TextChunkKind deferredWorkflowKind = TextChunkKind.Text;

        Span<byte> chunkHeader = stackalloc byte[8];
        Span<byte> ihdrBuf = stackalloc byte[8];
        Span<byte> peekBuf = stackalloc byte[80];

        long streamLen = stream.Length;

        while (stream.ReadAtLeast(chunkHeader, 8, throwOnEndOfStream: false) == 8)
        {
            uint length = BinaryPrimitives.ReadUInt32BigEndian(chunkHeader[..4]);
            ReadOnlySpan<byte> type = chunkHeader.Slice(4, 4);

            if (length > int.MaxValue || stream.Position + (long)length > streamLen)
            {
                break;
            }

            if (type.SequenceEqual("IHDR"u8))
            {
                if (length >= 8 && stream.ReadAtLeast(ihdrBuf, 8, throwOnEndOfStream: false) == 8)
                {
                    int w = BinaryPrimitives.ReadInt32BigEndian(ihdrBuf[..4]);
                    int h = BinaryPrimitives.ReadInt32BigEndian(ihdrBuf.Slice(4, 4));
                    if (w > 0) headerWidth = w;
                    if (h > 0) headerHeight = h;
                    long remaining = (long)length - 8 + 4;
                    if (remaining > 0) stream.Seek(remaining, SeekOrigin.Current);
                }
                else
                {
                    stream.Seek((long)length + 4, SeekOrigin.Current);
                }
            }
            else if (type.SequenceEqual("tEXt"u8) || type.SequenceEqual("zTXt"u8) || type.SequenceEqual("iTXt"u8))
            {
                TextChunkKind kind = type[0] == (byte)'t'
                    ? TextChunkKind.Text
                    : type[0] == (byte)'z'
                        ? TextChunkKind.Ztxt
                        : TextChunkKind.Itxt;

                int intLen = (int)length;
                if (intLen <= 1)
                {
                    stream.Seek((long)length + 4, SeekOrigin.Current);
                    continue;
                }

                int peekLen = Math.Min(intLen, peekBuf.Length);
                long chunkStartPos = stream.Position;
                int actualPeek = stream.ReadAtLeast(peekBuf[..peekLen], peekLen, throwOnEndOfStream: false);
                if (actualPeek < peekLen)
                {
                    break;
                }

                int nulIdx = peekBuf[..peekLen].IndexOf((byte)0);
                if (nulIdx <= 0)
                {
                    long skip = (long)(intLen - peekLen) + 4;
                    if (skip > 0) stream.Seek(skip, SeekOrigin.Current);
                    continue;
                }

                ReadOnlySpan<byte> keyBytes = peekBuf[..nulIdx];
                if (keyBytes.SequenceEqual("workflow"u8))
                {
                    if (!hasPrimaryMetadata && deferredWorkflowOffset < 0)
                    {
                        deferredWorkflowOffset = chunkStartPos;
                        deferredWorkflowLength = intLen;
                        deferredWorkflowKind = kind;
                    }
                    long skip = (long)(intLen - peekLen) + 4;
                    if (skip > 0) stream.Seek(skip, SeekOrigin.Current);
                    continue;
                }

                byte[] rented = ArrayPool<byte>.Shared.Rent(intLen);
                try
                {
                    peekBuf[..peekLen].CopyTo(rented);
                    int rest = intLen - peekLen;
                    if (rest > 0)
                    {
                        int readRest = stream.ReadAtLeast(rented.AsSpan(peekLen, rest), rest, throwOnEndOfStream: false);
                        if (readRest < rest) break;
                    }
                    // Skip 4-byte CRC
                    stream.Seek(4, SeekOrigin.Current);

                    if (TryDecodeTextChunk(rented, intLen, nulIdx, kind, out var key, out var value))
                    {
                        textTags.Add((key, value));
                        if (!hasPrimaryMetadata && IsPrimaryMetadataKey(key))
                        {
                            hasPrimaryMetadata = true;
                        }
                    }
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(rented);
                }
            }
            else if (type.SequenceEqual("eXIf"u8))
            {
                hasExifChunk = true;
                stream.Seek((long)length + 4, SeekOrigin.Current);
            }
            else if (type.SequenceEqual("IDAT"u8))
            {
                if (hasPrimaryMetadata)
                {
                    break;
                }
                stream.Seek((long)length + 4, SeekOrigin.Current);
            }
            else if (type.SequenceEqual("IEND"u8))
            {
                break;
            }
            else
            {
                // Skip IDAT and any other ancillary/unknown chunks without reading them
                stream.Seek((long)length + 4, SeekOrigin.Current);
            }
        }

        long tTagStart = Stopwatch.GetTimestamp();
        timing?.ContainerReadTicks += tTagStart - tContainer;
        long comfyBefore = timing?.ComfyParseTicks ?? 0;

        var format = Metadata.MetaFormat.Unknown;
        decimal aestheticScore = 0;

        for (int i = 0; i < textTags.Count; i++)
        {
            var (key, val) = textTags[i];

            if (string.Equals(key, "parameters", StringComparison.Ordinal))
            {
                if (fileParameters == null)
                {
                    var trimmed = val.AsSpan().TrimStart();
                    if (trimmed.StartsWith("{", StringComparison.Ordinal))
                    {
                        if (val.Contains("sui_image_params", StringComparison.Ordinal))
                        {
                            fileParameters = Metadata.ReadStableSwarmParameters(val);
                            format = Metadata.MetaFormat.SwarmUI;
                        }
                        else
                        {
                            try
                            {
                                fileParameters = Metadata.ReadRuinedFooocusParameters(val);
                                format = Metadata.MetaFormat.RuinedFooocus;
                            }
                            catch (Exception)
                            {
                                fileParameters = Metadata.ReadA111Parameters(val);
                                format = Metadata.MetaFormat.A1111;
                            }
                        }
                    }
                    else
                    {
                        fileParameters = Metadata.ReadA111Parameters(val);
                        format = Metadata.MetaFormat.A1111;
                    }
                }
            }
            else if (string.Equals(key, "Comment", StringComparison.Ordinal))
            {
                if (fileParameters == null)
                {
                    if (HasNovelAiSoftwareTag(textTags))
                    {
                        format = Metadata.MetaFormat.NovelAI;
                        fileParameters = Metadata.ReadNovelAIParametersFromTags(file, textTags, headerWidth, headerHeight);
                    }
                    else
                    {
                        format = Metadata.MetaFormat.FooocusMRE;
                        fileParameters = Metadata.ReadFooocusMREParameters(val);
                    }
                }
            }
            else if (string.Equals(key, "Software", StringComparison.Ordinal) && string.Equals(val, "NovelAI", StringComparison.Ordinal))
            {
                if (fileParameters == null)
                {
                    format = Metadata.MetaFormat.NovelAI;
                    fileParameters = Metadata.ReadNovelAIParametersFromTags(file, textTags, headerWidth, headerHeight);
                }
            }
            else if (string.Equals(key, "Dream", StringComparison.Ordinal))
            {
                format = Metadata.MetaFormat.InvokeAI;
                fileParameters = Metadata.ReadInvokeAIParameters(file, val);
            }
            else if (string.Equals(key, "sd-metadata", StringComparison.Ordinal))
            {
                format = Metadata.MetaFormat.InvokeAINew;
                fileParameters = Metadata.ReadInvokeAIParametersNew(file, val);
            }
            else if (string.Equals(key, "invokeai_metadata", StringComparison.Ordinal))
            {
                format = Metadata.MetaFormat.InvokeAI2;
                fileParameters = Metadata.ReadInvokeAIParameters2(file, val);
            }
            else if (string.Equals(key, "prompt", StringComparison.Ordinal))
            {
                var trimmed = val.AsSpan().TrimStart();
                bool isJson = trimmed.StartsWith("{", StringComparison.Ordinal);
                format = isJson ? Metadata.MetaFormat.ComfyUI : Metadata.MetaFormat.EasyDiffusion;
                var tempParameters = isJson
                    ? Metadata.ReadComfyUIParameters(val, parser, isProperJson: true, timing)
                    : Metadata.ReadEasyDiffusionParametersFromTags(textTags);

                if (fileParameters == null)
                {
                    fileParameters = tempParameters;
                }
                else
                {
                    fileParameters.WorkflowId = tempParameters.WorkflowId;
                    fileParameters.Workflow = tempParameters.Workflow;
                    fileParameters.Nodes = tempParameters.Nodes;
                }
            }
            else if (string.Equals(key, "Score", StringComparison.Ordinal))
            {
                decimal.TryParse(val, NumberStyles.Any, CultureInfo.InvariantCulture, out aestheticScore);
            }
            else if (string.Equals(key, "aesthetic_score", StringComparison.Ordinal))
            {
                decimal.TryParse(val, NumberStyles.Any, CultureInfo.InvariantCulture, out aestheticScore);
            }
        }

        if (fileParameters == null && deferredWorkflowOffset >= 0)
        {
            stream.Seek(deferredWorkflowOffset, SeekOrigin.Begin);
            byte[] rented = ArrayPool<byte>.Shared.Rent(deferredWorkflowLength);
            try
            {
                int read = stream.ReadAtLeast(rented.AsSpan(0, deferredWorkflowLength), deferredWorkflowLength, throwOnEndOfStream: false);
                if (read == deferredWorkflowLength)
                {
                    int nulIdx = rented.AsSpan(0, deferredWorkflowLength).IndexOf((byte)0);
                    if (nulIdx > 0 && TryDecodeTextChunk(rented, deferredWorkflowLength, nulIdx, deferredWorkflowKind, out _, out var wfVal))
                    {
                        var wfTrimmed = wfVal.Trim();
                        if (wfTrimmed.StartsWith("{", StringComparison.Ordinal))
                        {
                            format = Metadata.MetaFormat.ComfyUI;
                            fileParameters = Metadata.ReadComfyUIParameters(wfTrimmed, parser, isProperJson: true, timing);
                        }
                    }
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }

        if (aestheticScore > 0)
        {
            fileParameters ??= new FileParameters();
            fileParameters.AestheticScore = aestheticScore;
            if (fileParameters.OtherParameters == null)
            {
                fileParameters.OtherParameters = $"aesthetic_score: {fileParameters.AestheticScore}";
            }
            else
            {
                fileParameters.OtherParameters += $"\naesthetic_score: {fileParameters.AestheticScore}";
            }
        }

        if (fileParameters != null && (fileParameters.Width == 0 || fileParameters.Height == 0))
        {
            if (headerWidth > 0) fileParameters.Width = headerWidth;
            if (headerHeight > 0) fileParameters.Height = headerHeight;
        }

        if (timing != null)
        {
            long tagElapsed = Stopwatch.GetTimestamp() - tTagStart - (timing.ComfyParseTicks - comfyBefore);
            if (tagElapsed > 0) timing.TagParseTicks += tagElapsed;
            if (format != Metadata.MetaFormat.Unknown) timing.DetectedFormat = format.ToString();
        }

        return hasExifChunk;
    }

    private static bool IsPrimaryMetadataKey(string key) =>
        key is "prompt" or "parameters" or "Comment" or "Dream" or "sd-metadata" or "invokeai_metadata";

    private static bool HasNovelAiSoftwareTag(List<(string Key, string Value)> tags)
    {
        for (int i = 0; i < tags.Count; i++)
        {
            if (string.Equals(tags[i].Key, "Software", StringComparison.Ordinal) &&
                string.Equals(tags[i].Value, "NovelAI", StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }

    private static bool TryDecodeTextChunk(
        byte[] buffer,
        int length,
        int nulIdx,
        TextChunkKind kind,
        out string key,
        out string value)
    {
        var data = buffer.AsSpan(0, length);
        key = Encoding.Latin1.GetString(data[..nulIdx]);
        value = string.Empty;

        switch (kind)
        {
            case TextChunkKind.Text:
            {
                var valSpan = data[(nulIdx + 1)..];
                value = DecodeUtf8OrLatin1(valSpan);
                return true;
            }
            case TextChunkKind.Ztxt:
            {
                if (nulIdx + 2 > data.Length) return false;
                byte compressionMethod = data[nulIdx + 1];
                if (compressionMethod != 0) return false;
                int compOffset = nulIdx + 2;
                value = DecompressZlibToString(buffer, compOffset, length - compOffset);
                return true;
            }
            case TextChunkKind.Itxt:
            {
                if (nulIdx + 3 > data.Length) return false;
                byte compressionFlag = data[nulIdx + 1];
                byte compressionMethod = data[nulIdx + 2];

                int pos = nulIdx + 3;
                int langNul = data[pos..].IndexOf((byte)0);
                if (langNul < 0) return false;
                pos += langNul + 1;

                if (pos > data.Length) return false;
                int transNul = data[pos..].IndexOf((byte)0);
                if (transNul < 0) return false;
                pos += transNul + 1;

                if (compressionFlag == 0)
                {
                    value = DecodeUtf8OrLatin1(data[pos..]);
                    return true;
                }
                if (compressionFlag == 1 && compressionMethod == 0)
                {
                    value = DecompressZlibToString(buffer, pos, length - pos);
                    return true;
                }
                return false;
            }
            default:
                return false;
        }
    }

    private static string DecodeUtf8OrLatin1(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty) return string.Empty;
        return Utf8.IsValid(bytes)
            ? Encoding.UTF8.GetString(bytes)
            : Encoding.Latin1.GetString(bytes);
    }

    private static string DecompressZlibToString(byte[] buffer, int offset, int count)
    {
        if (count <= 0) return string.Empty;
        using var input = new MemoryStream(buffer, offset, count, writable: false);
        using var zlib = new ZLibStream(input, CompressionMode.Decompress);
        using var outMs = new MemoryStream();
        zlib.CopyTo(outMs);
        if (outMs.TryGetBuffer(out var seg))
        {
            return DecodeUtf8OrLatin1(seg.AsSpan());
        }
        return DecodeUtf8OrLatin1(outMs.ToArray());
    }
}
