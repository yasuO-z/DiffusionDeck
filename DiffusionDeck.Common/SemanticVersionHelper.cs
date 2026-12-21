using System;
using System.IO;

namespace DiffusionDeck.Common;

public static class SemanticVersionHelper
{
    public static SemanticVersion GetLocalVersion(string? path = null)
    {
        var localVersion = new SemanticVersion();

        var baseDir = string.IsNullOrWhiteSpace(path) ? AppContext.BaseDirectory : path;
        var versionPath = Path.Combine(baseDir, "version.txt");

        if (File.Exists(versionPath))
        {
            SemanticVersion.TryParse(File.ReadAllText(versionPath).Trim(), out localVersion);
        }

        return localVersion;
    }
}