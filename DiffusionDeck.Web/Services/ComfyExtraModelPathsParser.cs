namespace DiffusionDeck.Web.Services;

public record ExtraModelPathEntry(
    string Section,
    string Category,
    string Path,
    bool ExistsOnDisk);

public static class ComfyExtraModelPathsParser
{
    public static readonly HashSet<string> NonModelCategories = new(StringComparer.OrdinalIgnoreCase)
    {
        "base_path",
        "is_default",
        "custom_nodes",
        "datasets",
        "configs"
    };

    public static readonly HashSet<string> CoreModelCategories = new(StringComparer.OrdinalIgnoreCase)
    {
        "checkpoints",
        "diffusion_models",
        "unet",
        "loras"
    };

    public static List<ExtraModelPathEntry> ParseFile(string yamlFilePath)
    {
        var fullYamlPath = Path.GetFullPath(ExpandHome(yamlFilePath.Trim()));
        if (!File.Exists(fullYamlPath))
        {
            throw new FileNotFoundException($"File not found: {fullYamlPath}", fullYamlPath);
        }

        var content = File.ReadAllText(fullYamlPath);
        var yamlDir = Path.GetDirectoryName(fullYamlPath) ?? string.Empty;
        return ParseContent(content, yamlDir);
    }

    public static List<ExtraModelPathEntry> ParseContent(string yamlContent, string? fallbackBaseDir = null)
    {
        var results = new List<ExtraModelPathEntry>();
        var sections = new List<(string Name, string? BasePath, List<(string Category, List<string> RawPaths)> Items)>();

        string? currentSection = null;
        string? currentBasePath = null;
        var currentItems = new List<(string Category, List<string> RawPaths)>();

        string? currentKey = null;
        int currentKeyIndent = -1;
        bool inMultilineBlock = false;
        int blockMinIndent = -1;
        List<string>? currentRawPaths = null;

        void FlushSection()
        {
            if (currentSection != null)
            {
                sections.Add((currentSection, currentBasePath, currentItems));
            }
            currentSection = null;
            currentBasePath = null;
            currentItems = [];
            currentKey = null;
            currentKeyIndent = -1;
            inMultilineBlock = false;
            blockMinIndent = -1;
            currentRawPaths = null;
        }

        var lines = yamlContent.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        foreach (var rawLine in lines)
        {
            if (string.IsNullOrWhiteSpace(rawLine))
            {
                continue;
            }

            int indent = CountLeadingSpaces(rawLine);
            var trimmed = rawLine.Trim();

            if (trimmed.StartsWith('#'))
            {
                continue;
            }

            // Inside multiline block scalar (|, |-, |+, >, >-)
            if (inMultilineBlock && currentRawPaths != null)
            {
                if (indent > currentKeyIndent)
                {
                    if (blockMinIndent < 0) blockMinIndent = indent;
                    var valueLine = StripInlineComment(trimmed);
                    if (!string.IsNullOrWhiteSpace(valueLine))
                    {
                        currentRawPaths.Add(Unquote(valueLine));
                    }
                    continue;
                }
                else
                {
                    inMultilineBlock = false;
                    blockMinIndent = -1;
                }
            }

            // Inside YAML sequence items (- path/to/dir) under current key
            if (currentRawPaths != null && indent >= currentKeyIndent && trimmed.StartsWith("- "))
            {
                var itemVal = StripInlineComment(trimmed[2..].Trim());
                if (!string.IsNullOrWhiteSpace(itemVal))
                {
                    currentRawPaths.Add(Unquote(itemVal));
                }
                continue;
            }

            // Top-level section header (indent == 0, e.g. "stability_matrix:")
            if (indent == 0)
            {
                var colonIdx = trimmed.IndexOf(':');
                if (colonIdx > 0)
                {
                    FlushSection();
                    currentSection = Unquote(trimmed[..colonIdx].Trim());
                }
                continue;
            }

            if (currentSection == null)
            {
                continue;
            }

            // Key: Value under section
            var sepIdx = FindKeyValueSeparator(trimmed);
            if (sepIdx <= 0)
            {
                continue;
            }

            var key = Unquote(trimmed[..sepIdx].Trim());
            var rest = StripInlineComment(trimmed[(sepIdx + 1)..].Trim());

            currentKey = key;
            currentKeyIndent = indent;
            inMultilineBlock = false;
            blockMinIndent = -1;
            currentRawPaths = null;

            if (key.Equals("base_path", StringComparison.OrdinalIgnoreCase))
            {
                if (!string.IsNullOrWhiteSpace(rest) && !IsBlockScalarIndicator(rest))
                {
                    currentBasePath = Unquote(rest);
                }
                continue;
            }

            if (NonModelCategories.Contains(key))
            {
                continue;
            }

            var pathsList = new List<string>();
            currentItems.Add((key, pathsList));
            currentRawPaths = pathsList;

            if (IsBlockScalarIndicator(rest))
            {
                inMultilineBlock = true;
            }
            else if (!string.IsNullOrWhiteSpace(rest))
            {
                pathsList.Add(Unquote(rest));
            }
        }

        FlushSection();

        var seen = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        var sep = Path.DirectorySeparatorChar;

        foreach (var (sectionName, sectionBasePath, items) in sections)
        {
            string? resolvedBase = null;
            if (!string.IsNullOrWhiteSpace(sectionBasePath))
            {
                var expandedBase = ExpandHome(sectionBasePath);
                resolvedBase = Path.IsPathRooted(expandedBase)
                    ? expandedBase
                    : (!string.IsNullOrEmpty(fallbackBaseDir) ? Path.GetFullPath(Path.Combine(fallbackBaseDir, expandedBase)) : Path.GetFullPath(expandedBase));
            }
            else if (!string.IsNullOrEmpty(fallbackBaseDir))
            {
                resolvedBase = fallbackBaseDir;
            }

            foreach (var (category, rawPaths) in items)
            {
                foreach (var rawPath in rawPaths)
                {
                    if (string.IsNullOrWhiteSpace(rawPath)) continue;

                    var expanded = ExpandHome(rawPath.Trim());
                    string resolved;
                    try
                    {
                        if (Path.IsPathRooted(expanded))
                        {
                            resolved = Path.GetFullPath(expanded);
                        }
                        else if (!string.IsNullOrEmpty(resolvedBase))
                        {
                            resolved = Path.GetFullPath(Path.Combine(resolvedBase, expanded));
                        }
                        else
                        {
                            resolved = expanded;
                        }
                    }
                    catch
                    {
                        resolved = expanded;
                    }

                    resolved = resolved.TrimEnd(sep, Path.AltDirectorySeparatorChar);
                    if (string.IsNullOrEmpty(resolved)) resolved = sep.ToString();

                    var dedupKey = $"{category.ToLowerInvariant()}|{resolved}";
                    if (seen.Add(dedupKey))
                    {
                        results.Add(new ExtraModelPathEntry(
                            sectionName,
                            category,
                            resolved,
                            Directory.Exists(resolved)));
                    }
                }
            }
        }

        return results;
    }

    private static int CountLeadingSpaces(string line)
    {
        int count = 0;
        foreach (var ch in line)
        {
            if (ch == ' ') count++;
            else if (ch == '\t') count += 4;
            else break;
        }
        return count;
    }

    private static int FindKeyValueSeparator(string trimmed)
    {
        bool inSingle = false, inDouble = false;
        for (int i = 0; i < trimmed.Length; i++)
        {
            char c = trimmed[i];
            if (c == '\'' && !inDouble)
            {
                inSingle = !inSingle;
            }
            else if (c == '"' && !inSingle)
            {
                inDouble = !inDouble;
            }
            else if (c == ':' && !inSingle && !inDouble)
            {
                if (i == trimmed.Length - 1 || char.IsWhiteSpace(trimmed[i + 1]))
                {
                    return i;
                }
            }
        }
        return -1;
    }

    private static string StripInlineComment(string text)
    {
        bool inSingle = false, inDouble = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '\'' && !inDouble)
            {
                inSingle = !inSingle;
            }
            else if (c == '"' && !inSingle)
            {
                inDouble = !inDouble;
            }
            else if (c == '#' && !inSingle && !inDouble && (i == 0 || char.IsWhiteSpace(text[i - 1])))
            {
                return text[..i].TrimEnd();
            }
        }
        return text;
    }

    private static bool IsBlockScalarIndicator(string rest)
    {
        if (string.IsNullOrEmpty(rest)) return false;
        return rest is "|" or "|-" or "|+" or ">" or ">-" or ">+";
    }

    private static string Unquote(string value)
    {
        if (value.Length >= 2)
        {
            if ((value[0] == '"' && value[^1] == '"') || (value[0] == '\'' && value[^1] == '\''))
            {
                return value[1..^1];
            }
        }
        return value;
    }

    private static string ExpandHome(string path)
    {
        if (path == "~" || path.StartsWith("~/") || path.StartsWith("~\\"))
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrEmpty(home))
            {
                return path.Length == 1 ? home : Path.Combine(home, path[2..]);
            }
        }
        return path;
    }
}
