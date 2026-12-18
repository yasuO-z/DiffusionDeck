using System.Text;
using DiffusionDeck.Common;
using DiffusionDeck.Database;
using DiffusionDeck.Database.Models;
using DiffusionDeck.IO;
using ImageModel = DiffusionDeck.Database.Models.Image;

namespace DiffusionDeck.Web.Services;

public record FileTransferResult(
    int Succeeded,
    int Skipped,
    int Failed,
    bool DestinationInRoot,
    List<string> Errors);

public class FileTransferService
{
    private const int MaxQuickCopyFolders = 8;

    private readonly DataStore _dataStore;
    private readonly SettingsService _settingsService;
    private readonly ILogger<FileTransferService> _logger;

    public FileTransferService(
        DataStore dataStore,
        SettingsService settingsService,
        ILogger<FileTransferService> logger)
    {
        _dataStore = dataStore;
        _settingsService = settingsService;
        _logger = logger;
    }

    public static string FormatAllParameters(ImageModel image, FileParameters? fileParams)
    {
        var prompt = !string.IsNullOrWhiteSpace(fileParams?.Prompt) ? fileParams.Prompt.Trim() : (image.Prompt?.Trim() ?? string.Empty);
        var neg = !string.IsNullOrWhiteSpace(fileParams?.NegativePrompt) ? fileParams.NegativePrompt.Trim() : (image.NegativePrompt?.Trim() ?? string.Empty);
        var other = fileParams?.OtherParameters?.Trim();

        if (string.IsNullOrWhiteSpace(other))
        {
            var parts = new List<string>();
            var steps = fileParams is { Steps: > 0 } ? fileParams.Steps : image.Steps;
            var sampler = !string.IsNullOrWhiteSpace(fileParams?.Sampler) ? fileParams.Sampler : image.Sampler;
            var cfg = fileParams is { CFGScale: > 0 } ? fileParams.CFGScale : image.CFGScale;
            var seed = fileParams is { Seed: > 0 } ? fileParams.Seed : image.Seed;
            var width = fileParams is { Width: > 0 } ? fileParams.Width : image.Width;
            var height = fileParams is { Height: > 0 } ? fileParams.Height : image.Height;
            var hash = !string.IsNullOrWhiteSpace(fileParams?.ModelHash) ? fileParams.ModelHash : image.ModelHash;
            var model = !string.IsNullOrWhiteSpace(fileParams?.Model) ? fileParams.Model : image.Model;

            if (steps > 0) parts.Add($"Steps: {steps}");
            if (!string.IsNullOrWhiteSpace(sampler)) parts.Add($"Sampler: {sampler}");
            if (cfg > 0) parts.Add($"CFG scale: {cfg}");
            if (seed > 0) parts.Add($"Seed: {seed}");
            if (width > 0 && height > 0) parts.Add($"Size: {width}x{height}");
            if (!string.IsNullOrWhiteSpace(hash)) parts.Add($"Model hash: {hash}");
            if (!string.IsNullOrWhiteSpace(model)) parts.Add($"Model: {model}");

            other = string.Join(", ", parts);
        }

        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(prompt))
        {
            sb.AppendLine(prompt);
        }
        if (!string.IsNullOrWhiteSpace(neg))
        {
            sb.Append("Negative prompt: ");
            sb.AppendLine(neg);
        }
        if (!string.IsNullOrWhiteSpace(other))
        {
            sb.Append(other);
        }

        return sb.ToString().Trim();
    }

    public bool IsInsideRootFolder(string targetDirectory)
    {
        var normalizedTarget = NormalizePath(targetDirectory);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var sep = Path.DirectorySeparatorChar;

        foreach (var root in _dataStore.GetRootFolders())
        {
            if (string.IsNullOrWhiteSpace(root.Path)) continue;
            var normalizedRoot = NormalizePath(root.Path);
            if (normalizedTarget.Equals(normalizedRoot, comparison) ||
                normalizedTarget.StartsWith(normalizedRoot + sep, comparison))
            {
                return true;
            }
        }
        return false;
    }

    public void RememberQuickCopyFolder(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath)) return;
        var normalized = NormalizePath(folderPath);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        _settingsService.Update(s =>
        {
            s.QuickCopyFolders ??= new List<string>();
            s.QuickCopyFolders.RemoveAll(p => string.Equals(NormalizePath(p), normalized, comparison));
            s.QuickCopyFolders.Insert(0, normalized);
            if (s.QuickCopyFolders.Count > MaxQuickCopyFolders)
            {
                s.QuickCopyFolders = s.QuickCopyFolders.Take(MaxQuickCopyFolders).ToList();
            }
        });
    }

    public void RemoveQuickCopyFolder(string folderPath)
    {
        var normalized = NormalizePath(folderPath);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        _settingsService.Update(s =>
        {
            s.QuickCopyFolders?.RemoveAll(p => string.Equals(NormalizePath(p), normalized, comparison));
        });
    }

    public Task<FileTransferResult> CopyFilesToFolderAsync(IEnumerable<ImagePath> files, string destinationDir)
    {
        return Task.Run(() => CopyFilesInternal(files.ToList(), destinationDir));
    }

    public Task<FileTransferResult> MoveFilesToFolderAsync(IEnumerable<ImagePath> files, string destinationDir)
    {
        return Task.Run(() => MoveFilesInternal(files.ToList(), destinationDir));
    }

    private FileTransferResult CopyFilesInternal(List<ImagePath> files, string destinationDir)
    {
        var errors = new List<string>();
        int succeeded = 0, skipped = 0, failed = 0;

        var destFull = NormalizePath(Path.GetFullPath(destinationDir));
        Directory.CreateDirectory(destFull);
        var inRoot = IsInsideRootFolder(destFull);

        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        foreach (var file in files)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(file.Path) || !File.Exists(file.Path))
                {
                    failed++;
                    errors.Add($"Missing file: {file.Path}");
                    continue;
                }

                var srcDir = NormalizePath(Path.GetDirectoryName(file.Path) ?? string.Empty);
                var (destPath, destTxtPath) = ResolveUniqueDestination(file.Path, destFull, allowSameDirSuffix: srcDir.Equals(destFull, comparison));

                File.Copy(file.Path, destPath, overwrite: false);

                var srcTxt = Path.ChangeExtension(file.Path, ".txt");
                if (File.Exists(srcTxt) && !srcTxt.Equals(file.Path, comparison))
                {
                    File.Copy(srcTxt, destTxtPath, overwrite: false);
                }

                succeeded++;
            }
            catch (Exception ex)
            {
                failed++;
                errors.Add($"{Path.GetFileName(file.Path)}: {ex.Message}");
                _logger.LogWarning(ex, "QuickCopy failed for {Source} -> {Dest}", file.Path, destFull);
            }
        }

        if (succeeded > 0)
        {
            RememberQuickCopyFolder(destFull);
        }

        _logger.LogInformation("QuickCopy finished: {Succeeded} copied, {Skipped} skipped, {Failed} failed -> {Dest}",
            succeeded, skipped, failed, destFull);

        return new FileTransferResult(succeeded, skipped, failed, inRoot, errors);
    }

    private FileTransferResult MoveFilesInternal(List<ImagePath> files, string destinationDir)
    {
        var errors = new List<string>();
        int succeeded = 0, skipped = 0, failed = 0;

        var destFull = NormalizePath(Path.GetFullPath(destinationDir));
        Directory.CreateDirectory(destFull);
        var inRoot = IsInsideRootFolder(destFull);

        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var folderCache = _dataStore.GetFolders()
            .GroupBy(f => f.Path, OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First());

        var removedIds = new List<int>();
        using var conn = _dataStore.OpenConnection();

        foreach (var file in files)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(file.Path) || !File.Exists(file.Path))
                {
                    failed++;
                    errors.Add($"Missing file: {file.Path}");
                    continue;
                }

                var srcDir = NormalizePath(Path.GetDirectoryName(file.Path) ?? string.Empty);
                if (srcDir.Equals(destFull, comparison))
                {
                    skipped++;
                    continue;
                }

                var (destPath, destTxtPath) = ResolveUniqueDestination(file.Path, destFull, allowSameDirSuffix: false);

                MoveFileCrossDeviceSafe(file.Path, destPath);

                var srcTxt = Path.ChangeExtension(file.Path, ".txt");
                if (File.Exists(srcTxt) && !srcTxt.Equals(file.Path, comparison))
                {
                    MoveFileCrossDeviceSafe(srcTxt, destTxtPath);
                }

                if (inRoot)
                {
                    _dataStore.MoveImage(conn, file.Id, destPath, folderCache);
                }
                else
                {
                    removedIds.Add(file.Id);
                }

                succeeded++;
            }
            catch (Exception ex)
            {
                failed++;
                errors.Add($"{Path.GetFileName(file.Path)}: {ex.Message}");
                _logger.LogWarning(ex, "MoveFile failed for {Source} -> {Dest}", file.Path, destFull);
            }
        }

        if (removedIds.Count > 0)
        {
            _dataStore.RemoveImages(removedIds);
        }

        if (succeeded > 0)
        {
            RememberQuickCopyFolder(destFull);
        }

        _logger.LogInformation("MoveFiles finished: {Succeeded} moved, {Skipped} skipped, {Failed} failed (inRoot={InRoot}) -> {Dest}",
            succeeded, skipped, failed, inRoot, destFull);

        return new FileTransferResult(succeeded, skipped, failed, inRoot, errors);
    }

    private static void MoveFileCrossDeviceSafe(string source, string destination)
    {
        try
        {
            File.Move(source, destination);
        }
        catch (IOException)
        {
            // Fallback for cross-filesystem moves on Linux (EXDEV)
            File.Copy(source, destination, overwrite: false);
            File.Delete(source);
        }
    }

    private static (string DestPath, string DestTxtPath) ResolveUniqueDestination(string sourcePath, string destDir, bool allowSameDirSuffix)
    {
        var baseName = Path.GetFileNameWithoutExtension(sourcePath);
        var ext = Path.GetExtension(sourcePath);

        var candidateName = allowSameDirSuffix ? $"{baseName} (1){ext}" : $"{baseName}{ext}";
        var candidateTxt = allowSameDirSuffix ? $"{baseName} (1).txt" : $"{baseName}.txt";
        var destPath = Path.Combine(destDir, candidateName);
        var destTxtPath = Path.Combine(destDir, candidateTxt);

        int inc = allowSameDirSuffix ? 1 : 0;
        while (File.Exists(destPath))
        {
            inc++;
            destPath = Path.Combine(destDir, $"{baseName} ({inc}){ext}");
            destTxtPath = Path.Combine(destDir, $"{baseName} ({inc}).txt");
        }

        return (destPath, destTxtPath);
    }

    private static string NormalizePath(string path)
    {
        var sep = Path.DirectorySeparatorChar;
        var trimmed = path.TrimEnd(sep, Path.AltDirectorySeparatorChar);
        return string.IsNullOrEmpty(trimmed) ? sep.ToString() : trimmed;
    }
}
