using System.Collections.Concurrent;

namespace DiffusionDeck.Web.Services;

public static class MediaUrl
{
    private static readonly ConcurrentDictionary<string, int> _revisions =
        new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    public static void Touch(string? path)
    {
        if (string.IsNullOrEmpty(path)) return;
        _revisions.AddOrUpdate(path, 1, (_, prev) => prev + 1);
    }

    public static string PathToken(string? path)
    {
        if (string.IsNullOrEmpty(path)) return "0";
        // Deterministic 64-bit FNV-1a hash of the file path so recycled DB IDs after DB reset never collide in browser cache
        ulong hash = 14695981039346656037UL;
        foreach (var ch in path)
        {
            hash ^= ch;
            hash *= 1099511628211UL;
        }
        var token = hash.ToString("x16");
        return _revisions.TryGetValue(path, out var rev) && rev > 0 ? $"{token}_{rev}" : token;
    }

    public static string Thumb(int id, string? path, int size)
        => $"/api/images/{id}/thumb?size={size}&v={PathToken(path)}";

    public static string Full(int id, string? path)
        => $"/api/images/{id}/full?v={PathToken(path)}";
}
