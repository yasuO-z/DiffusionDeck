using System.Diagnostics;
using System.Text;
using DiffusionDeck.Common;

namespace DiffusionDeck.Web.Services;

public record QuickLocation(string Label, string Path);
public record DirectoryEntry(string Name, string FullPath, bool IsHidden);

public interface ILocalOsService
{
    string GetDefaultBrowseDirectory();
    IReadOnlyList<QuickLocation> GetQuickLocations();
    IReadOnlyList<DirectoryEntry> GetSubdirectories(string path, bool includeHidden);
    string? GetParentDirectory(string path);
    Task<(bool Success, string? Error)> MoveToTrashAsync(string path);
    Task<(bool Success, string? Error)> RevealInFileManagerAsync(string path);
}

public class LocalOsService : ILocalOsService
{
    private readonly ILogger<LocalOsService> _logger;

    public LocalOsService(ILogger<LocalOsService> logger)
    {
        _logger = logger;
    }

    public string GetDefaultBrowseDirectory()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(home) && Directory.Exists(home))
        {
            return home;
        }
        return OperatingSystem.IsWindows() ? "C:\\" : "/";
    }

    public IReadOnlyList<QuickLocation> GetQuickLocations()
    {
        var list = new List<QuickLocation>();
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(home) && Directory.Exists(home))
        {
            list.Add(new QuickLocation("Home", home));
            foreach (var sub in new[] { "Pictures", "Videos", "Downloads", "Desktop" })
            {
                var p = Path.Combine(home, sub);
                if (Directory.Exists(p))
                {
                    list.Add(new QuickLocation(sub, p));
                }
            }
        }

        if (OperatingSystem.IsWindows())
        {
            foreach (var drive in DriveInfo.GetDrives().Where(d => d.IsReady))
            {
                list.Add(new QuickLocation(drive.Name.TrimEnd('\\'), drive.RootDirectory.FullName));
            }
        }
        else
        {
            list.Add(new QuickLocation("/", "/"));
            foreach (var mount in new[] { "/mnt", "/media", Path.Combine("/run/media", Environment.UserName) })
            {
                if (Directory.Exists(mount))
                {
                    list.Add(new QuickLocation(Path.GetFileName(mount) is { Length: > 0 } n ? mount : mount, mount));
                }
            }
        }

        return list
            .GroupBy(x => x.Path, OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal)
            .Select(g => g.First())
            .ToList();
    }

    public IReadOnlyList<DirectoryEntry> GetSubdirectories(string path, bool includeHidden)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            return Array.Empty<DirectoryEntry>();
        }

        var entries = new List<DirectoryEntry>();
        try
        {
            var opts = new EnumerationOptions
            {
                IgnoreInaccessible = true,
                AttributesToSkip = includeHidden ? FileAttributes.System : FileAttributes.Hidden | FileAttributes.System
            };

            foreach (var dir in Directory.EnumerateDirectories(path, "*", opts))
            {
                var name = Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                if (string.IsNullOrEmpty(name)) continue;

                var isHidden = name.StartsWith('.');
                if (!includeHidden && isHidden) continue;

                entries.Add(new DirectoryEntry(name, dir, isHidden));
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to enumerate directories under {Path}", path);
        }

        entries.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));
        return entries;
    }

    public string? GetParentDirectory(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        var trimmed = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (string.IsNullOrEmpty(trimmed)) return null;

        var parent = Directory.GetParent(trimmed);
        return parent?.FullName;
    }

    public async Task<(bool Success, string? Error)> MoveToTrashAsync(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || (!File.Exists(path) && !Directory.Exists(path)))
        {
            return (false, $"Path does not exist: {path}");
        }

        try
        {
            if (OperatingSystem.IsWindows())
            {
                var ok = Win32FileAPI.MoveToRecycleBin(path);
                _logger.LogInformation("MoveToTrash (Windows): {Path} => {Ok}", path, ok);
                return ok ? (true, null) : (false, "Windows recycle bin operation failed.");
            }

            if (OperatingSystem.IsMacOS())
            {
                var escaped = path.Replace("\\", "\\\\").Replace("\"", "\\\"");
                var (code, stderr) = await RunCommandAsync("osascript", ["-e", $"tell application \"Finder\" to delete POSIX file \"{escaped}\""]);
                if (code == 0 && !File.Exists(path))
                {
                    _logger.LogInformation("MoveToTrash (macOS Finder): {Path}", path);
                    return (true, null);
                }
                _logger.LogWarning("macOS Finder trash failed (exit={Code}): {Stderr}", code, stderr);
                return (false, string.IsNullOrWhiteSpace(stderr) ? "macOS trash failed." : stderr);
            }

            // Linux: 1) try `gio trash`
            var (gioCode, gioErr) = await RunCommandAsync("gio", ["trash", path]);
            if (gioCode == 0 && !File.Exists(path) && !Directory.Exists(path))
            {
                _logger.LogInformation("MoveToTrash (gio trash): {Path}", path);
                return (true, null);
            }
            _logger.LogDebug("gio trash unavailable/failed (exit={Code}): {Err}. Falling back to FreeDesktop Trash spec.", gioCode, gioErr);

            // Linux: 2) direct FreeDesktop.org Trash specification (~/.local/share/Trash)
            var (fdOk, fdErr) = MoveToFreeDesktopTrash(path);
            if (fdOk)
            {
                _logger.LogInformation("MoveToTrash (FreeDesktop Trash): {Path}", path);
                return (true, null);
            }

            _logger.LogWarning("MoveToTrash failed for {Path}: {Err}", path, fdErr);
            return (false, fdErr);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "MoveToTrash exception for {Path}", path);
            return (false, ex.Message);
        }
    }

    public async Task<(bool Success, string? Error)> RevealInFileManagerAsync(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return (false, "Empty path.");
        }

        var existsAsFile = File.Exists(path);
        var existsAsDir = Directory.Exists(path);
        if (!existsAsFile && !existsAsDir)
        {
            return (false, $"Path does not exist: {path}");
        }

        try
        {
            if (OperatingSystem.IsWindows())
            {
                var psi = new ProcessStartInfo("explorer.exe")
                {
                    UseShellExecute = false
                };
                if (existsAsFile)
                {
                    psi.Arguments = $"/select,\"{path}\"";
                }
                else
                {
                    psi.ArgumentList.Add(path);
                }
                Process.Start(psi);
                _logger.LogInformation("RevealInFileManager (Windows): {Path}", path);
                return (true, null);
            }

            if (OperatingSystem.IsMacOS())
            {
                var psi = new ProcessStartInfo("open") { UseShellExecute = false };
                if (existsAsFile) psi.ArgumentList.Add("-R");
                psi.ArgumentList.Add(path);
                Process.Start(psi);
                _logger.LogInformation("RevealInFileManager (macOS): {Path}", path);
                return (true, null);
            }

            // Linux: 1) try FreeDesktop FileManager1 D-Bus ShowItems (opens folder with item highlighted)
            if (existsAsFile)
            {
                var fileUri = new Uri(Path.GetFullPath(path)).AbsoluteUri;
                var escapedUri = fileUri.Replace("'", "\\'");
                var (dbusCode, dbusErr) = await RunCommandAsync("gdbus", [
                    "call", "--session",
                    "--dest", "org.freedesktop.FileManager1",
                    "--object-path", "/org/freedesktop/FileManager1",
                    "--method", "org.freedesktop.FileManager1.ShowItems",
                    $"['{escapedUri}']",
                    ""
                ], timeoutMs: 5000);

                if (dbusCode == 0)
                {
                    _logger.LogInformation("RevealInFileManager (D-Bus FileManager1): {Path}", path);
                    return (true, null);
                }
                _logger.LogDebug("gdbus ShowItems failed (exit={Code}): {Err}. Falling back to xdg-open.", dbusCode, dbusErr);
            }

            // Linux: 2) fallback to xdg-open on parent directory
            var targetDir = existsAsDir ? path : (Path.GetDirectoryName(path) ?? "/");
            var xdgPsi = new ProcessStartInfo("xdg-open")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            xdgPsi.ArgumentList.Add(targetDir);
            Process.Start(xdgPsi);
            _logger.LogInformation("RevealInFileManager (xdg-open): {Dir}", targetDir);
            return (true, null);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "RevealInFileManager exception for {Path}", path);
            return (false, ex.Message);
        }
    }

    private static (bool Success, string? Error) MoveToFreeDesktopTrash(string sourcePath)
    {
        var fullSource = Path.GetFullPath(sourcePath);
        var xdgDataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        if (string.IsNullOrWhiteSpace(xdgDataHome))
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            xdgDataHome = Path.Combine(home, ".local", "share");
        }

        var trashDir = Path.Combine(xdgDataHome, "Trash");
        var filesDir = Path.Combine(trashDir, "files");
        var infoDir = Path.Combine(trashDir, "info");
        Directory.CreateDirectory(filesDir);
        Directory.CreateDirectory(infoDir);

        var baseName = Path.GetFileName(fullSource);
        var nameWithoutExt = Path.GetFileNameWithoutExtension(baseName);
        var ext = Path.GetExtension(baseName);

        string candidateName = baseName;
        string destFile = Path.Combine(filesDir, candidateName);
        string destInfo = Path.Combine(infoDir, candidateName + ".trashinfo");

        int suffix = 1;
        while (File.Exists(destFile) || Directory.Exists(destFile) || File.Exists(destInfo))
        {
            candidateName = $"{nameWithoutExt}_{suffix}{ext}";
            destFile = Path.Combine(filesDir, candidateName);
            destInfo = Path.Combine(infoDir, candidateName + ".trashinfo");
            suffix++;
        }

        // Encode path per FreeDesktop Trash spec (percent-encode non-ASCII/special except '/')
        var encodedPath = string.Join("/", fullSource.Split('/').Select(Uri.EscapeDataString));
        var trashInfoContent = $"[Trash Info]\nPath={encodedPath}\nDeletionDate={DateTime.Now:yyyy-MM-ddTHH:mm:ss}\n";

        File.WriteAllText(destInfo, trashInfoContent, new UTF8Encoding(false));
        try
        {
            if (File.Exists(fullSource))
            {
                try
                {
                    File.Move(fullSource, destFile);
                }
                catch (IOException)
                {
                    // Cross-filesystem move fallback
                    File.Copy(fullSource, destFile, overwrite: false);
                    File.Delete(fullSource);
                }
            }
            else if (Directory.Exists(fullSource))
            {
                Directory.Move(fullSource, destFile);
            }
            return (true, null);
        }
        catch (Exception ex)
        {
            try { if (File.Exists(destInfo)) File.Delete(destInfo); } catch { }
            return (false, ex.Message);
        }
    }

    private static async Task<(int ExitCode, string Stderr)> RunCommandAsync(string exe, string[] args, int timeoutMs = 10000)
    {
        try
        {
            var psi = new ProcessStartInfo(exe)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            foreach (var a in args) psi.ArgumentList.Add(a);

            using var proc = Process.Start(psi);
            if (proc == null) return (-1, $"Failed to start {exe}");

            using var cts = new CancellationTokenSource(timeoutMs);
            var stderrTask = proc.StandardError.ReadToEndAsync(cts.Token);
            try
            {
                await proc.WaitForExitAsync(cts.Token);
            }
            catch (OperationCanceledException)
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                return (-1, $"{exe} timed out");
            }

            return (proc.ExitCode, (await stderrTask).Trim());
        }
        catch (Exception ex)
        {
            return (-1, ex.Message);
        }
    }
}
