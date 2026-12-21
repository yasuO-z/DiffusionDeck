using DiffusionDeck.Common;
using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using static DiffusionDeck.IO.Metadata;

namespace DiffusionDeck.Database;

public static partial class QueryBuilder
{
    public static readonly Regex DayRegex =
        new Regex("\\d+ day(?:s)? ago", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static readonly Regex MonthRegex =
        new Regex("(?:a|1|2|3) week(?:s)? ago", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static readonly Regex DateFormatRegex =
        new Regex("\\d{1,2}[-/]\\d{1,2}[-/]\\d{4}|\\d{4}[-/]\\d{1,2}[-/]\\d{1,2}",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex AlbumRegex = new Regex("\\balbum:\\s*(?:\"(?<value>[^\"]+)\"|(?<value>\\S+))",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex FolderRegex = new Regex("\\bfolder:\\s*(?:\"(?<value>[^\"]+)\"|(?<value>\\S+))",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex PathRegex =
        new Regex(
            "\\bpath:\\s*(?:(?<criteria>starts with|contains|ends with)\\s+)?(?:\"(?<value>[^\"]+)\"|(?<value>\\S+))",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex DateRegex = new Regex(
        "\\bdate:\\s*(?:(?<prep1>between|before|since|from)\\s+)?(?<date1>today|yesterday|\\d+ day(?:s)? ago|(?:a|1|2|3) week(?:s)? ago|(?:a|\\d{1,2}) month(?:s)? ago|\\d{1,2}[-/]\\d{1,2}[-/]\\d{4}|\\d{4}[-/]\\d{1,2}[-/]\\d{1,2})(?:\\s+(?<prep2>and|up to|to|-)\\s+(?<date2>today|yesterday|\\d+ day(?:s)? ago|(?:a|1|2|3) week(?:s)? ago|(?:a|\\d{1,2}) month(?:s)? ago|\\d{1,2}[-/]\\d{1,2}[-/]\\d{4}|\\d{4}[-/]\\d{1,2}[-/]\\d{1,2}))?\\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex SeedRegex = new Regex("\\bseed:\\s*(?<start>[0-9?*]+)(?:\\s*-\\s*(?<end>\\S+))?",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex StepsRegex = new Regex("\\bsteps:\\s*(\\d+)(?:\\|(\\d+))*\\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex SamplerRegex = new Regex("\\bsampler:", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex ModelNameRegex = new Regex("\\bmodel:\\s*(?:\"(?<value>[^\"]+)\"|(?<value>\\S+))",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex ModelNameOrHashRegex =
        new Regex("\\bmodel_or_hash:\\s*(?:\"(?<name>[^\"]*)\"\\|(?<hash>[0-9a-f]*))",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex HashRegex =
        new Regex("\\b(?:model_hash|model hash):\\s*([0-9a-f]+)(?:\\s*\\|\\s*([0-9a-f]+))*\\b",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex CfgRegex =
        new Regex("\\b(?:cfg|cfg_scale|cfg scale):\\s*(\\d+(?:\\.\\d+)?)(?:\\s*\\|\\s*(\\d+(?:\\.\\d+)?))*\\b",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex SizeRegex =
        new Regex(
            "\\bsize:\\s*((?<width>\\d+|\\?)\\s*x\\s*(?<height>\\d+|\\?)|(?<orientation>portrait|landscape|square)|(?<ratio>\\d+:\\d+))[\\b]?",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex NumericRegex = new Regex("\\d+");

    private static readonly Regex TypeRegex = new Regex("\\btype:\\s*(?<value>image|video)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex AestheticScoreRegex =
        new Regex("\\baesthetic_score:\\s*(?<operator><|>|<=|>=|<>)?\\s*(?<value>\\d+(?:\\.\\d+)?)\\b",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex HypernetRegex = new Regex("\\bhypernet:\\s*(\\S+)(?:\\s*\\|\\s*(\\S+))*\\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex HypernetStrRegex =
        new Regex("\\bhypernet strength:\\s*(?<operator><|>|<=|>=|<>)?\\s*(?<value>\\d+(?:\\.\\d+)?)\\b",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex RatingRegex =
        new Regex("\\brating:\\s*(?:(?<value>none)|(?<operator><|>|<=|>=|<>)?\\s*(?<value>\\d+))\\b",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex ForeDeletionRegex =
        new Regex("\\b(?:for deletion|delete|to delete):\\s*(?<value>(?:true|false))?\\b",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex FavoriteRegex = new Regex("\\b(?:favorite|fave):\\s*(?<value>(?:true|false))?\\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex InAlbumRegex = new Regex("\\bin_album:\\s*(?<value>(?:true|false))?",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex NSFWRegex = new Regex("\\b(?:nsfw):\\s*(?<value>(?:true|false))?\\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex NoMetadataRegex =
        new Regex("\\b(?:nometa|nometadata):\\s*(?<value>(?:true|false))?\\b",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex NegativePromptRegex =
        new Regex("\\b(?:negative prompt|negative_prompt|negative):\\s*(?<value>.*)",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly string[] DefaultSamplers =
    [
        "Euler a", "Euler", "LMS", "Heun", "DPM2", "DPM2 a",
        "DPM++ 2S a", "DPM++ 2M", "DPM++ SDE", "DPM fast", "DPM adaptive",
        "LMS Karras", "DPM2 Karras", "DPM2 a Karras",
        "DPM++ 2S a Karras", "DPM++ 2M Karras", "DPM++ SDE Karras",
        "DDIM", "PLMS",
        "euler_a", "euler", "lms", "heun", "dpm2", "dpm2_a",
        "dpm++_2s_a", "dpm++_2m", "dpm++_sde", "dpm_fast", "dpm_adaptive",
        "lms_karras", "dpm2_karras", "dpm2_a_karras",
        "dpm++_2s_a_karras", "dpm++_2s_karras", "dpm++_sde_karras",
        "ddim", "plms",
        "DPM++ 2M SDE", "DPM++ 2M SDE Karras", "DPM++ 2M SDE Heun", "DPM++ 2M SDE Heun Karras",
        "DPM++ 2M SDE Exponential", "DPM++ 3M SDE", "DPM++ 3M SDE Karras", "DPM++ 3M SDE Exponential",
        "Euler Dy", "Euler SMEA Dy", "UniPC", "LCM", "Restart"
    ];

    private static readonly Lock SamplerLock = new();
    private static readonly HashSet<string> KnownSamplers = new(DefaultSamplers, StringComparer.OrdinalIgnoreCase);
    private static volatile string[] _normalizedSamplers = BuildNormalizedSamplers(KnownSamplers);

    public static IReadOnlyList<string> Samplers => _normalizedSamplers;

    private static string[] BuildNormalizedSamplers(IEnumerable<string> samplers) =>
        [.. samplers
            .Select(s => s.Trim())
            .Where(s => s.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(s => s.Length)];

    public static void SetDatabaseSamplers(IEnumerable<string?>? samplers)
    {
        lock (SamplerLock)
        {
            KnownSamplers.Clear();
            foreach (var s in DefaultSamplers)
            {
                KnownSamplers.Add(s);
            }

            if (samplers != null)
            {
                foreach (var s in samplers)
                {
                    if (!string.IsNullOrWhiteSpace(s))
                    {
                        KnownSamplers.Add(s.Trim());
                    }
                }
            }

            _normalizedSamplers = BuildNormalizedSamplers(KnownSamplers);
        }
    }

    public static void RegisterSamplers(IEnumerable<string?>? samplers)
    {
        if (samplers == null) return;

        lock (SamplerLock)
        {
            var added = false;
            foreach (var s in samplers)
            {
                if (!string.IsNullOrWhiteSpace(s) && KnownSamplers.Add(s.Trim()))
                {
                    added = true;
                }
            }

            if (added)
            {
                _normalizedSamplers = BuildNormalizedSamplers(KnownSamplers);
            }
        }
    }

    public static bool HideNSFW { get; set; }
    public static bool HideDeleted { get; set; }
    public static bool HideUnavailable { get; set; }

    public static (string WhereClause, IEnumerable<object> Bindings, IEnumerable<object> Joins) QueryPrompt(
        string prompt)
    {
        var conditions = new List<KeyValuePair<string, object?>>();
        var joins = new List<string>();

        ParseExactPrompt(ref prompt, conditions);

        if (HideNSFW)
        {
            conditions.Add(new KeyValuePair<string, object?>("(NSFW = ? OR NSFW IS NULL)", false));
        }

        if (HideDeleted)
        {
            conditions.Add(new KeyValuePair<string, object?>("(ForDeletion = ? OR ForDeletion IS NULL)", false));
        }

        if (HideUnavailable)
        {
            conditions.Add(new KeyValuePair<string, object?>("(Unavailable = ? OR Unavailable IS NULL)", false));
        }

        return (string.Join(" AND ", conditions.Select(c => c.Key)),
                conditions.SelectMany(c =>
                {
                    return c.Value switch
                    {
                        IEnumerable<object> orConditions => orConditions.Select(o => o),
                        _ => [c.Value]
                    };
                }).Where(o => o != null),
                joins
            );
    }

    public static (string WhereClause, IEnumerable<object> Bindings, IEnumerable<object> Joins, string TextPrompt)
        ParseParameters(string prompt)
    {
        var conditions = new List<KeyValuePair<string, object?>>();
        var joins = new List<string>();

        if (!string.IsNullOrWhiteSpace(prompt))
        {
            ParseAlbum(ref prompt, conditions, joins);
            ParseFolder(ref prompt, conditions, joins);
            ParsePath(ref prompt, conditions);
            ParseDate(ref prompt, conditions);
            ParseSeed(ref prompt, conditions);
            ParseSteps(ref prompt, conditions);
            ParseSampler(ref prompt, conditions);
            ParseHash(ref prompt, conditions);

            ParseModelName(ref prompt, conditions);
            ParseModelNameOrHash(ref prompt, conditions);

            ParseCFG(ref prompt, conditions);
            ParseSize(ref prompt, conditions);
            ParseAestheticScore(ref prompt, conditions);
            ParseRating(ref prompt, conditions);
            ParseHypernet(ref prompt, conditions);
            ParseHypernetStrength(ref prompt, conditions);
            ParseFavorite(ref prompt, conditions);
            ParseForDeletion(ref prompt, conditions);
            ParseType(ref prompt, conditions);
            ParseNSFW(ref prompt, conditions);
            ParseInAlbum(ref prompt, conditions);
            ParseNoMetadata(ref prompt, conditions);

            //ParseNegativePrompt(ref prompt, conditions);
            //ParsePrompt(ref prompt, conditions);
        }

        return (string.Join(" AND ", conditions.Select(c => c.Key)),
                conditions.SelectMany(c =>
                {
                    return c.Value switch
                    {
                        IEnumerable<object> orConditions => orConditions.Select(o => o),
                        _ => [c.Value]
                    };
                }).Where(o => o != null),
                joins,
                prompt.Trim()
            );
    }


    public static (string WhereClause, IEnumerable<object> Bindings, IEnumerable<object> Joins, string TextPrompt)
        Parse(string prompt)
    {
        var conditions = new List<KeyValuePair<string, object?>>();
        var joins = new List<string>();

        if (!string.IsNullOrWhiteSpace(prompt))
        {
            //ParseAlbum(ref prompt, conditions, joins);
            //ParseFolder(ref prompt, conditions, joins);
            //ParsePath(ref prompt, conditions);
            //ParseDate(ref prompt, conditions);
            //ParseSeed(ref prompt, conditions);
            //ParseSteps(ref prompt, conditions);
            //ParseSampler(ref prompt, conditions);
            //ParseHash(ref prompt, conditions);

            //ParseModelName(ref prompt, conditions);
            //ParseModelNameOrHash(ref prompt, conditions);

            //ParseCFG(ref prompt, conditions);
            //ParseSize(ref prompt, conditions);
            //ParseAestheticScore(ref prompt, conditions);
            //ParseRating(ref prompt, conditions);
            //ParseHypernet(ref prompt, conditions);
            //ParseHypernetStrength(ref prompt, conditions);
            //ParseFavorite(ref prompt, conditions);
            //ParseForDeletion(ref prompt, conditions);
            //ParseNSFW(ref prompt, conditions);
            //ParseInAlbum(ref prompt, conditions);
            //ParseNoMetadata(ref prompt, conditions);

            ParseNegativePrompt(ref prompt, conditions);
            ParsePrompt(ref prompt, conditions);
        }



        // this should be here
        //if (HideNFSW)
        //{
        //    conditions.Add(new KeyValuePair<string, object?>("(NSFW = ? OR NSFW IS NULL)", false));
        //}

        return (string.Join(" AND ", conditions.Select(c => c.Key)),
                conditions.SelectMany(c =>
                {
                    return c.Value switch
                    {
                        IEnumerable<object> orConditions => orConditions.Select(o => o),
                        _ => [c.Value]
                    };
                }).Where(o => o != null),
                joins,
                prompt.Trim()
            );
    }

    private static void ParseAlbum(ref string prompt, List<KeyValuePair<string, object?>> conditions, List<string> joins)
    {
        var match = AlbumRegex.Match(prompt);

        if (match.Success)
        {
            prompt = AlbumRegex.Replace(prompt, String.Empty);

            var value = match.Groups["value"].Value;
            conditions.Add(new KeyValuePair<string, object?>("(Album.Name = ?)", value));
            joins.Add("INNER JOIN AlbumImage ON m1.Id = AlbumImage.ImageId");
            joins.Add("INNER JOIN Album ON AlbumImage.AlbumId = Album.Id");
        }
    }

    private static void ParseFolder(ref string prompt, List<KeyValuePair<string, object?>> conditions,
        List<string> joins)
    {
        var match = FolderRegex.Match(prompt);

        if (match.Success)
        {
            prompt = FolderRegex.Replace(prompt, String.Empty);

            var value = match.Groups["value"].Value;
            conditions.Add(new KeyValuePair<string, object?>("(Folder.Path = ?)", value));
            joins.Add("INNER JOIN Folder ON m1.FolderId = Folder.Id");
        }
    }

    private static void ParsePath(ref string prompt, List<KeyValuePair<string, object?>> conditions)
    {
        var match = PathRegex.Match(prompt);
        if (match.Success)
        {
            prompt = PathRegex.Replace(prompt, String.Empty);

            var value = match.Groups["value"].Value;
            if (match.Groups["criteria"].Success)
            {
                if (value.Any(t => t is '*' or '?'))
                {
                    throw new Exception(
                        "Invalid path. Do not use *, ? if criteria 'starts with', 'contains', or 'ends with' is specified");
                }

                switch (match.Groups["criteria"].Value.ToLower())
                {
                    case "starts with":
                        value = $"{value}*";
                        break;
                    case "contains":
                        value = $"*{value}*";
                        break;
                    case "ends with":
                        value = $"*{value}";
                        break;
                }
            }

            conditions.Add(new KeyValuePair<string, object?>("(m1.Path LIKE ?)", value.Replace("*", "%")));

        }
    }

    private static void ParseForDeletion(ref string prompt, List<KeyValuePair<string, object?>> conditions)
    {
        var match = ForeDeletionRegex.Match(prompt);
        if (match.Success)
        {
            prompt = ForeDeletionRegex.Replace(prompt, String.Empty);

            var value = true;

            if (match.Groups["value"].Success)
            {
                value = string.Equals(match.Groups["value"].Value, "true", StringComparison.OrdinalIgnoreCase);
            }

            conditions.Add(new KeyValuePair<string, object?>("(ForDeletion = ?)", value));

        }
    }

    private static void ParseNSFW(ref string prompt, List<KeyValuePair<string, object?>> conditions)
    {
        var match = NSFWRegex.Match(prompt);
        if (match.Success)
        {
            prompt = NSFWRegex.Replace(prompt, String.Empty);

            var value = true;

            if (match.Groups["value"].Success)
            {
                value = string.Equals(match.Groups["value"].Value, "true", StringComparison.OrdinalIgnoreCase);
            }

            conditions.Add(new KeyValuePair<string, object?>("(NSFW = ?)", value));
            return;
        }

        if (HideNSFW)
        {
            conditions.Add(new KeyValuePair<string, object?>("(NSFW = ? OR NSFW IS NULL)", false));
        }

        //return false;
    }

    private static void ParseInAlbum(ref string prompt, List<KeyValuePair<string, object?>> conditions)
    {
        var match = InAlbumRegex.Match(prompt);
        if (match.Success)
        {
            prompt = InAlbumRegex.Replace(prompt, String.Empty);

            var value = true;

            if (match.Groups["value"].Success)
            {
                value = string.Equals(match.Groups["value"].Value, "true", StringComparison.OrdinalIgnoreCase);
            }

            if (value)
            {
                conditions.Add(
                    new KeyValuePair<string, object?>("(SELECT COUNT(1) FROM AlbumImage WHERE ImageId = m1.Id) > 0",
                        null));
            }
            else
            {
                conditions.Add(
                    new KeyValuePair<string, object?>("(SELECT COUNT(1) FROM AlbumImage WHERE ImageId = m1.Id) = 0",
                        null));
            }
        }



        //return false;
    }

    private static void ParseNoMetadata(ref string prompt, List<KeyValuePair<string, object?>> conditions)
    {
        var match = NoMetadataRegex.Match(prompt);

        if (match.Success)
        {
            prompt = NoMetadataRegex.Replace(prompt, String.Empty);

            var value = true;

            if (match.Groups["value"].Success)
            {
                value = string.Equals(match.Groups["value"].Value, "true", StringComparison.OrdinalIgnoreCase);
            }

            conditions.Add(new KeyValuePair<string, object?>("(NoMetadata = ?)", value));
        }
    }

    private static void ParseFavorite(ref string prompt, List<KeyValuePair<string, object?>> conditions)
    {
        var match = FavoriteRegex.Match(prompt);
        if (match.Success)
        {
            prompt = FavoriteRegex.Replace(prompt, String.Empty);

            var value = true;

            if (match.Groups["value"].Success)
            {
                value = string.Equals(match.Groups["value"].Value, "true", StringComparison.OrdinalIgnoreCase);
            }

            conditions.Add(new KeyValuePair<string, object?>("(Favorite = ?)", value));

        }
    }

    private static void ParseHypernet(ref string prompt, List<KeyValuePair<string, object?>> conditions)
    {
        var match = HypernetRegex.Match(prompt);
        if (match.Success)
        {
            prompt = HypernetRegex.Replace(prompt, String.Empty);
            var orConditions = new List<KeyValuePair<string, object?>>();

            for (var i = 1; i < match.Groups.Count; i++)
            {
                if (match.Groups[i].Value.Length > 0)
                {
                    orConditions.Add(new KeyValuePair<string, object?>("(HyperNetwork = ?)", match.Groups[i].Value));
                }
            }

            var keys = string.Join(" OR ", orConditions.Select(c => c.Key));
            var values = orConditions.Select(c => c.Value);

            conditions.Add(new KeyValuePair<string, object?>($"({keys})", values));

        }
    }


    private static void ParseHypernetStrength(ref string prompt, List<KeyValuePair<string, object?>> conditions)
    {
        var match = HypernetStrRegex.Match(prompt);
        if (match.Success)
        {
            prompt = HypernetStrRegex.Replace(prompt, String.Empty);

            var oper = "=";

            if (match.Groups["operator"].Success)
            {
                oper = match.Groups["operator"].Value;
            }

            conditions.Add(new KeyValuePair<string, object?>($"(HyperNetworkStrength {oper} ?)",
                decimal.Parse(match.Groups["value"].Value, CultureInfo.InvariantCulture)));
        }
    }



    private static void ParseAestheticScore(ref string prompt, List<KeyValuePair<string, object?>> conditions)
    {
        var match = AestheticScoreRegex.Match(prompt);
        if (match.Success)
        {
            prompt = AestheticScoreRegex.Replace(prompt, String.Empty);

            var oper = "=";

            if (match.Groups["operator"].Success)
            {
                oper = match.Groups["operator"].Value;
            }

            conditions.Add(new KeyValuePair<string, object?>($"(AestheticScore {oper} ?)",
                decimal.Parse(match.Groups["value"].Value, CultureInfo.InvariantCulture)));
        }
    }


    private static void ParseRating(ref string prompt, List<KeyValuePair<string, object?>> conditions)
    {
        var match = RatingRegex.Match(prompt);
        if (match.Success)
        {
            prompt = RatingRegex.Replace(prompt, String.Empty);

            var oper = "=";

            if (match.Groups["operator"].Success)
            {
                oper = match.Groups["operator"].Value;
            }

            var value = match.Groups["value"].Value;

            if (string.Equals(value, "none", StringComparison.OrdinalIgnoreCase))
            {
                conditions.Add(new KeyValuePair<string, object?>("(Rating IS NULL)", null));
            }
            else
            {
                conditions.Add(new KeyValuePair<string, object?>($"(Rating {oper} ?)",
                    int.Parse(value, CultureInfo.InvariantCulture)));
            }

        }
    }

    private static void ParseNegativePrompt(ref string prompt, List<KeyValuePair<string, object?>> conditions)
    {
        var match = NegativePromptRegex.Match(prompt);
        if (match.Success)
        {
            prompt = NegativePromptRegex.Replace(prompt, String.Empty);

            var value = match.Groups["value"].Value;

            var tokens = CSVParser.Parse(value);

            foreach (var token in tokens)
            {
                conditions.Add(new KeyValuePair<string, object?>("(NegativePrompt LIKE ?)", $"%{token.Trim()}%"));
            }

        }


    }

    private static void ParseExactPrompt(ref string prompt, List<KeyValuePair<string, object?>> conditions)
    {
        //if (prompt.Trim().Length == 0)
        //{
        //    conditions.Add(new KeyValuePair<string, object?>("(Prompt LIKE ? OR Prompt IS NULL)", "%%"));
        //    return;
        //}

        conditions.Add(new KeyValuePair<string, object?>("(Prompt = ?)", prompt));
    }

    private static void ParsePrompt(ref string prompt, List<KeyValuePair<string, object?>> conditions)
    {
        if (prompt.Trim().Length == 0)
        {
            conditions.Add(new KeyValuePair<string, object?>("(Prompt LIKE ? OR Prompt IS NULL)", "%%"));
            return;
        }

        var tokens = CSVParser.Parse(prompt);

        foreach (var token in tokens)
        {
            conditions.Add(new KeyValuePair<string, object?>("(Prompt LIKE ?)", $"%{token.Trim()}%"));
        }
    }

    private static void ParseSize(ref string prompt, List<KeyValuePair<string, object?>> conditions)
    {
        var match = SizeRegex.Match(prompt);
        if (match.Success)
        {
            prompt = SizeRegex.Replace(prompt, String.Empty);

            if (match.Groups["ratio"].Success)
            {
                var ratio = match.Groups["ratio"].Value.Split(":");

                var values = ratio.Select(float.Parse).Cast<object>().AsEnumerable();

                conditions.Add(new KeyValuePair<string, object?>(
                    "(CAST(Width as REAL) / CAST(Height as REAL)) = (CAST(? as REAL) / CAST(? as REAL))", values));
            }
            else if (match.Groups["orientation"].Success)
            {
                switch (match.Groups["orientation"].Value)
                {
                    case "portrait":
                        conditions.Add(new KeyValuePair<string, object?>("(Width < Height)", null));
                        break;
                    case "landscape":
                        conditions.Add(new KeyValuePair<string, object?>("(Width > Height)", null));
                        break;
                    case "square":
                        conditions.Add(new KeyValuePair<string, object?>("(Width = Height)", null));
                        break;
                }
            }
            else
            {

                var height = match.Groups["height"].Value;
                if (NumericRegex.IsMatch(height))
                {
                    conditions.Add(new KeyValuePair<string, object?>("(Height = ?)",
                        int.Parse(height, CultureInfo.InvariantCulture)));
                }

                var width = match.Groups["width"].Value;
                if (NumericRegex.IsMatch(width))
                {
                    conditions.Add(new KeyValuePair<string, object?>("(Width = ?)",
                        int.Parse(width, CultureInfo.InvariantCulture)));
                }
            }
        }
    }

    private static void ParseCFG(ref string prompt, List<KeyValuePair<string, object?>> conditions)
    {
        var match = CfgRegex.Match(prompt);
        if (match.Success)
        {
            prompt = CfgRegex.Replace(prompt, String.Empty);
            var orConditions = new List<KeyValuePair<string, object?>>();

            for (var i = 1; i < match.Groups.Count; i++)
            {
                if (match.Groups[i].Value.Length > 0)
                {
                    orConditions.Add(new KeyValuePair<string, object?>("(CFGScale = ?)",
                        float.Parse(match.Groups[i].Value, CultureInfo.InvariantCulture)));
                }
            }

            var keys = string.Join(" OR ", orConditions.Select(c => c.Key));
            var values = orConditions.Select(c => c.Value);

            conditions.Add(new KeyValuePair<string, object?>($"({keys})", values));

        }
    }

    private static void ParseHash(ref string prompt, List<KeyValuePair<string, object?>> conditions)
    {
        var match = HashRegex.Match(prompt);
        if (match.Success)
        {
            prompt = HashRegex.Replace(prompt, String.Empty);
            var orConditions = new List<KeyValuePair<string, object?>>();

            for (var i = 1; i < match.Groups.Count; i++)
            {
                if (match.Groups[i].Value.Length > 0)
                {
                    orConditions.Add(new KeyValuePair<string, object?>("(ModelHash = ? COLLATE NOCASE)",
                        match.Groups[i].Value));
                }
            }

            var keys = string.Join(" OR ", orConditions.Select(c => c.Key));
            var values = orConditions.Select(c => c.Value);

            conditions.Add(new KeyValuePair<string, object?>($"({keys})", values));
        }
    }

    private static void ParseModelName(ref string prompt, List<KeyValuePair<string, object?>> conditions)
    {
        var match = ModelNameRegex.Match(prompt);
        if (match.Success)
        {
            prompt = ModelNameRegex.Replace(prompt, String.Empty);
            var orConditions = new List<KeyValuePair<string, object?>>();

            var names = match.Groups[1].Value.Split([','],
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            foreach (var name in names)
            {
                foreach (var model in _models)
                {
                    if (model.Filename.Contains(name, StringComparison.InvariantCultureIgnoreCase))
                    {
                        orConditions.Add(new KeyValuePair<string, object?>("(ModelHash = ? COLLATE NOCASE)",
                            model.Hash));
                        if (!string.IsNullOrEmpty(model.SHA256))
                        {
                            var shortHash = model.SHA256.Length > 10 ? model.SHA256[..10] : model.SHA256;
                            orConditions.Add(new KeyValuePair<string, object?>("(ModelHash = ? COLLATE NOCASE)",
                                shortHash));
                        }
                    }
                }

                orConditions.Add(new KeyValuePair<string, object?>("(Model LIKE ?)", name.Replace("*", "%")));
            }

            if (orConditions.Count > 0)
            {
                var keys = string.Join(" OR ", orConditions.Select(c => c.Key));
                var values = orConditions.Select(c => c.Value);

                conditions.Add(new KeyValuePair<string, object?>($"({keys})", values));
            }
            else
            {
                conditions.Add(new KeyValuePair<string, object?>("(0 == 1)", null));
            }
        }
    }


    private static void ParseModelNameOrHash(ref string prompt, List<KeyValuePair<string, object?>> conditions)
    {
        var match = ModelNameOrHashRegex.Match(prompt);
        if (match.Success)
        {
            prompt = ModelNameOrHashRegex.Replace(prompt, String.Empty);
            var orConditions = new List<KeyValuePair<string, object?>>();

            var name = match.Groups["name"].Value;
            var hash = match.Groups["hash"].Value;

            //foreach (var model in _models)
            //{
            //    if (model.Filename.Contains(name, StringComparison.InvariantCultureIgnoreCase))
            //    {
            //        if (!string.IsNullOrEmpty(model.Hash))
            //        {
            //            orConditions.Add(new KeyValuePair<string, object?>("(ModelHash = ? COLLATE NOCASE)", model.Hash));
            //        }

            //        if (!string.IsNullOrEmpty(model.SHA256))
            //        {
            //            orConditions.Add(new KeyValuePair<string, object?>("(ModelHash = ? COLLATE NOCASE)", model.SHA256.Substring(0, 10)));
            //        }
            //    }
            //}

            if (!string.IsNullOrEmpty(name.Trim()))
            {
                orConditions.Add(new KeyValuePair<string, object?>("(Model = ? COLLATE NOCASE)", name));
            }

            if (!string.IsNullOrEmpty(hash.Trim()))
            {
                orConditions.Add(new KeyValuePair<string, object?>("(ModelHash = ? COLLATE NOCASE)", hash));
            }


            if (orConditions.Count > 0)
            {
                var keys = string.Join(" OR ", orConditions.Select(c => c.Key));
                var values = orConditions.Select(c => c.Value);

                conditions.Add(new KeyValuePair<string, object?>($"({keys})", values));
            }
            else
            {
                conditions.Add(new KeyValuePair<string, object?>("(0 == 1)", null));
            }
        }
    }

    private static void ParseSampler(ref string prompt, List<KeyValuePair<string, object?>> conditions)
    {
        var match = SamplerRegex.Match(prompt);
        if (match.Success)
        {
            var start = match.Index;
            var current = start + match.Length;

            var normalizedSamplers = _normalizedSamplers;
            var samplerList = new List<string>();

            while (current < prompt.Length)
            {
                while (current < prompt.Length && (prompt[current] == ' ' || prompt[current] == '\t'))
                {
                    current++;
                }

                if (current >= prompt.Length)
                {
                    break;
                }

                if (prompt[current] == '"')
                {
                    var quoteStart = current + 1;
                    var quoteEnd = prompt.IndexOf('"', quoteStart);
                    string quotedValue;
                    if (quoteEnd >= 0)
                    {
                        quotedValue = prompt[quoteStart..quoteEnd].Trim();
                        current = quoteEnd + 1;
                    }
                    else
                    {
                        quotedValue = prompt[quoteStart..].Trim();
                        current = prompt.Length;
                    }

                    if (!string.IsNullOrEmpty(quotedValue))
                    {
                        samplerList.Add(quotedValue);
                    }
                }
                else
                {
                    bool matchedKnown = false;

                    foreach (var sampler in normalizedSamplers)
                    {
                        if (prompt.Length - current >= sampler.Length &&
                            string.Compare(prompt, current, sampler, 0, sampler.Length, StringComparison.OrdinalIgnoreCase) == 0)
                        {
                            var end = current + sampler.Length;
                            if (end == prompt.Length || prompt[end] == ' ' || prompt[end] == '\t' || prompt[end] == '|')
                            {
                                samplerList.Add(sampler);
                                current = end;
                                matchedKnown = true;
                                break;
                            }
                        }
                    }

                    if (!matchedKnown)
                    {
                        if (prompt[current] == '|')
                        {
                            current++;
                            continue;
                        }

                        var tokenStart = current;
                        while (current < prompt.Length && prompt[current] != ' ' && prompt[current] != '\t' && prompt[current] != '|')
                        {
                            current++;
                        }

                        var token = prompt[tokenStart..current].Trim();
                        if (!string.IsNullOrEmpty(token))
                        {
                            samplerList.Add(token);
                        }
                    }
                }

                var peek = current;
                while (peek < prompt.Length && (prompt[peek] == ' ' || prompt[peek] == '\t'))
                {
                    peek++;
                }

                if (peek < prompt.Length && prompt[peek] == '|')
                {
                    current = peek + 1;
                }
                else
                {
                    break;
                }
            }

            prompt = prompt.Remove(start, current - start);

            var orConditions = new List<KeyValuePair<string, object?>>();

            foreach (var sampler in samplerList)
            {
                if (sampler.Contains('*') || sampler.Contains('%'))
                {
                    orConditions.Add(new KeyValuePair<string, object?>("(LOWER(Sampler) LIKE LOWER(?))", sampler.Replace("*", "%")));
                }
                else
                {
                    orConditions.Add(new KeyValuePair<string, object?>("(LOWER(Sampler) = LOWER(?))", sampler));
                }
            }

            if (orConditions.Count > 0)
            {
                var keys = string.Join(" OR ", orConditions.Select(c => c.Key));
                var values = orConditions.Select(c => c.Value);

                conditions.Add(new KeyValuePair<string, object?>($"({keys})", values));
            }
            else
            {
                conditions.Add(new KeyValuePair<string, object?>("(0 == 1)", null));
            }
        }
    }

    private static void ParseSteps(ref string prompt, List<KeyValuePair<string, object?>> conditions)
    {
        var match = StepsRegex.Match(prompt);
        if (match.Success)
        {
            prompt = StepsRegex.Replace(prompt, String.Empty);

            var orConditions = new List<KeyValuePair<string, object?>>();

            for (var i = 1; i < match.Groups.Count; i++)
            {
                if (match.Groups[i].Value.Length > 0)
                {
                    orConditions.Add(new KeyValuePair<string, object?>("(Steps = ?)",
                        int.Parse(match.Groups[i].Value, CultureInfo.InvariantCulture)));
                }
            }

            var keys = string.Join(" OR ", orConditions.Select(c => c.Key));
            var values = orConditions.Select(c => c.Value);

            conditions.Add(new KeyValuePair<string, object?>($"({keys})", values));
        }

    }

    private static void ParseSeed(ref string prompt, List<KeyValuePair<string, object?>> conditions)
    {
        var match = SeedRegex.Match(prompt);
        if (match.Success)
        {
            prompt = SeedRegex.Replace(prompt, String.Empty);
            if (match.Groups["end"].Success)
            {
                conditions.Add(new KeyValuePair<string, object?>("(Seed BETWEEN ? AND ?)",
                    new object[]
                    {
                        long.Parse(match.Groups["start"].Value, CultureInfo.InvariantCulture),
                        long.Parse(match.Groups["end"].Value, CultureInfo.InvariantCulture)
                    }));
            }
            else
            {
                var start = match.Groups["start"].Value;

                if (start.Contains("?") || start.Contains("*"))
                {
                    conditions.Add(new KeyValuePair<string, object?>("(Seed LIKE ?)", start.Replace("*", "%")));
                    return;
                }

                conditions.Add(new KeyValuePair<string, object?>("(Seed = ?)",
                    long.Parse(start, CultureInfo.InvariantCulture)));
            }
        }
    }

    public static void ParseType(ref string prompt, List<KeyValuePair<string, object?>> conditions)
    {
        var match = TypeRegex.Match(prompt);
        if (match.Success)
        {
            prompt = TypeRegex.Replace(prompt, String.Empty);

            var value = match.Groups["value"].Value;

            ImageType type = value switch
            {
                "image" => ImageType.Image,
                "video" => ImageType.Video,
                _ => ImageType.Image
            };

            conditions.Add(new KeyValuePair<string, object?>("(Type = ?)", type));
        }
    }

    private static void ParseDate(ref string prompt, List<KeyValuePair<string, object?>> conditions)
    {
        var match = DateRegex.Match(prompt);
        if (match.Success)
        {
            prompt = DateRegex.Replace(prompt, String.Empty);

            var date1 = match.Groups["date1"].Value;
            var date2 = match.Groups["date2"].Value;

            var prep1Match = match.Groups["prep1"];
            var prep2Match = match.Groups["prep2"];

            var date = ParseDate(date1);

            const string q = "(CreatedDate BETWEEN ? AND ?)";

            var start = date.Date;
            var end = date.Date;

            var prep2 = prep2Match.Value;


            if (prep1Match.Success)
            {
                var prep1 = prep1Match.Value;

                switch (prep1.ToLower())
                {
                    case "between":
                        if (!string.IsNullOrEmpty(prep2) && string.Equals(prep2, "and", StringComparison.OrdinalIgnoreCase))
                        {
                            if (!string.IsNullOrEmpty(date2))
                            {
                                var endDate = ParseDate(date2);
                                end = endDate.Date;
                            }
                            else
                            {
                                throw new Exception("Expected: end date");
                            }
                        }
                        else
                        {
                            throw new Exception("Expected: and");
                        }

                        break;
                    case "from":
                        if (!string.IsNullOrEmpty(prep2) && string.Equals(prep2, "to", StringComparison.OrdinalIgnoreCase))
                        {
                            if (!string.IsNullOrEmpty(date2))
                            {
                                var endDate = ParseDate(date2);
                                end = endDate.Date;
                            }
                            else
                            {
                                throw new Exception("Expected: end date");
                            }
                        }
                        else
                        {
                            throw new Exception("Expected: to");
                        }

                        break;
                    case "before":
                        if (string.IsNullOrEmpty(prep2) && string.IsNullOrEmpty(date2))
                        {
                            end = start;
                            start = DateTime.UnixEpoch;
                        }
                        else
                        {
                            throw new Exception($"Unexpected: {prep2}");
                        }

                        break;
                    case "since":
                        if (string.IsNullOrEmpty(prep2) && string.IsNullOrEmpty(date2))
                        {
                            end = DateTime.Now;
                        }
                        else
                        {
                            throw new Exception($"Unexpected: {prep2}");
                        }

                        break;
                }
            }
            else
            {
                if (!string.IsNullOrEmpty(prep2) && prep2 == "-")
                {
                    if (!string.IsNullOrEmpty(date2))
                    {
                        var endDate = ParseDate(date2);
                        end = endDate.Date;
                    }
                    else
                    {
                        throw new Exception("Expected: end date");
                    }
                }
            }

            end = end.AddDays(1).Subtract(TimeSpan.FromSeconds(1));

            if (start > end)
            {
                (start, end) = (end, start);
            }

            conditions.Add(new KeyValuePair<string, object?>(q, new object[] { start, end }));
        }
    }

    private static DateTime ParseDate(string text)
    {
        switch (text.ToLower())
        {
            case "today":
                return DateTime.Now;
            case "yesterday":
                return DateTime.Now.Subtract(TimeSpan.FromDays(1));
            default:
                var date = text.ToLower();
                var dateMatch = DateFormatRegex.Match(date);
                if (dateMatch.Success)
                {
                    return DateTime.Parse(date);
                }
                throw new Exception($"Unknown date format {text}");
        }
    }


}