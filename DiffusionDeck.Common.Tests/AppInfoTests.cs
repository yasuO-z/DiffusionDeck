using DiffusionDeck.Common;

namespace DiffusionDeck.Common.Tests;

public class AppInfoTests
{
    [Fact]
    public void PathsAndDirectories_ArePopulatedAndConsistent()
    {
        Assert.False(string.IsNullOrWhiteSpace(AppInfo.AppDir));
        Assert.False(AppInfo.AppDir.EndsWith(Path.DirectorySeparatorChar));
        Assert.False(AppInfo.AppDir.EndsWith(Path.AltDirectorySeparatorChar));

        Assert.False(string.IsNullOrWhiteSpace(AppInfo.AppDataPath));
        Assert.False(string.IsNullOrWhiteSpace(AppInfo.DataDir));

        Assert.Equal(Path.Combine(AppInfo.DataDir, "config.json"), AppInfo.SettingsPath);
        Assert.Equal(Path.Combine(AppInfo.DataDir, "diffusiondeck.db"), AppInfo.DatabasePath);
        Assert.Equal(Path.Combine(AppInfo.DataDir, "DiffusionDeck.log"), AppInfo.LogPath);
    }

    [Fact]
    public void VersionProperties_AreNormalizedAndConsistent()
    {
        Assert.False(string.IsNullOrWhiteSpace(AppInfo.VersionString));
        Assert.False(AppInfo.VersionString.StartsWith('v'));
        Assert.False(AppInfo.VersionString.StartsWith('V'));
        Assert.DoesNotContain('+', AppInfo.VersionString);

        Assert.Equal($"v{AppInfo.VersionString}", AppInfo.DisplayVersion);
        Assert.NotNull(AppInfo.Version);
    }
}
