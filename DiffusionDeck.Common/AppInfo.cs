using System;
using System.IO;
using System.Reflection;

namespace DiffusionDeck.Common;

public static class AppInfo
{
    private const string AppName = "DiffusionDeck";
    public static string AppDir { get; }
    public static string VersionString { get; }
    public static string DisplayVersion => $"v{VersionString}";
    public static SemanticVersion Version => SemanticVersion.TryParse(VersionString, out var parsed)
        ? parsed
        : SemanticVersionHelper.GetLocalVersion(AppDir);
    public static string AppDataPath { get; }

    public static string DataDir { get; }

    public static string DatabasePath { get; }

    public static string SettingsPath { get; }

    public static string LogPath { get; }

    public static bool IsPortable { get; }

    static AppInfo()
    {
        AppDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        var envDataDir = Environment.GetEnvironmentVariable("DIFFUSION_DECK_DATA_DIR");
        AppDataPath = !string.IsNullOrWhiteSpace(envDataDir)
            ? envDataDir
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppName);

        var parentDir = Path.GetFileName(AppDir).Equals("app", StringComparison.OrdinalIgnoreCase)
            ? Directory.GetParent(AppDir)?.FullName
            : null;

        if (!string.IsNullOrWhiteSpace(envDataDir))
        {
            IsPortable = false;
            DataDir = AppDataPath;
        }
        else if (File.Exists(Path.Combine(AppDir, "config.json")))
        {
            IsPortable = true;
            DataDir = AppDir;
        }
        else if (!string.IsNullOrEmpty(parentDir) && File.Exists(Path.Combine(parentDir, "config.json")))
        {
            IsPortable = true;
            DataDir = parentDir;
        }
        else
        {
            IsPortable = false;
            DataDir = AppDataPath;
        }

        SettingsPath = Path.Combine(DataDir, "config.json");
        DatabasePath = Path.Combine(DataDir, "diffusiondeck.db");
        LogPath = Path.Combine(DataDir, "DiffusionDeck.log");
        VersionString = ResolveVersionString(AppDir, parentDir);
    }

    private static string ResolveVersionString(string appDir, string? parentDir)
    {
        var entryAssembly = Assembly.GetEntryAssembly() ?? typeof(AppInfo).Assembly;

        var infoVersion = entryAssembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion;

        var normalizedInfo = NormalizeVersion(infoVersion);
        if (!string.IsNullOrEmpty(normalizedInfo))
        {
            return normalizedInfo;
        }

        foreach (var dir in new[] { appDir, parentDir })
        {
            if (string.IsNullOrEmpty(dir)) continue;
            var versionFile = Path.Combine(dir, "version.txt");
            if (File.Exists(versionFile))
            {
                var normalizedFile = NormalizeVersion(File.ReadAllText(versionFile));
                if (!string.IsNullOrEmpty(normalizedFile))
                {
                    return normalizedFile;
                }
            }
        }

        var asmVersion = entryAssembly.GetName().Version;
        if (asmVersion != null)
        {
            return $"{asmVersion.Major}.{asmVersion.Minor}.{Math.Max(asmVersion.Build, 0)}";
        }

        return "0.0.0";
    }

    private static string? NormalizeVersion(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var cleaned = raw.Trim();
        var plusIdx = cleaned.IndexOf('+');
        if (plusIdx >= 0)
        {
            cleaned = cleaned[..plusIdx];
        }

        cleaned = cleaned.Trim().TrimStart('v', 'V');
        return string.IsNullOrWhiteSpace(cleaned) ? null : cleaned;
    }


}