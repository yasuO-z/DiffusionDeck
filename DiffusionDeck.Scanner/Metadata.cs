using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.RegularExpressions;
using Directory = MetadataExtractor.Directory;
using Dir = System.IO.Directory;
using System.Globalization;
using DiffusionDeck.Common;
using System.Text;
using DiffusionDeck.ComfyUI;
using SkiaSharp;
using MetadataExtractor;
using MetadataExtractor.Formats.Jpeg;
using MetadataExtractor.Formats.Png;
using MetadataExtractor.Formats.WebP;
using MetadataExtractor.Formats.QuickTime;
using MetadataExtractor.Formats.WebM;

namespace DiffusionDeck.IO;

public class Metadata
{
    private static ConcurrentDictionary<string, List<string>> DirectoryTextFileCache = new ConcurrentDictionary<string, List<string>>();

    public static List<string> GetDirectoryTextFileCache(string path)
    {
        var files = Dir.GetFiles(path, "*.txt").ToList();
        // TODO: Fix possible duplicate path
        return DirectoryTextFileCache.AddOrUpdate(path, files, (a, b) =>
        {
            return b.Concat(files).Distinct().ToList();
        });
    }

    public enum MetaFormat
    {
        A1111,
        NovelAI,
        InvokeAI,
        InvokeAINew,
        InvokeAI2,
        EasyDiffusion,
        ComfyUI,
        RuinedFooocus,
        FooocusMRE,
        Fooocus,
        SwarmUI,
        Unknown,
    }

    public enum FileType
    {
        PNG,
        JPEG,
        WebP,
        MP4,
        WebM,
        Other = -1,
    }

    private static ReadOnlySpan<byte> PNGMagic => [0x89, 0x50, 0x4E, 0x47];
    private static ReadOnlySpan<byte> JPEGMagic => [0xFF, 0xD8, 0xFF];
    private static ReadOnlySpan<byte> RIFFMagic => [0x52, 0x49, 0x46, 0x46];
    private static ReadOnlySpan<byte> WebPMagic => [0x57, 0x45, 0x42, 0x50];
    private static ReadOnlySpan<byte> WebMMagic => [0x1A, 0x45, 0xDF, 0xA3];

    private static FileType GetFileType(Stream stream)
    {
        Span<byte> span = stackalloc byte[12];

        int bytesRead = stream.ReadAtLeast(span, span.Length, throwOnEndOfStream: false);
        if (bytesRead < span.Length)
        {
            return FileType.Other;
        }

        if (span.StartsWith(PNGMagic))
        {
            return FileType.PNG;
        }
        if (span.StartsWith(JPEGMagic) && ((span[3] & 0xE0) == 0xE0))
        {
            return FileType.JPEG;
        }
        if (span.StartsWith(RIFFMagic) && span.Slice(8, 4).SequenceEqual(WebPMagic))
        {
            return FileType.WebP;
        }
        if (span.StartsWith(WebMMagic))
        {
            return FileType.WebM;
        }
        if (span.Slice(4, 4).SequenceEqual("ftyp"u8))
        {
            return FileType.MP4;
        }

        return FileType.Other;
    }



    public static FileParameters? ReadFromFile(string file, ComfyUIParser parser, MetadataReadTiming? timing = null)
    {
        long totalStart = timing != null ? Stopwatch.GetTimestamp() : 0;
        FileParameters? fileParameters = null;

        try
        {
            bool failed = false;
            int retry = 0;
            do
            {
                try
                {
                    fileParameters = Metadata.ReadFromFileInternal(file, parser, timing);
                    failed = false;
                }
                catch (IOException) when (retry < 10)
                {
                    failed = true;
                    long retryStart = timing != null ? Stopwatch.GetTimestamp() : 0;
                    Thread.Sleep(500);
                    if (timing != null)
                    {
                        timing.RetryCount++;
                        timing.RetryWaitTicks += Stopwatch.GetTimestamp() - retryStart;
                    }
                    retry++;
                }
            } while (failed);



        }
        catch (Exception e)
        {
            Logger.Log($"An error occurred while reading {file}: {e.Message}\r\n\r\n{e.StackTrace}");
            fileParameters ??= new FileParameters();
            fileParameters.HasError = true;
            fileParameters.ErrorMessage = $"{e.Message}\r\n\r\n{e.StackTrace}";
        }
        finally
        {
            long finStart = timing != null ? Stopwatch.GetTimestamp() : 0;
            fileParameters ??= new FileParameters()
            {
                NoMetadata = true
            };

            if (fileParameters.FileSize <= 0)
            {
                FileInfo fileInfo = new FileInfo(file);
                if (fileInfo.Exists) fileParameters.FileSize = fileInfo.Length;
            }
            fileParameters.Path = file;

            var lowerExt = Path.GetExtension(file).ToLowerInvariant();
            if (lowerExt is ".mp4" or ".webm" or ".mov" or ".mkv" or ".m4v")
            {
                fileParameters.Type = ImageType.Video;
            }

            if (timing != null)
            {
                long now = Stopwatch.GetTimestamp();
                timing.FileSizeBytes = fileParameters.FileSize;
                timing.FinalizeTicks += now - finStart;
                timing.TotalTicks = now - totalStart;
            }
        }

        return fileParameters;
    }

    public static FileParameters? ReadFromFileInternal(string file, ComfyUIParser parser, MetadataReadTiming? timing = null)
    {
        ImageType imageType = ImageType.Image;

        FileParameters? fileParameters = null;

        var ext = Path.GetExtension(file).ToLowerInvariant();

        long tOpen = timing != null ? Stopwatch.GetTimestamp() : 0;
        using var fileStream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 65536);
        long streamLength = fileStream.Length;
        if (timing != null)
        {
            timing.FileReadAndHashTicks += Stopwatch.GetTimestamp() - tOpen;
        }

        // Some PNGs are JPEGs in disguise, read the magic to make sure we have the correct file type
        long tMagic = timing != null ? Stopwatch.GetTimestamp() : 0;
        var fileType = GetFileType(fileStream);

        if (fileType == FileType.Other)
        {
            var lowerExt = Path.GetExtension(file).ToLowerInvariant();
            if (lowerExt is ".mp4" or ".mov" or ".m4v")
            {
                fileType = FileType.MP4;
            }
            else if (lowerExt is ".webm" or ".mkv")
            {
                fileType = FileType.WebM;
            }
        }
        if (timing != null)
        {
            timing.MagicDetectTicks += Stopwatch.GetTimestamp() - tMagic;
            timing.FileType = fileType.ToString();
        }

        fileStream.Seek(0, SeekOrigin.Begin);
        int headerWidth = 0;
        int headerHeight = 0;

        // Now, attempt to read the metadata
        switch (fileType)
        {
            case FileType.WebM:
                {
                    imageType = ImageType.Video;

                    long tContainer = timing != null ? Stopwatch.GetTimestamp() : 0;
                    IEnumerable<Directory> directories = WebMMetadataReader.ReadMetadata(fileStream);
                    long tTagStart = timing != null ? Stopwatch.GetTimestamp() : 0;
                    if (timing != null) timing.ContainerReadTicks += tTagStart - tContainer;
                    long comfyBefore = timing?.ComfyParseTicks ?? 0;

                    foreach (var directory in directories)
                    {
                        switch (directory.Name)
                        {
                            case "WebM Directory":
                                {
                                    foreach (var tag in directory.Tags)
                                    {
                                        if (tag.Name is "Comment" or "Description")
                                        {
                                            var desc = tag.Description;
                                            if (!string.IsNullOrWhiteSpace(desc))
                                            {
                                                fileParameters = ParseVideoMetadataText(desc, parser, timing);
                                            }
                                        }
                                    }

                                    break;
                                }
                        }
                    }

                    if (timing != null)
                    {
                        long tagElapsed = (Stopwatch.GetTimestamp() - tTagStart) - (timing.ComfyParseTicks - comfyBefore);
                        if (tagElapsed > 0) timing.TagParseTicks += tagElapsed;
                    }

                    TryEnrichVideoMetadataWithFfprobe(file, parser, ref fileParameters, ref headerWidth, ref headerHeight, timing);
                    if (timing != null && fileParameters != null && timing.DetectedFormat == "None")
                    {
                        timing.DetectedFormat = "Video";
                    }

                    break;
                }
            case FileType.MP4:
                {
                    imageType = ImageType.Video;

                    long tContainer = timing != null ? Stopwatch.GetTimestamp() : 0;
                    IEnumerable<Directory> directories = QuickTimeMetadataReader.ReadMetadata(fileStream);
                    long tTagStart = timing != null ? Stopwatch.GetTimestamp() : 0;
                    if (timing != null) timing.ContainerReadTicks += tTagStart - tContainer;
                    long comfyBefore = timing?.ComfyParseTicks ?? 0;

                    foreach (var directory in directories)
                    {
                        switch (directory.Name)
                        {
                            case "QuickTime Track Header":
                                {
                                    foreach (var tag in directory.Tags)
                                    {
                                        switch (tag.Name)
                                        {
                                            case "Width":
                                                if (int.TryParse(tag.Description, out var w) && w > 0)
                                                {
                                                    headerWidth = w;
                                                }
                                                break;
                                            case "Height":
                                                if (int.TryParse(tag.Description, out var h) && h > 0)
                                                {
                                                    headerHeight = h;
                                                }
                                                break;
                                        }
                                    }

                                    break;
                                }
                            case "QuickTime Metadata Header":
                            case "QuickTime User Data":
                                {
                                    foreach (var tag in directory.Tags)
                                    {
                                        if (tag.Name is "Comment" or "Description")
                                        {
                                            var desc = tag.Description;
                                            if (!string.IsNullOrWhiteSpace(desc))
                                            {
                                                fileParameters ??= ParseVideoMetadataText(desc, parser, timing);
                                            }
                                        }
                                    }

                                    break;
                                }
                        }
                    }

                    if (timing != null)
                    {
                        long tagElapsed = (Stopwatch.GetTimestamp() - tTagStart) - (timing.ComfyParseTicks - comfyBefore);
                        if (tagElapsed > 0) timing.TagParseTicks += tagElapsed;
                    }

                    TryEnrichVideoMetadataWithFfprobe(file, parser, ref fileParameters, ref headerWidth, ref headerHeight, timing);
                    if (timing != null && fileParameters != null && timing.DetectedFormat == "None")
                    {
                        timing.DetectedFormat = "Video";
                    }

                    break;
                }
            case FileType.PNG:
                {
                    bool hasExifChunk = PngFastReader.Read(fileStream, file, parser, timing, out fileParameters, out headerWidth, out headerHeight);

                    if (fileParameters == null && hasExifChunk)
                    {
                        long tExifContainer = timing != null ? Stopwatch.GetTimestamp() : 0;
                        fileStream.Seek(0, SeekOrigin.Begin);
                        IEnumerable<Directory> directories = PngMetadataReader.ReadMetadata(fileStream);
                        long tExifTag = timing != null ? Stopwatch.GetTimestamp() : 0;
                        if (timing != null) timing.ContainerReadTicks += tExifTag - tExifContainer;

                        foreach (var directory in directories)
                        {
                            if (directory.Name == "Exif SubIFD")
                            {
                                foreach (var tag in directory.Tags)
                                {
                                    if (tag.Name == "User Comment")
                                    {
                                        var desc = tag.Description;
                                        if (!string.IsNullOrEmpty(desc))
                                        {
                                            fileParameters = ReadA111Parameters(desc);
                                            if (timing != null) timing.DetectedFormat = nameof(MetaFormat.A1111);
                                        }
                                    }
                                }
                            }
                        }

                        if (fileParameters != null && (fileParameters.Width == 0 || fileParameters.Height == 0))
                        {
                            if (headerWidth > 0) fileParameters.Width = headerWidth;
                            if (headerHeight > 0) fileParameters.Height = headerHeight;
                        }

                        if (timing != null) timing.TagParseTicks += Stopwatch.GetTimestamp() - tExifTag;
                    }

                    break;
                }

            case FileType.JPEG:
                {
                    var format = MetaFormat.Unknown;

                    long tContainer = timing != null ? Stopwatch.GetTimestamp() : 0;
                    IEnumerable<Directory> directories = JpegMetadataReader.ReadMetadata(fileStream);
                    long tTagStart = timing != null ? Stopwatch.GetTimestamp() : 0;
                    if (timing != null) timing.ContainerReadTicks += tTagStart - tContainer;
                    long comfyBefore = timing?.ComfyParseTicks ?? 0;

                    try
                    {
                        var isFoocus = false;
                        foreach (var directory in directories)
                        {
                            if (directory.Name == "Exif SubIFD")
                            {
                                foreach (var tag in directory.Tags)
                                {
                                    switch (tag.Name)
                                    {
                                        case "User Comment":
                                            var description = tag.Description;
                                            if (description is not null && description.Contains("sui_image_params", StringComparison.Ordinal))
                                            {
                                                fileParameters = ReadStableSwarmParameters(description);
                                            }
                                            break;
                                    }
                                }
                            }
                            else if (directory.Name == "Exif IFD0")
                            {
                                foreach (var tag in directory.Tags)
                                {
                                    switch (tag.Name)
                                    {
                                        case "Software":
                                            var swDesc = tag.Description;
                                            if (swDesc is not null && swDesc.StartsWith("Fooocus", StringComparison.Ordinal))
                                            {
                                                isFoocus = true;
                                            }
                                            break;

                                        case "Makernote":
                                            if (isFoocus)
                                            {
                                                format = tag.Description switch
                                                {
                                                    "fooocus" => MetaFormat.Fooocus,
                                                    "a1111" => MetaFormat.A1111,
                                                    _ => format
                                                };
                                            }
                                            break;

                                        case "User Comment":
                                            var ucDesc = tag.Description;
                                            if (isFoocus)
                                            {
                                                if (ucDesc is not null)
                                                {
                                                    fileParameters = format switch
                                                    {
                                                        MetaFormat.Fooocus => ReadFooocusParameters(ucDesc),
                                                        MetaFormat.A1111 => ReadA111Parameters(ucDesc),
                                                        _ => fileParameters
                                                    };
                                                }
                                            }
                                            else
                                            {
                                                if (ucDesc is not null && ucDesc.StartsWith("{\"prompt\":", StringComparison.Ordinal))
                                                {
                                                    format = MetaFormat.ComfyUI;
                                                    var tempParameters = ReadComfyUIParameters(ucDesc, parser, true, timing);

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
                                            }
                                            break;
                                    }
                                }


                            }
                        }

                        if (fileParameters == null)
                        {
                            format = MetaFormat.A1111;

                            fileParameters = ReadAutomatic1111Parameters(file, directories);
                        }
                    }
                    catch (Exception e)
                    {
                        Logger.Log($"An error occurred while reading {file}: {e.Message}\r\n\r\n{e.StackTrace}");
                    }

                    if (timing != null)
                    {
                        long tagElapsed = (Stopwatch.GetTimestamp() - tTagStart) - (timing.ComfyParseTicks - comfyBefore);
                        if (tagElapsed > 0) timing.TagParseTicks += tagElapsed;
                        if (fileParameters != null && format != MetaFormat.Unknown) timing.DetectedFormat = format.ToString();
                    }

                    break;
                }

            case FileType.WebP:
                {
                    long tContainer = timing != null ? Stopwatch.GetTimestamp() : 0;
                    IEnumerable<Directory> directories = WebPMetadataReader.ReadMetadata(fileStream);
                    long tTagStart = timing != null ? Stopwatch.GetTimestamp() : 0;
                    if (timing != null) timing.ContainerReadTicks += tTagStart - tContainer;
                    long comfyBefore = timing?.ComfyParseTicks ?? 0;

                    try
                    {
                        // Added ComfyUI metadata loading
                        foreach (var directory in directories)
                        {
                            if (directory.Name == "Exif IFD0")
                            {
                                foreach (var tag in directory.Tags)
                                {
                                    switch (tag.Name)
                                    {
                                        case "Make":
                                            // The workflow is stored in the Make tag.
                                            var makeDesc = tag.Description;
                                            if (!string.IsNullOrEmpty(makeDesc))
                                            {
                                                try
                                                {
                                                    // Check if it is JSON format
                                                    var trimmedMake = makeDesc.Trim();
                                                    if (trimmedMake.StartsWith("workflow:", StringComparison.Ordinal))
                                                    {
                                                        var makeData = trimmedMake.Substring("workflow:".Length).TrimStart();
                                                        if (makeData.StartsWith("{", StringComparison.Ordinal))
                                                        {
                                                            long tComfy = timing != null ? Stopwatch.GetTimestamp() : 0;
                                                            fileParameters ??= new FileParameters();
                                                            fileParameters.Workflow = makeData;

                                                            var root = JsonDocument.Parse(makeData);
                                                            fileParameters.WorkflowId = GetHashCode(root.RootElement).ToString("X");

                                                            var pnodes = parser.Parse(fileParameters.WorkflowId, fileParameters.Workflow);
                                                            fileParameters.Nodes = pnodes;
                                                            if (timing != null)
                                                            {
                                                                timing.ComfyParseTicks += Stopwatch.GetTimestamp() - tComfy;
                                                                timing.DetectedFormat = nameof(MetaFormat.ComfyUI);
                                                            }
                                                        }
                                                    }
                                                }
                                                catch (Exception e)
                                                {
                                                    Logger.Log($"Error parsing Make tag as ComfyUI workflow: {e.Message}");
                                                }
                                            }
                                            break;

                                        case "Model":
                                            // The Model tag contains prompt data
                                            var modelDesc = tag.Description;
                                            if (!string.IsNullOrEmpty(modelDesc))
                                            {
                                                try
                                                {
                                                    // Check if it is JSON format
                                                    var trimmedModel = modelDesc.Trim();
                                                    if (trimmedModel.StartsWith("prompt:", StringComparison.Ordinal))
                                                    {
                                                        var modelData = trimmedModel.Substring("prompt:".Length).TrimStart();
                                                        if (modelData.StartsWith("{", StringComparison.Ordinal))
                                                        {
                                                            var tempParameters = ReadComfyUIParameters(modelData, parser, true, timing);

                                                            if (fileParameters == null)
                                                            {
                                                                fileParameters = tempParameters;
                                                            }
                                                            else
                                                            {
                                                                // If both workflow and prompt exist, the prompt information is merged.
                                                                if (tempParameters.Nodes != null)
                                                                {
                                                                    fileParameters.WorkflowId = tempParameters.WorkflowId;
                                                                    fileParameters.Workflow = tempParameters.Workflow;
                                                                    fileParameters.Nodes = tempParameters.Nodes;
                                                                }
                                                            }
                                                        }
                                                    }
                                                }
                                                catch (Exception e)
                                                {
                                                    Logger.Log($"Error parsing Model tag as ComfyUI prompt: {e.Message}");
                                                }
                                            }
                                            break;
                                    }
                                }
                            }
                            // Check User Comment in Exif SubIFD (supports the conventional A1111 format)
                            else if (directory.Name == "Exif SubIFD")
                            {
                                foreach (var tag in directory.Tags)
                                {
                                    if (tag.Name == "User Comment")
                                    {
                                        var ucDesc = tag.Description;
                                        if (ucDesc is not null && ucDesc.StartsWith("{\"prompt\":", StringComparison.Ordinal))
                                        {
                                            var tempParameters = ReadComfyUIParameters(ucDesc, parser, true, timing);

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
                                    }
                                }
                            }
                        }

                        // If ComfyUI metadata is not found, load the legacy A1111 parameters
                        if (fileParameters == null)
                        {
                            fileParameters = ReadAutomatic1111Parameters(file, directories);
                        }
                    }
                    catch (Exception e)
                    {
                        Logger.Log($"An error occurred while reading {file}: {e.Message}\r\n\r\n{e.StackTrace}");
                    }

                    if (timing != null)
                    {
                        long tagElapsed = (Stopwatch.GetTimestamp() - tTagStart) - (timing.ComfyParseTicks - comfyBefore);
                        if (tagElapsed > 0) timing.TagParseTicks += tagElapsed;
                        if (fileParameters != null && timing.DetectedFormat == "None") timing.DetectedFormat = nameof(MetaFormat.A1111);
                    }

                    break;
                }
        }

        // Nothing matched and we still don't have any metadata
        if (fileParameters == null)
        {
            long tTxt = timing != null ? Stopwatch.GetTimestamp() : 0;
            try
            {
                // Check if there is a .TXT metadata file (Automatic1111)
                var parameterFile = file.Replace(ext, ".txt", StringComparison.InvariantCultureIgnoreCase);

                if (File.Exists(parameterFile))
                {
                    var parameters = File.ReadAllText(parameterFile);
                    fileParameters = DetectAndReadMetaType(parameters);
                }
                else
                {
                    var currPath = Path.GetDirectoryName(parameterFile);
                    if (!string.IsNullOrEmpty(currPath))
                    {
                        var textFiles = GetDirectoryTextFileCache(currPath);

                        var matchingFile = textFiles.FirstOrDefault(t => Path.GetFileNameWithoutExtension(parameterFile).StartsWith(Path.GetFileNameWithoutExtension(t)));

                        if (matchingFile != null)
                        {
                            var parameters = File.ReadAllText(matchingFile);
                            fileParameters = DetectAndReadMetaType(parameters);
                        }
                    }
                }

            }
            catch (Exception e)
            {
                Logger.Log($"An error occurred while reading {file}: {e.Message}\r\n\r\n{e.StackTrace}");
            }
            if (timing != null)
            {
                timing.TxtFallbackTicks += Stopwatch.GetTimestamp() - tTxt;
                if (fileParameters != null) timing.DetectedFormat = "TxtFallback";
            }
        }

        byte[]? fullPngBytes = null;

        // Try to read from Stealth Alpha channel if PNG
        if (fileParameters == null && fileType == FileType.PNG)
        {
            if (streamLength > 0 && streamLength <= 256 * 1024 * 1024)
            {
                long tReadPng = timing != null ? Stopwatch.GetTimestamp() : 0;
                fullPngBytes = GC.AllocateUninitializedArray<byte>((int)streamLength);
                fileStream.Seek(0, SeekOrigin.Begin);
                fileStream.ReadExactly(fullPngBytes);
                if (timing != null) timing.FileReadAndHashTicks += Stopwatch.GetTimestamp() - tReadPng;

                long tStealth = timing != null ? Stopwatch.GetTimestamp() : 0;
                if (timing != null) timing.StealthPngInvoked = true;
                using var stealthMs = new MemoryStream(fullPngBytes, writable: false);
                var metadata = StealthPng.Read(stealthMs);
                if (!string.IsNullOrWhiteSpace(metadata))
                {
                    fileParameters = ReadA111Parameters(metadata);
                }
                if (timing != null)
                {
                    timing.StealthPngTicks += Stopwatch.GetTimestamp() - tStealth;
                    if (fileParameters != null) timing.DetectedFormat = "StealthPng";
                }
            }
            else
            {
                long tStealth = timing != null ? Stopwatch.GetTimestamp() : 0;
                if (timing != null) timing.StealthPngInvoked = true;
                fileStream.Seek(0, SeekOrigin.Begin);
                var metadata = StealthPng.Read(fileStream);
                if (!string.IsNullOrWhiteSpace(metadata))
                {
                    fileParameters = ReadA111Parameters(metadata);
                }
                if (timing != null)
                {
                    timing.StealthPngTicks += Stopwatch.GetTimestamp() - tStealth;
                    if (fileParameters != null) timing.DetectedFormat = "StealthPng";
                }
            }
        }

        if (fileParameters == null)
        {
            fileParameters = new FileParameters();
            fileParameters.NoMetadata = true;

            long tHash = timing != null ? Stopwatch.GetTimestamp() : 0;
            if (fullPngBytes != null)
            {
                fileParameters.Hash = Hashing.CalculateXxHash128(fullPngBytes);
            }
            else
            {
                fileStream.Seek(0, SeekOrigin.Begin);
                fileParameters.Hash = Hashing.CalculateXxHash128(fileStream);
            }
            if (timing != null) timing.FileReadAndHashTicks += Stopwatch.GetTimestamp() - tHash;
        }

        if (headerWidth > 0 && headerHeight > 0)
        {
            fileParameters.Width = headerWidth;
            fileParameters.Height = headerHeight;
        }
        else
        {
            if (imageType == ImageType.Image)
            {
                long tImgSize = timing != null ? Stopwatch.GetTimestamp() : 0;
                if (timing != null) timing.ImageSizeInvoked = true;
                int width, height;
                if (fullPngBytes != null)
                {
                    using var sizeMs = new MemoryStream(fullPngBytes, writable: false);
                    (width, height) = GetImageSize(sizeMs);
                }
                else
                {
                    fileStream.Seek(0, SeekOrigin.Begin);
                    (width, height) = GetImageSize(fileStream);
                }
                if (timing != null)
                {
                    timing.ImageSizeTicks += Stopwatch.GetTimestamp() - tImgSize;
                }

                fileParameters.Width = width;
                fileParameters.Height = height;
            }
        }

        fileParameters.Type = imageType;
        fileParameters.FileSize = streamLength;

        return fileParameters;
    }


    public static (int width, int height) GetImageSize(Stream stream)
    {
        using var skStream = new SKManagedStream(stream, false);
        using var codec = SKCodec.Create(skStream);
        if (codec == null)
        {
            return (0, 0);
        }

        return (codec.Info.Width, codec.Info.Height);
    }

    private static bool HasExtractedMetadata(FileParameters? fp)
    {
        if (fp == null) return false;
        return !string.IsNullOrWhiteSpace(fp.Prompt)
               || !string.IsNullOrWhiteSpace(fp.Workflow)
               || (fp.Nodes is { Count: > 0 })
               || !string.IsNullOrWhiteSpace(fp.OtherParameters);
    }

    private static FileParameters? ParseVideoMetadataText(string rawText, ComfyUIParser parser, MetadataReadTiming? timing = null)
    {
        var trimmed = rawText.Trim();
        if (string.IsNullOrEmpty(trimmed)) return null;

        if (trimmed.StartsWith("{"))
        {
            if (trimmed.Contains("sui_image_params", StringComparison.Ordinal))
            {
                try
                {
                    return ReadStableSwarmParameters($"parameters: {trimmed}");
                }
                catch { }
            }

            var comfy = ReadComfyUIParameters(trimmed, parser, true, timing);
            if (comfy.Nodes is { Count: > 0 } || !string.IsNullOrWhiteSpace(comfy.Workflow))
            {
                return comfy;
            }
        }

        if (trimmed.StartsWith("parameters:", StringComparison.OrdinalIgnoreCase))
        {
            return ReadA111Parameters(trimmed);
        }

        if (trimmed.StartsWith("prompt:", StringComparison.OrdinalIgnoreCase))
        {
            var payload = trimmed.Substring("prompt:".Length).Trim();
            if (payload.StartsWith("{"))
            {
                return ReadComfyUIParameters(payload, parser, true, timing);
            }
        }

        if (trimmed.Contains("Steps:", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains("Negative prompt:", StringComparison.OrdinalIgnoreCase)
            || IsStableDiffusion(trimmed))
        {
            return DetectAndReadMetaType(trimmed);
        }

        return new FileParameters
        {
            OtherParameters = trimmed
        };
    }

    private static void TryEnrichVideoMetadataWithFfprobe(
        string file,
        ComfyUIParser parser,
        ref FileParameters? fileParameters,
        ref int headerWidth,
        ref int headerHeight,
        MetadataReadTiming? timing = null)
    {
        if (HasExtractedMetadata(fileParameters) && headerWidth > 0 && headerHeight > 0)
        {
            return;
        }

        long tFfprobe = timing != null ? Stopwatch.GetTimestamp() : 0;
        long comfyBefore = timing?.ComfyParseTicks ?? 0;
        if (timing != null) timing.FfprobeInvoked = true;

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "ffprobe",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("-v");
            psi.ArgumentList.Add("quiet");
            psi.ArgumentList.Add("-print_format");
            psi.ArgumentList.Add("json");
            psi.ArgumentList.Add("-show_format");
            psi.ArgumentList.Add("-show_streams");
            psi.ArgumentList.Add(file);

            using var proc = Process.Start(psi);
            if (proc == null) return;

            var stdout = proc.StandardOutput.ReadToEnd();
            if (!proc.WaitForExit(10000))
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                return;
            }

            if (proc.ExitCode != 0 || string.IsNullOrWhiteSpace(stdout)) return;

            using var doc = JsonDocument.Parse(stdout);
            var root = doc.RootElement;

            var tags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            if (root.TryGetProperty("streams", out var streams) && streams.ValueKind == JsonValueKind.Array)
            {
                foreach (var s in streams.EnumerateArray())
                {
                    if (headerWidth == 0 || headerHeight == 0)
                    {
                        if (s.TryGetProperty("codec_type", out var ct) && ct.GetString() == "video")
                        {
                            if (s.TryGetProperty("width", out var w) && w.TryGetInt32(out var wi) && wi > 0)
                                headerWidth = wi;
                            if (s.TryGetProperty("height", out var h) && h.TryGetInt32(out var hi) && hi > 0)
                                headerHeight = hi;
                        }
                    }

                    if (s.TryGetProperty("tags", out var sTags) && sTags.ValueKind == JsonValueKind.Object)
                    {
                        foreach (var prop in sTags.EnumerateObject())
                        {
                            if (prop.Value.ValueKind == JsonValueKind.String)
                            {
                                var val = prop.Value.GetString();
                                if (!string.IsNullOrWhiteSpace(val))
                                    tags.TryAdd(prop.Name, val);
                            }
                        }
                    }
                }
            }

            if (root.TryGetProperty("format", out var format) &&
                format.TryGetProperty("tags", out var fTags) &&
                fTags.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in fTags.EnumerateObject())
                {
                    if (prop.Value.ValueKind == JsonValueKind.String)
                    {
                        var val = prop.Value.GetString();
                        if (!string.IsNullOrWhiteSpace(val))
                            tags[prop.Name] = val;
                    }
                }
            }

            if (HasExtractedMetadata(fileParameters)) return;

            // Priority order: prompt -> comment -> description -> parameters -> workflow
            foreach (var key in new[] { "prompt", "comment", "description", "parameters", "workflow" })
            {
                if (tags.TryGetValue(key, out var raw) && !string.IsNullOrWhiteSpace(raw))
                {
                    var parsed = ParseVideoMetadataText(raw, parser, timing);
                    if (HasExtractedMetadata(parsed))
                    {
                        fileParameters = parsed;
                        break;
                    }
                }
            }

            // If prompt was parsed separately and workflow tag also exists, keep workflow if missing
            if (fileParameters != null && string.IsNullOrWhiteSpace(fileParameters.Workflow) &&
                tags.TryGetValue("workflow", out var wf) && !string.IsNullOrWhiteSpace(wf))
            {
                fileParameters.Workflow = wf;
            }

            // Fallback: if any non-standard tag contains JSON or meaningful metadata, expose it
            if (!HasExtractedMetadata(fileParameters))
            {
                var ignored = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                {
                    "major_brand", "minor_version", "compatible_brands", "encoder",
                    "creation_time", "language", "handler_name", "vendor_id", "title"
                };

                var extraLines = tags
                    .Where(kv => !ignored.Contains(kv.Key))
                    .Select(kv => $"{kv.Key}: {kv.Value}")
                    .ToList();

                if (extraLines.Count > 0)
                {
                    fileParameters = new FileParameters
                    {
                        OtherParameters = string.Join(Environment.NewLine, extraLines)
                    };
                }
            }
        }
        catch (Exception ex)
        {
            Logger.Log($"ffprobe metadata fallback failed for {file}: {ex.Message}");
        }
        finally
        {
            if (timing != null)
            {
                long elapsed = (Stopwatch.GetTimestamp() - tFfprobe) - (timing.ComfyParseTicks - comfyBefore);
                if (elapsed > 0) timing.FfprobeTicks += elapsed;
            }
        }
    }

    private static FileParameters DetectAndReadMetaType(string parameters)
    {
        if (IsStableDiffusion(parameters))
        {
            return ReadStableDiffusionParameters(parameters);
        }
        else
        {
            return ReadA111Parameters(parameters);
        }
    }

    private static bool IsStableDiffusion(string metadata)
    {
        return metadata.Contains("\nWidth:") && metadata.Contains("\nHeight:") && metadata.Contains("\nSeed:");
    }

    internal static FileParameters ReadInvokeAIParameters(string file, string description)
    {
        var command = description.Substring("Dream: ".Length);

        var fp = new FileParameters();

        fp.WorkflowId = command.GetHashCode().ToString("X");
        fp.Workflow = command;

        var start = command.IndexOf("\"");
        var end = command.IndexOf("\"", start + 1);
        fp.Prompt = command.Substring(start + 1, end - start - 1);
        var others = command.Substring(end + 1);
        var args = others.Split(new char[] { ' ' });
        for (var index = 0; index < args.Length; index++)
        {
            var arg = args[index];
            switch (arg)
            {
                case "-s":
                    fp.Steps = int.Parse(args[index + 1], CultureInfo.InvariantCulture);
                    index++;
                    break;
                case "-S":
                    fp.Seed = long.Parse(args[index + 1], CultureInfo.InvariantCulture);
                    index++;
                    break;
                case "-W":
                    fp.Width = int.Parse(args[index + 1], CultureInfo.InvariantCulture);
                    index++;
                    break;
                case "-H":
                    fp.Height = int.Parse(args[index + 1], CultureInfo.InvariantCulture);
                    index++;
                    break;
                case "-C":
                    fp.CFGScale = decimal.Parse(args[index + 1], CultureInfo.InvariantCulture);
                    index++;
                    break;
                case "-A":
                    fp.Sampler = args[index + 1];
                    index++;
                    break;
            }
        }

        fp.OtherParameters = $"Steps: {fp.Steps} Sampler: {fp.Sampler} CFG Scale: {fp.CFGScale} Size: {fp.Width}x{fp.Height}";

        return fp;
    }



    internal static FileParameters ReadEasyDiffusionParametersFromTags(List<(string Key, string Value)> tags)
    {
        var fp = new FileParameters();
        var workflowBuilder = new StringBuilder();

        string? FindTagValue(string key)
        {
            for (int i = 0; i < tags.Count; i++)
            {
                if (string.Equals(tags[i].Key, key, StringComparison.Ordinal))
                {
                    workflowBuilder.AppendLine($"{key}: {tags[i].Value}");
                    return tags[i].Value;
                }
            }
            return null;
        }

        decimal GetDecimalTag(string key)
        {
            var value = FindTagValue(key);
            return value != null && decimal.TryParse(value, NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0m;
        }

        long GetLongTag(string key)
        {
            var value = FindTagValue(key);
            return value != null && long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0;
        }

        int GetIntTag(string key)
        {
            var value = FindTagValue(key);
            return value != null && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0;
        }

        fp.Prompt = FindTagValue("prompt");
        fp.NegativePrompt = FindTagValue("negative_prompt");
        fp.Width = GetIntTag("width");
        fp.Height = GetIntTag("height");
        fp.Steps = GetIntTag("num_inference_steps");
        fp.CFGScale = GetDecimalTag("guidance_scale");
        fp.Seed = GetLongTag("seed");
        fp.Sampler = FindTagValue("sampler_name");
        fp.Model = FindTagValue("use_stable_diffusion_model");

        fp.OtherParameters = $"Steps: {fp.Steps} Sampler: {fp.Sampler} CFG Scale: {fp.CFGScale} Seed: {fp.Seed} Size: {fp.Width}x{fp.Height}";

        var workflow = workflowBuilder.ToString();
        fp.WorkflowId = workflow.GetHashCode().ToString("X");
        fp.Workflow = workflow;

        return fp;
    }

    private static FileParameters ReadEasyDiffusionParameters(string file, IEnumerable<Directory> directories)
    {
        var fp = new FileParameters();

        var workflowBuilder = new StringBuilder();

        string? GetTag(string key)
        {
            if (TryFindTagWithPrefix(directories, "PNG-tEXt", "Textual Data", $"{key}: ", out var description, out var value))
            {
                workflowBuilder.AppendLine(description);
                return value;
            }

            return null;
        }

        decimal GetDecimalTag(string key)
        {
            if (TryFindTagWithPrefix(directories, "PNG-tEXt", "Textual Data", $"{key}: ", out var description, out var value))
            {
                workflowBuilder.AppendLine(description);
                return decimal.TryParse(value, NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0m;
            }

            return 0m;
        }

        long GetLongTag(string key)
        {
            if (TryFindTagWithPrefix(directories, "PNG-tEXt", "Textual Data", $"{key}: ", out var description, out var value))
            {
                workflowBuilder.AppendLine(description);
                return long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0;
            }

            return 0;
        }

        int GetIntTag(string key)
        {
            if (TryFindTagWithPrefix(directories, "PNG-tEXt", "Textual Data", $"{key}: ", out var description, out var value))
            {
                workflowBuilder.AppendLine(description);
                return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0;
            }

            return 0;
        }

        fp.Prompt = GetTag("prompt");
        fp.NegativePrompt = GetTag("negative_prompt");
        fp.Width = GetIntTag("width");
        fp.Height = GetIntTag("height");
        fp.Steps = GetIntTag("num_inference_steps");
        fp.CFGScale = GetDecimalTag("guidance_scale");
        fp.Seed = GetLongTag("seed");
        fp.Sampler = GetTag("sampler_name");
        fp.Model = GetTag("use_stable_diffusion_model");


        fp.OtherParameters = $"Steps: {fp.Steps} Sampler: {fp.Sampler} CFG Scale: {fp.CFGScale} Seed: {fp.Seed} Size: {fp.Width}x{fp.Height}";

        var workflow = workflowBuilder.ToString();

        fp.WorkflowId = workflow.GetHashCode().ToString("X");
        fp.Workflow = workflow;

        //    return fp;

        return fp;
    }

    /// <summary>
    /// Generate a hash of the property names 
    /// </summary>
    /// <param name="node"></param>
    /// <returns></returns>
    private static int GetHashCode(JsonElement node)
    {
        int result = 0;
        if (node.ValueKind == JsonValueKind.Array)
        {
            foreach (var element in node.EnumerateArray())
            {
                if (element.ValueKind == JsonValueKind.Object)
                {
                    result = (result * 397) ^ GetHashCode(element);
                }
            }
        }
        else if (node.ValueKind == JsonValueKind.Object)
        {
            unchecked
            {
                foreach (var property in node.EnumerateObject())
                {
                    var hash = property.Name.GetHashCode();
                    result = (result * 397) ^ hash;
                    result = (result * 397) ^ GetHashCode(property.Value);
                }
                return result;
            }
        }
        return 0;
    }



    internal static FileParameters ReadComfyUIParameters(string description, ComfyUIParser parser, bool isProperJson = false, MetadataReadTiming? timing = null)
    {
        long tStart = timing != null ? Stopwatch.GetTimestamp() : 0;
        var fp = new FileParameters();

        try
        {
            if (!isProperJson)
            {
                var json = description.Substring("prompt: ".Length);

                // fix for errant nodes
                if (json.Contains("NaN", StringComparison.Ordinal))
                {
                    json = json.Replace("NaN", "null", StringComparison.Ordinal);
                }

                fp.Workflow = json;

                var root = JsonDocument.Parse(json);
                fp.WorkflowId = GetHashCode(root.RootElement).ToString("X");

                var pnodes = parser.Parse(fp.WorkflowId, fp.Workflow);

                fp.Nodes = pnodes;
            }
            else
            {
                var json = description.Contains("NaN", StringComparison.Ordinal)
                    ? description.Replace("NaN", "null", StringComparison.Ordinal)
                    : description;
                fp.Workflow = json;

                var root = JsonDocument.Parse(json);
                fp.WorkflowId = GetHashCode(root.RootElement).ToString("X");

                var pnodes = parser.Parse(fp.WorkflowId, fp.Workflow);

                fp.Nodes = pnodes;
            }

            if (timing != null)
            {
                timing.DetectedFormat = nameof(MetaFormat.ComfyUI);
            }

            return fp;
        }
        catch (Exception ex)
        {
            Logger.Log($"ComfyUI metadata parse error: {ex.Message}");
            return fp;
        }
        finally
        {
            if (timing != null)
            {
                timing.ComfyParseTicks += Stopwatch.GetTimestamp() - tStart;
            }
        }
    }

    internal static FileParameters ReadInvokeAIParametersNew(string file, string description)
    {
        var json = description.Substring("sd-metadata: ".Length);

        var fp = new FileParameters();
        fp.WorkflowId = json.GetHashCode().ToString("X");
        fp.Workflow = json;

        var root = JsonDocument.Parse(json);
        var image = root.RootElement.GetProperty("image");
        var prompt = image.GetProperty("prompt");
        if (prompt.ValueKind == JsonValueKind.Array)
        {
            var promptArrayEnumerator = prompt.EnumerateArray();
            promptArrayEnumerator.MoveNext();
            var promptObject = promptArrayEnumerator.Current;
            fp.Prompt = promptObject.GetProperty("prompt").GetString();
            fp.PromptStrength = promptObject.GetProperty("weight").GetDecimal();
        }
        else if (prompt.ValueKind == JsonValueKind.String)
        {
            fp.Prompt = prompt.GetString();
        }

        fp.ModelHash = root.RootElement.GetProperty("model_hash").GetString();
        fp.Steps = image.GetProperty("steps").GetInt32();
        fp.CFGScale = image.GetProperty("cfg_scale").GetDecimal();
        fp.Height = image.GetProperty("height").GetInt32();
        fp.Width = image.GetProperty("width").GetInt32();
        fp.Seed = image.GetProperty("seed").GetInt64();
        fp.Sampler = image.GetProperty("sampler").GetString();

        fp.OtherParameters = $"Steps: {fp.Steps} Sampler: {fp.Sampler} CFG Scale: {fp.CFGScale} Seed: {fp.Seed} Size: {fp.Width}x{fp.Height}";

        return fp;
    }

    internal static FileParameters ReadInvokeAIParameters2(string file, string description)
    {
        var json = description.Substring("invokeai_metadata: ".Length);

        var fp = new FileParameters();
        fp.WorkflowId = json.GetHashCode().ToString("X");
        fp.Workflow = json;

        var root = JsonDocument.Parse(json);
        var image = root.RootElement;

        fp.Prompt = image.GetProperty("positive_prompt").GetString();
        fp.NegativePrompt = image.GetProperty("negative_prompt").GetString();
        fp.Steps = image.GetProperty("steps").GetInt32();
        fp.CFGScale = image.GetProperty("cfg_scale").GetDecimal();
        fp.Height = image.GetProperty("height").GetInt32();
        fp.Width = image.GetProperty("width").GetInt32();
        fp.Seed = image.GetProperty("seed").GetInt64();
        fp.Sampler = image.GetProperty("scheduler").GetString();

        fp.OtherParameters = $"Steps: {fp.Steps} Sampler: {fp.Sampler} CFG Scale: {fp.CFGScale} Seed: {fp.Seed} Size: {fp.Width}x{fp.Height}";

        return fp;
    }


    private static readonly Regex NovelAiHashRegex = new("[0-9A-F]{8}", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    internal static FileParameters ReadNovelAIParametersFromTags(string file, List<(string Key, string Value)> tags, int headerWidth, int headerHeight)
    {
        var fileParameters = new FileParameters
        {
            Path = file,
            Width = headerWidth,
            Height = headerHeight
        };

        var workflowBuilder = new StringBuilder();
        string? descriptionValue = null;
        string? sourceValue = null;
        string? commentValue = null;

        for (int i = 0; i < tags.Count; i++)
        {
            var (key, val) = tags[i];
            if (descriptionValue == null && string.Equals(key, "Description", StringComparison.Ordinal))
            {
                descriptionValue = val;
            }
            else if (sourceValue == null && string.Equals(key, "Source", StringComparison.Ordinal))
            {
                sourceValue = val;
            }
            else if (commentValue == null && string.Equals(key, "Comment", StringComparison.Ordinal))
            {
                commentValue = val;
            }
        }

        if (descriptionValue != null)
        {
            workflowBuilder.AppendLine($"Description: {descriptionValue}");
            fileParameters.Prompt = descriptionValue.TrimStart();
        }

        if (sourceValue != null)
        {
            var match = NovelAiHashRegex.Match(sourceValue);
            if (match.Success)
            {
                workflowBuilder.AppendLine($"Source: {sourceValue}");
                fileParameters.ModelHash = match.Groups[0].Value;
            }
        }

        var propList = new List<string>();

        if (commentValue != null)
        {
            workflowBuilder.AppendLine($"Comment: {commentValue}");

            var json = JsonDocument.Parse(commentValue.TrimStart());

            fileParameters.Steps = json.RootElement.GetProperty("steps").GetInt32();
            fileParameters.Sampler = json.RootElement.GetProperty("sampler").GetString();
            fileParameters.Seed = json.RootElement.GetProperty("seed").GetInt64();
            fileParameters.CFGScale = json.RootElement.GetProperty("scale").GetDecimal();

            foreach (var property in json.RootElement.EnumerateObject())
            {
                if (property.Name != "uc" && property.Name != "prompt")
                {
                    propList.Add($"{property.Name}: {property.Value.ToString()}");
                }
            }

            fileParameters.NegativePrompt = json.RootElement.GetProperty("uc").GetString();
        }

        propList.Add($"model hash: {fileParameters.ModelHash}");
        fileParameters.OtherParameters = string.Join(", ", propList);

        var workflow = workflowBuilder.ToString();
        fileParameters.WorkflowId = workflow.GetHashCode().ToString("X");
        fileParameters.Workflow = workflow;

        return fileParameters;
    }

    private static FileParameters ReadNovelAIParameters(string file, IEnumerable<Directory> directories)
    {
        var fileParameters = new FileParameters();

        fileParameters.Path = file;

        var workflowBuilder = new StringBuilder();

        if (TryFindTagWithPrefix(directories, "PNG-tEXt", "Textual Data", "Description:", out var descriptionTag, out var descriptionValue))
        {
            workflowBuilder.AppendLine(descriptionTag);
            fileParameters.Prompt = descriptionValue.TrimStart();
        }

        if (TryFindTagWithPrefix(directories, "PNG-tEXt", "Textual Data", "Source:", out var sourceTag, out var sourceValue))
        {
            var match = NovelAiHashRegex.Match(sourceValue);
            if (match.Success)
            {
                workflowBuilder.AppendLine(sourceTag);
                fileParameters.ModelHash = match.Groups[0].Value;
            }
        }

        var propList = new List<string>();


        if (TryFindTagWithPrefix(directories, "PNG-tEXt", "Textual Data", "Comment:", out var commentTag, out var commentValue))
        {
            workflowBuilder.AppendLine(commentTag);

            var json = JsonDocument.Parse(commentValue.TrimStart());

            fileParameters.Steps = json.RootElement.GetProperty("steps").GetInt32();
            fileParameters.Sampler = json.RootElement.GetProperty("sampler").GetString();
            fileParameters.Seed = json.RootElement.GetProperty("seed").GetInt64();
            fileParameters.CFGScale = json.RootElement.GetProperty("scale").GetDecimal();

            var properties = json.RootElement.EnumerateObject();

            foreach (var property in properties)
            {
                if (property.Name != "uc" && property.Name != "prompt")
                {
                    propList.Add($"{property.Name}: {property.Value.ToString()}");
                }
            }


            fileParameters.NegativePrompt = json.RootElement.GetProperty("uc").GetString();
        }

        propList.Add($"model hash: {fileParameters.ModelHash}");

        fileParameters.OtherParameters = string.Join(", ", propList);

        var pngIHDR = directories.FirstOrDefault(d => d.Name == "PNG-IHDR");

        if (pngIHDR != null)
        {
            foreach (var ptag in pngIHDR.Tags)
            {
                switch (ptag.Name)
                {
                    case "Image Width":
                        if (TryParsePositiveInt(ptag.Description, out var width))
                        {
                            fileParameters.Width = width;
                        }
                        break;
                    case "Image Height":
                        if (TryParsePositiveInt(ptag.Description, out var height))
                        {
                            fileParameters.Height = height;
                        }
                        break;
                }
            }
        }


        var workflow = workflowBuilder.ToString();
        fileParameters.WorkflowId = workflow.GetHashCode().ToString("X");
        fileParameters.Workflow = workflow;


        return fileParameters;
    }

    private static FileParameters ReadStableDiffusionParameters(string data)
    {
        var fileParameters = new FileParameters();

        fileParameters.WorkflowId = data.GetHashCode().ToString("X");
        fileParameters.Workflow = data;

        var parts = data.Split(new[] { '\n' });

        const string negativePromptKey = "Negative prompt: ";
        const string modelKey = "Stable Diffusion model: ";
        const string widthKey = "Width: ";

        fileParameters.Parameters = data;

        var state = 0;

        fileParameters.Prompt = "";
        fileParameters.NegativePrompt = "";

        string otherParam = "";

        foreach (var part in parts)
        {
            var isNegativePrompt = part.StartsWith(negativePromptKey, StringComparison.InvariantCultureIgnoreCase);
            var isModel = part.StartsWith(modelKey, StringComparison.InvariantCultureIgnoreCase);
            var isWidth = part.StartsWith(widthKey, StringComparison.InvariantCultureIgnoreCase);

            if (isWidth)
            {
                state = 1;
            }
            else if (isNegativePrompt)
            {
                state = 2;
            }
            else if (isModel)
            {
                state = 3;
            }

            switch (state)
            {
                case 0:
                    fileParameters.Prompt += part + "\n";
                    break;
                case 2:
                    if (isNegativePrompt)
                    {
                        fileParameters.NegativePrompt += part.Substring(negativePromptKey.Length);
                    }
                    else
                    {
                        fileParameters.NegativePrompt += part + "\n";
                    }
                    break;
                case 1:


                    var subParts = part.Split(new[] { ',' });
                    foreach (var keyValue in subParts)
                    {
                        var kvp = keyValue.Split(new[] { ':' });
                        switch (kvp[0].Trim())
                        {
                            case "Steps":
                                fileParameters.Steps = int.Parse(kvp[1].Trim(), CultureInfo.InvariantCulture);
                                break;
                            case "Sampler":
                                fileParameters.Sampler = kvp[1].Trim();
                                break;
                            case "Guidance Scale":
                                fileParameters.CFGScale = decimal.Parse(kvp[1].Trim(), CultureInfo.InvariantCulture);
                                break;
                            case "Seed":
                                fileParameters.Seed = long.Parse(kvp[1].Trim(), CultureInfo.InvariantCulture);
                                break;
                            case "Width":
                                fileParameters.Width = int.Parse(kvp[1].Trim(), CultureInfo.InvariantCulture);
                                break;
                            case "Height":
                                fileParameters.Height = int.Parse(kvp[1].Trim(), CultureInfo.InvariantCulture);
                                break;
                            case "Prompt Strength":
                                fileParameters.PromptStrength = decimal.Parse(kvp[1].Trim(), CultureInfo.InvariantCulture);
                                break;
                                //case "Model hash":
                                //    fileParameters.ModelHash = kvp[1].Trim();
                                //    break;
                                //case "Batch size":
                                //    fileParameters.BatchSize = int.Parse(kvp[1].Trim());
                                //    break;
                                //case "Hypernet":
                                //    fileParameters.HyperNetwork = kvp[1].Trim();
                                //    break;
                                //case "Hypernet strength":
                                //    fileParameters.HyperNetworkStrength = decimal.Parse(kvp[1].Trim());
                                //    break;
                                //case "aesthetic_score":
                                //    fileParameters.AestheticScore = decimal.Parse(kvp[1].Trim());
                                //    break;
                        }
                    }

                    otherParam += part + "\n";

                    break;
                case 3:
                    otherParam += part + "\n";
                    break;
            }

        }

        fileParameters.OtherParameters = otherParam;

        return fileParameters;
    }

    internal static FileParameters ReadFooocusMREParameters(string data)
    {
        var fp = new FileParameters();
        var json = data.Substring("Comment: ".Length);
        var root = JsonDocument.Parse(json);

        fp.WorkflowId = json.GetHashCode().ToString("X");
        fp.Workflow = json;

        fp.Prompt = root.RootElement.GetProperty("prompt").GetString();

        string real_prompt;

        try
        {
            var real_prompt_array = root.RootElement.GetProperty("real_prompt").EnumerateArray();
            real_prompt = string.Join(", ", real_prompt_array);

            if (!string.IsNullOrEmpty(real_prompt))
            {
                if (!string.IsNullOrEmpty(fp.Prompt))
                    fp.Prompt += ", ";

                fp.Prompt += real_prompt;
            }
        }
        catch
        {
            // Ignore real_prompt if it fails
        }

        fp.NegativePrompt = root.RootElement.GetProperty("negative_prompt").GetString();

        string real_negative_prompt;

        try
        {
            var real_negative_prompt_array = root.RootElement.GetProperty("real_negative_prompt").EnumerateArray();
            real_negative_prompt = string.Join(", ", real_negative_prompt_array);

            if (!string.IsNullOrEmpty(real_negative_prompt))
            {
                if (!string.IsNullOrEmpty(fp.NegativePrompt))
                    fp.NegativePrompt += ", ";

                fp.NegativePrompt += real_negative_prompt;
            }
        }
        catch
        {
            // Ignore real_negative_prompt if it fails
        }

        fp.PromptStrength = root.RootElement.GetProperty("positive_prompt_strength").GetDecimal();
        fp.Steps = root.RootElement.GetProperty("steps").GetInt32();
        fp.CFGScale = root.RootElement.GetProperty("cfg").GetDecimal();
        fp.Height = root.RootElement.GetProperty("height").GetInt32();
        fp.Width = root.RootElement.GetProperty("width").GetInt32();
        fp.Seed = root.RootElement.GetProperty("seed").GetInt64();
        fp.Sampler = root.RootElement.GetProperty("sampler").GetString();
        fp.Model = root.RootElement.GetProperty("base_model").GetString();

        fp.OtherParameters = $"Steps: {fp.Steps} Sampler: {fp.Sampler} CFG Scale: {fp.CFGScale} Size: {fp.Width}x{fp.Height}";

        return fp;
    }


    internal static FileParameters ReadStableSwarmParameters(string data)
    {
        if (data.StartsWith("parameters: "))
        {
            data = data.Substring("parameters: ".Length);
        }

        var json = JsonDocument.Parse(data);

        var fp = new FileParameters();
        fp.WorkflowId = data.GetHashCode().ToString("X");
        fp.Workflow = data;

        var root = json.RootElement;


        var suiRoot = root.GetProperty("sui_image_params");

        fp.Prompt = suiRoot.GetProperty("prompt").GetString();
        fp.NegativePrompt = suiRoot.GetProperty("negativeprompt").GetString();
        fp.Steps = suiRoot.GetProperty("steps").GetInt32();
        fp.CFGScale = suiRoot.GetProperty("cfgscale").GetDecimal();

        //var resolution = root.GetProperty("resolution").GetString();
        //resolution = resolution.Substring(1, resolution.Length - 2);
        //var parts = resolution.Split(new[] { ',' }, StringSplitOptions.TrimEntries);

        fp.Width = suiRoot.GetProperty("width").GetInt32();
        fp.Height = suiRoot.GetProperty("height").GetInt32();
        fp.Seed = suiRoot.GetProperty("seed").GetInt64();

        if (suiRoot.TryGetProperty("sampler", out var sampler))
        {
            fp.Sampler = sampler.GetString();
        }

        if (suiRoot.TryGetProperty("model", out var model))
        {
            fp.Model = model.GetString();
        }

        //fp.ModelHash = root.GetProperty("base_model_hash").GetString();
        fp.OtherParameters = $"Steps: {fp.Steps} Sampler: {fp.Sampler} CFG Scale: {fp.CFGScale} Seed: {fp.Seed} Size: {fp.Width}x{fp.Height}";

        return fp;
    }

    private static FileParameters ReadFooocusParameters(string data)
    {
        var fp = new FileParameters();

        fp.WorkflowId = data.GetHashCode().ToString("X");
        fp.Workflow = data;

        var json = JsonDocument.Parse(data);

        var root = json.RootElement;

        var fullPrompt = root.GetProperty("full_prompt").EnumerateArray().Select(x => x.GetString());
        var fullNegativePrompt = root.GetProperty("full_negative_prompt").EnumerateArray().Select(x => x.GetString());

        fp.Prompt = string.Join("\r\n", fullPrompt);
        fp.NegativePrompt = string.Join("\r\n", fullNegativePrompt);
        fp.Steps = root.GetProperty("steps").GetInt32();
        fp.CFGScale = root.GetProperty("guidance_scale").GetDecimal();

        var resolution = root.GetProperty("resolution").GetString();
        if (!string.IsNullOrEmpty(resolution) && resolution.Length >= 2)
        {
            resolution = resolution.Substring(1, resolution.Length - 2);
            var parts = resolution.Split(new[] { ',' }, StringSplitOptions.TrimEntries);

            if (parts.Length >= 2)
            {
                if (TryParsePositiveInt(parts[0], out var width)) fp.Width = width;
                if (TryParsePositiveInt(parts[1], out var height)) fp.Height = height;
            }
        }
        fp.Seed = root.GetProperty("seed").GetInt64();
        fp.Sampler = root.GetProperty("sampler").GetString();
        fp.Model = root.GetProperty("base_model").GetString();
        fp.ModelHash = root.GetProperty("base_model_hash").GetString();
        fp.OtherParameters = $"Steps: {fp.Steps} Sampler: {fp.Sampler} CFG Scale: {fp.CFGScale} Seed: {fp.Seed} Size: {fp.Width}x{fp.Height}";

        return fp;
    }

    internal static FileParameters ReadRuinedFooocusParameters(string data)
    {
        var parameters = data.Substring("parameters: ".Length);
        var json = JsonDocument.Parse(parameters);

        var root = json.RootElement;

        var fp = new FileParameters();


        if (root.TryGetProperty("software", out var softwareProperty))
        {
            fp.WorkflowId = parameters.GetHashCode().ToString("X");
            fp.Workflow = parameters;

            var software = softwareProperty.GetString();

            if (software == "RuinedFooocus")
            {
                fp.Prompt = root.GetProperty("Prompt").GetString();
                fp.NegativePrompt = root.GetProperty("Negative").GetString();
                fp.Steps = root.GetProperty("steps").GetInt32();
                fp.CFGScale = root.GetProperty("cfg").GetDecimal();
                fp.Width = root.GetProperty("width").GetInt32();
                fp.Height = root.GetProperty("height").GetInt32();
                fp.Seed = root.GetProperty("seed").GetInt64();
                fp.Sampler = root.GetProperty("sampler_name").GetString();
                fp.Model = root.GetProperty("base_model_name").GetString();
                fp.ModelHash = root.GetProperty("base_model_hash").GetString();
                fp.OtherParameters = $"Steps: {fp.Steps} Sampler: {fp.Sampler} CFG Scale: {fp.CFGScale} Seed: {fp.Seed} Size: {fp.Width}x{fp.Height}";
            }
        }
        else
        {
            fp = ReadFooocusParameters(data.Substring("parameters: ".Length));
        }



        return fp;
    }

    internal static FileParameters ReadA111Parameters(string data)
    {
        var fileParameters = new FileParameters();

        var parts = data.Split(new[] { '\n' });

        const string parametersKey = "parameters:";
        const string negativePromptKey = "Negative prompt:";
        const string stepsKey = "Steps:";

        fileParameters.WorkflowId = data.GetHashCode().ToString("X");
        fileParameters.Workflow = data;
        fileParameters.Parameters = data;

        var state = 0;

        fileParameters.Prompt = "";
        fileParameters.NegativePrompt = "";

        foreach (var part in parts)
        {
            var isNegativePrompt = part.StartsWith(negativePromptKey, StringComparison.InvariantCultureIgnoreCase);
            var isPromptStart = part.StartsWith(parametersKey, StringComparison.InvariantCultureIgnoreCase);
            var isOther = part.StartsWith(stepsKey, StringComparison.InvariantCultureIgnoreCase);

            if (isPromptStart)
            {
                state = 0;
            }
            else if (isNegativePrompt)
            {
                state = 1;
            }
            else if (isOther)
            {
                state = 2;
            }

            switch (state)
            {
                case 0:
                    if (isPromptStart)
                    {
                        fileParameters.Prompt += StripPrefix(part, parametersKey) + "\n";
                    }
                    else
                    {
                        fileParameters.Prompt += part + "\n";
                    }
                    break;
                case 1:
                    if (isNegativePrompt)
                    {
                        fileParameters.NegativePrompt += part.Substring(negativePromptKey.Length);
                    }
                    else
                    {
                        fileParameters.NegativePrompt += part + "\n";
                    }
                    break;
                case 2:

                    fileParameters.OtherParameters = part;

                    //var decimalFormatter = new DecimalFormatter();

                    var subParts = part.Split(new[] { ',' });
                    foreach (var keyValue in subParts)
                    {
                        var kvp = keyValue.Split(new[] { ':' });
                        try
                        {
                            switch (kvp[0].Trim())
                            {
                                case "Steps":
                                    fileParameters.Steps = int.Parse(kvp[1].Trim(), CultureInfo.InvariantCulture);
                                    break;
                                case "Sampler":
                                    fileParameters.Sampler = kvp[1].Trim();
                                    break;
                                case "CFG scale":
                                    fileParameters.CFGScale = decimal.Parse(kvp[1].Trim(), CultureInfo.InvariantCulture);
                                    break;
                                case "Seed":
                                    fileParameters.Seed = long.Parse(kvp[1].Trim(), CultureInfo.InvariantCulture);
                                    break;
                                case "Size":
                                    var size = kvp[1].Split(new[] { 'x' });
                                    fileParameters.Width = int.Parse(size[0].Trim(), CultureInfo.InvariantCulture);
                                    fileParameters.Height = int.Parse(size[1].Trim(), CultureInfo.InvariantCulture);
                                    break;
                                case "Model hash":
                                    fileParameters.ModelHash = kvp[1].Trim();
                                    break;
                                case "Model":
                                    fileParameters.Model = kvp[1].Trim();
                                    break;
                                case "Batch size":
                                    fileParameters.BatchSize = int.Parse(kvp[1].Trim(), CultureInfo.InvariantCulture);
                                    break;
                                case "Hypernet":
                                    fileParameters.HyperNetwork = kvp[1].Trim();
                                    break;
                                case "Hypernet strength":
                                    fileParameters.HyperNetworkStrength = decimal.Parse(kvp[1].Trim(), CultureInfo.InvariantCulture);
                                    break;
                                case "aesthetic_score":
                                case "Score":
                                    fileParameters.AestheticScore = decimal.Parse(kvp[1].Trim(), CultureInfo.InvariantCulture);
                                    break;
                            }
                        }
                        catch (Exception)
                        {

                        }

                    }

                    state = 3;

                    break;
            }

        }

        return fileParameters;
    }

    private static FileParameters? ReadAutomatic1111Parameters(string file, IEnumerable<Directory> directories)
    {
        FileParameters? fileParameters = null;

        var ext = Path.GetExtension(file).ToLower();

        //var parameters = directories.FirstOrDefault(d => d.Name == "PNG-tEXt")?.Tags
        //    .FirstOrDefault(t => t.Name == "Textual Data")?.Description;

        decimal aestheticScore = 0m;


        foreach (var directory in directories)
        {
            if (directory.Name == "PNG-tEXt")
            {
                foreach (var tag in directory.Tags)
                {
                    if (tag.Name == "Textual Data")
                    {
                        var desc = tag.Description;
                        if (desc is not null)
                        {
                            if (desc.StartsWith("parameters:", StringComparison.Ordinal))
                            {
                                fileParameters = ReadA111Parameters(desc);
                            }
                            else if (desc.StartsWith("Score:", StringComparison.Ordinal))
                            {
                                decimal.TryParse(desc[6..], NumberStyles.Any, CultureInfo.InvariantCulture, out aestheticScore);
                            }
                            else if (desc.StartsWith("aesthetic_score:", StringComparison.Ordinal))
                            {
                                decimal.TryParse(desc[16..], NumberStyles.Any, CultureInfo.InvariantCulture, out aestheticScore);
                            }
                        }
                    }
                }
            }
            else if (directory.Name == "PNG-iTXt")
            {
                foreach (var tag in directory.Tags)
                {
                    if (tag.Name == "Textual Data")
                    {
                        var desc = tag.Description;
                        if (desc is not null && desc.StartsWith("parameters:", StringComparison.Ordinal))
                        {
                            fileParameters = ReadA111Parameters(desc);
                        }
                    }
                }

            }
            else if (directory.Name == "Exif SubIFD")
            {
                foreach (var tag in directory.Tags)
                {
                    if (tag.Name == "User Comment")
                    {
                        var desc = tag.Description;
                        if (!string.IsNullOrEmpty(desc))
                        {
                            fileParameters = ReadA111Parameters(desc);
                        }
                    }
                }
            }

        }


        if (fileParameters == null)
        {
            var parameterFile = file.Replace(ext, ".txt", StringComparison.InvariantCultureIgnoreCase);

            if (File.Exists(parameterFile))
            {
                var parameters = File.ReadAllText(parameterFile);
                fileParameters = ReadA111Parameters(parameters);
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

        return fileParameters;
    }


    private static bool TryParsePositiveInt(string? value, out int result)
    {
        if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out result) && result > 0)
        {
            return true;
        }
        result = 0;
        return false;
    }

    private static string StripPrefix(string text, string prefix)
    {
        if (!text.StartsWith(prefix, StringComparison.InvariantCultureIgnoreCase))
        {
            return text;
        }
        var rest = text.Substring(prefix.Length);
        return rest.StartsWith(' ') ? rest.Substring(1) : rest;
    }

    private static bool TryFindTagWithPrefix(
        IEnumerable<Directory> directories,
        string directoryName,
        string tagName,
        string prefix,
        [NotNullWhen(true)] out string? description,
        out string value)
    {
        if (TryFindTag(directories, directoryName, tagName, t => t.Description is not null && t.Description.StartsWith(prefix), out var tag)
            && tag.Description is not null)
        {
            description = tag.Description;
            value = tag.Description.Substring(prefix.Length);
            return true;
        }
        description = null;
        value = string.Empty;
        return false;
    }

    private static bool TryFindTag(IEnumerable<Directory> directories, string directoryName, string tagName, Func<Tag, bool> matchTag, [NotNullWhen(true)] out Tag? foundTag)
    {
        foreach (var directory in directories)
        {
            if (directory.Name == directoryName)
            {
                foreach (var tag in directory.Tags)
                {
                    if (tag.Name == tagName)
                    {
                        if (matchTag(tag))
                        {
                            foundTag = tag;
                            return true;
                        }
                    }
                }
            }
        }
        foundTag = null;
        return false;
    }
}
