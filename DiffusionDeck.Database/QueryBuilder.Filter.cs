using DiffusionDeck.Common.Query;
using System.Globalization;
using System.Text.RegularExpressions;

namespace DiffusionDeck.Database
{
    public static partial class QueryBuilder
    {
        private static ICollection<Common.Model> _models = Array.Empty<Common.Model>();

        public static void SetModels(ICollection<Common.Model>? models)
        {
            _models = models ?? Array.Empty<Common.Model>();
        }

        public static (string WhereClause, IEnumerable<object> Bindings, IEnumerable<string> Joins) PreFilter(Filter filter)
        {
            var conditions = new List<KeyValuePair<string, object?>>();
            var joins = new List<string>();

            //if (HideNSFW && !filter.UseNSFW)
            //{
            //    conditions.Add(new KeyValuePair<string, object?>("(NSFW = ? OR NSFW IS NULL)", false));
            //    filter.UseNSFW = false;
            //}

            //if (HideDeleted && !filter.UseForDeletion)
            //{
            //    conditions.Add(new KeyValuePair<string, object?>("(ForDeletion = ?)", false));
            //    filter.UseForDeletion = false;
            //}

            //if (HideUnavailable && !filter.UseUnavailable)
            //{
            //    conditions.Add(new KeyValuePair<string, object?>("(Unavailable = ?)", false));
            //    filter.UseUnavailable = false;
            //}

            FilterAlbum(filter, conditions, joins);
            FilterFolder(filter, conditions, joins);
            FilterPath(filter, conditions);
            FilterDate(filter, conditions);
            FilterSeed(filter, conditions);
            FilterSteps(filter, conditions);
            FilterSampler(filter, conditions);
            FilterHash(filter, conditions);
            FilterModelName(filter, conditions);
            FilterCFG(filter, conditions);
            FilterSize(filter, conditions);
            FilterAestheticScore(filter, conditions);
            FilterRating(filter, conditions);
            FilterHypernet(filter, conditions);
            FilterHypernetStrength(filter, conditions);
            FilterFavorite(filter, conditions);
            FilterForDeletion(filter, conditions);
            FilterType(filter, conditions);
            FilterNSFW(filter, conditions);
            FilterNoMetadata(filter, conditions);
            FilterInAlbum(filter, conditions);
            FilterUnavailable(filter, conditions);

            //FilterNegativePrompt(filter, conditions);
            //FilterPrompt(filter, conditions);

            //FilterNegativePromptEx(filter, conditions);
            //FilterPromptEx(filter, conditions);

            return (string.Join(" AND ", conditions.Select(c => c.Key)),
                conditions.SelectMany(c =>
                {
                    return c.Value switch
                    {
                        IEnumerable<object> orConditions => orConditions.Select(o => o),
                        _ => [c.Value]
                    };
                }).Where(o => o != null),
                joins);
        }

        public static (string WhereClause, IEnumerable<object> Bindings, IEnumerable<string> Joins) Filter(Filter filter)
        {
            var conditions = new List<KeyValuePair<string, object?>>();
            var joins = new List<string>();

            //if (HideNSFW && !filter.UseNSFW)
            //{
            //    conditions.Add(new KeyValuePair<string, object?>("(NSFW = ? OR NSFW IS NULL)", false));
            //    filter.UseNSFW = false;
            //}

            //if (HideDeleted && !filter.UseForDeletion)
            //{
            //    conditions.Add(new KeyValuePair<string, object?>("(ForDeletion = ?)", false));
            //    filter.UseForDeletion = false;
            //}

            //if (HideUnavailable && !filter.UseUnavailable)
            //{
            //    conditions.Add(new KeyValuePair<string, object?>("(Unavailable = ?)", false));
            //    filter.UseUnavailable = false;
            //}

            //FilterAlbum(filter, conditions, joins);
            //FilterFolder(filter, conditions, joins);
            //FilterPath(filter, conditions);
            //FilterDate(filter, conditions);
            //FilterSeed(filter, conditions);
            //FilterSteps(filter, conditions);
            //FilterSampler(filter, conditions);
            //FilterHash(filter, conditions);
            //FilterModelName(filter, conditions);
            //FilterCFG(filter, conditions);
            //FilterSize(filter, conditions);
            //FilterAestheticScore(filter, conditions);
            //FilterRating(filter, conditions);
            //FilterHypernet(filter, conditions);
            //FilterHypernetStrength(filter, conditions);
            //FilterFavorite(filter, conditions);
            //FilterForDeletion(filter, conditions);
            //FilterNSFW(filter, conditions);
            //FilterNoMetadata(filter, conditions);
            //FilterInAlbum(filter, conditions);
            //FilterUnavailable(filter, conditions);

            FilterNegativePrompt(filter, conditions);
            FilterPrompt(filter, conditions);

            FilterNegativePromptEx(filter, conditions);
            FilterPromptEx(filter, conditions);

            return (string.Join(" AND ", conditions.Select(c => c.Key)),
                conditions.SelectMany(c =>
                {
                    return c.Value switch
                    {
                        IEnumerable<object> orConditions => orConditions.Select(o => o),
                        _ => [c.Value]
                    };
                }).Where(o => o != null),
                joins);
        }


        private static void FilterFolder(Filter filter, List<KeyValuePair<string, object?>> conditions, List<string> joins)
        {
            if (filter.UseFolder)
            {
                var value = filter.Folder;
                conditions.Add(new KeyValuePair<string, object?>("(Folder.Path = ?)", value));
                joins.Add("INNER JOIN Folder ON Folder.Id = m1.FolderId");
            }
        }


        private static void FilterAlbum(Filter filter, List<KeyValuePair<string, object?>> conditions, List<string> joins)
        {

            if (filter.UseAlbum)
            {
                var value = filter.Album;
                conditions.Add(new KeyValuePair<string, object?>("(Album.Name = ?)", value));
                joins.Add("INNER JOIN AlbumImage ON m1.Id = AlbumImage.ImageId");
                joins.Add("INNER JOIN Album ON AlbumImage.AlbumId = Album.Id");
            }
        }

        private static void FilterPath(Filter filter, List<KeyValuePair<string, object?>> conditions)
        {
            if (filter.UsePath)
            {
                if (!string.IsNullOrWhiteSpace(filter.Path))
                {
                    var value = filter.Path.Trim();
                    var pattern = (value.Contains('*') || value.Contains('%'))
                        ? value.Replace("*", "%")
                        : $"%{value}%";
                    conditions.Add(new KeyValuePair<string, object?>("(m1.Path LIKE ?)", pattern));
                }
            }
        }

        private static void FilterForDeletion(Filter filter, List<KeyValuePair<string, object?>> conditions)
        {
            if (filter.UseForDeletion)
            {
                var value = filter.ForDeletion;

                conditions.Add(new KeyValuePair<string, object?>("(ForDeletion = ?)", value));

            }
        }

        private static void FilterType(Filter filter, List<KeyValuePair<string, object?>> conditions)
        {
            if (filter.UseTypes && filter.Types is { Count: > 0 })
            {
                var orConditions = new List<KeyValuePair<string, object?>>();

                foreach (var filterType in filter.Types)
                {
                    orConditions.Add(new KeyValuePair<string, object?>("(Type = ?)", filterType));
                }

                var keys = string.Join(" OR ", orConditions.Select(c => c.Key));
                var values = orConditions.Select(c => c.Value);

                conditions.Add(new KeyValuePair<string, object?>($"({keys})", values));
            }
        }

        private static void FilterNSFW(Filter filter, List<KeyValuePair<string, object?>> conditions)
        {
            if (filter.UseNSFW)
            {
                var value = filter.NSFW;

                conditions.Add(new KeyValuePair<string, object?>("(NSFW = ?)", value));
                return;
            }

            if (HideNSFW)
            {
                conditions.Add(new KeyValuePair<string, object?>("(NSFW = ? OR NSFW IS NULL)", false));
            }

            //return false;
        }

        private static void FilterNoMetadata(Filter filter, List<KeyValuePair<string, object?>> conditions)
        {
            if (filter.UseNoMetadata)
            {
                var value = filter.NoMetadata;

                conditions.Add(new KeyValuePair<string, object?>("(NoMetadata = ?)", value));
            }
        }

        private static void FilterFavorite(Filter filter, List<KeyValuePair<string, object?>> conditions)
        {
            if (filter.UseFavorite)
            {
                var value = filter.Favorite;

                conditions.Add(new KeyValuePair<string, object?>("(Favorite = ?)", value));

            }
        }

        private static void FilterHypernet(Filter filter, List<KeyValuePair<string, object?>> conditions)
        {
            if (filter.UseHyperNet)
            {
                var match = HypernetRegex().Match("hypernet: " + filter.HyperNet);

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


        private static void FilterHypernetStrength(Filter filter, List<KeyValuePair<string, object?>> conditions)
        {
            if (filter.UseHyperNetStr)
            {
                var oper = filter.HyperNetStrOp;

                conditions.Add(new KeyValuePair<string, object?>($"(HyperNetworkStrength {oper} ?)", filter.HyperNetStr));
            }
        }

        private static void FilterAestheticScore(Filter filter, List<KeyValuePair<string, object?>> conditions)
        {
            if (filter.UseAestheticScore)
            {
                if (filter.NoAestheticScore)
                {
                    conditions.Add(new KeyValuePair<string, object?>("(AestheticScore IS NULL)", null));
                }
                else
                {
                    var oper = filter.AestheticScoreOp;
                    if (oper is { Length: > 0 } && filter.AestheticScore.HasValue)
                    {
                        conditions.Add(new KeyValuePair<string, object?>($"(AestheticScore {oper} ?)", filter.AestheticScore));
                    }
                }
            }
        }


        private static void FilterRating(Filter filter, List<KeyValuePair<string, object?>> conditions)
        {
            if (filter.UseRating)
            {
                if (filter.Unrated)
                {
                    conditions.Add(new KeyValuePair<string, object?>("(Rating IS NULL)", null));
                }
                else
                {
                    var oper = filter.RatingOp;
                    if (oper is { Length: > 0 } && filter.Rating.HasValue)
                    {
                        conditions.Add(new KeyValuePair<string, object?>($"(Rating {oper} ?)", filter.Rating));
                    }
                }
            }
        }

        private static void FilterNegativePrompt(Filter filter, List<KeyValuePair<string, object?>> conditions)
        {
            if (filter.UseNegativePrompt && !string.IsNullOrWhiteSpace(filter.NegativePrompt))
            {
                var value = filter.NegativePrompt;

                var tokens = CSVParser.Parse(value);

                foreach (var token in tokens)
                {
                    var t = token.Trim();
                    if (t.Length > 0)
                    {
                        conditions.Add(new KeyValuePair<string, object?>("(NegativePrompt LIKE ?)", $"%{t}%"));
                    }
                }
            }
        }

        private static void FilterNegativePromptEx(Filter filter, List<KeyValuePair<string, object?>> conditions)
        {
            if (filter.UseNegativePromptEx && !string.IsNullOrWhiteSpace(filter.NegativePromptEx))
            {
                var value = filter.NegativePromptEx;

                var tokens = CSVParser.Parse(value);

                foreach (var token in tokens)
                {
                    var t = token.Trim();
                    if (t.Length > 0)
                    {
                        conditions.Add(new KeyValuePair<string, object?>("(NegativePrompt IS NULL OR NegativePrompt NOT LIKE ?)", $"%{t}%"));
                    }
                }
            }
        }

        private static void FilterPrompt(Filter filter, List<KeyValuePair<string, object?>> conditions)
        {
            if (filter.UsePrompt)
            {
                if (string.IsNullOrWhiteSpace(filter.Prompt))
                {
                    conditions.Add(new KeyValuePair<string, object?>("(Prompt LIKE ? OR Prompt IS NULL)", "%%"));
                    return;
                }

                var tokens = CSVParser.Parse(filter.Prompt);

                foreach (var token in tokens)
                {
                    conditions.Add(new KeyValuePair<string, object?>("(Prompt LIKE ?)", $"%{token.Trim()}%"));
                }
            }
        }

        private static void FilterPromptEx(Filter filter, List<KeyValuePair<string, object?>> conditions)
        {
            if (filter.UsePromptEx && !string.IsNullOrWhiteSpace(filter.PromptEx))
            {
                var tokens = CSVParser.Parse(filter.PromptEx);

                foreach (var token in tokens)
                {
                    var t = token.Trim();
                    if (t.Length > 0)
                    {
                        conditions.Add(new KeyValuePair<string, object?>("(Prompt IS NULL OR Prompt NOT LIKE ?)", $"%{t}%"));
                    }
                }
            }
        }

        private static void AddNumericExprCondition(string column, string? raw, bool allowFloat, List<KeyValuePair<string, object?>> conditions)
        {
            if (string.IsNullOrWhiteSpace(raw)) return;
            var parts = raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var orConditions = new List<KeyValuePair<string, object?>>();

            foreach (var part in parts)
            {
                // Range: min-max (e.g. 20-40 or 5.5-8.5)
                var dashIdx = part.IndexOf('-', 1);
                if (dashIdx > 0 && !part.StartsWith(">") && !part.StartsWith("<") && !part.StartsWith("="))
                {
                    var left = part[..dashIdx].Trim();
                    var right = part[(dashIdx + 1)..].Trim();
                    if (allowFloat)
                    {
                        if (float.TryParse(left, NumberStyles.Float, CultureInfo.InvariantCulture, out var lo) &&
                            float.TryParse(right, NumberStyles.Float, CultureInfo.InvariantCulture, out var hi))
                        {
                            if (lo > hi) (lo, hi) = (hi, lo);
                            orConditions.Add(new KeyValuePair<string, object?>($"({column} BETWEEN ? AND ?)", new object[] { lo, hi }));
                            continue;
                        }
                    }
                    else
                    {
                        if (int.TryParse(left, NumberStyles.Integer, CultureInfo.InvariantCulture, out var lo) &&
                            int.TryParse(right, NumberStyles.Integer, CultureInfo.InvariantCulture, out var hi))
                        {
                            if (lo > hi) (lo, hi) = (hi, lo);
                            orConditions.Add(new KeyValuePair<string, object?>($"({column} BETWEEN ? AND ?)", new object[] { lo, hi }));
                            continue;
                        }
                    }
                }

                var op = "=";
                var numText = part;
                if (part.StartsWith(">=")) { op = ">="; numText = part[2..].Trim(); }
                else if (part.StartsWith("<=")) { op = "<="; numText = part[2..].Trim(); }
                else if (part.StartsWith("!=")) { op = "!="; numText = part[2..].Trim(); }
                else if (part.StartsWith(">")) { op = ">"; numText = part[1..].Trim(); }
                else if (part.StartsWith("<")) { op = "<"; numText = part[1..].Trim(); }
                else if (part.StartsWith("=")) { op = "="; numText = part[1..].Trim(); }

                if (allowFloat)
                {
                    if (float.TryParse(numText, NumberStyles.Float, CultureInfo.InvariantCulture, out var val))
                    {
                        orConditions.Add(new KeyValuePair<string, object?>($"({column} {op} ?)", val));
                    }
                }
                else
                {
                    if (int.TryParse(numText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var val))
                    {
                        orConditions.Add(new KeyValuePair<string, object?>($"({column} {op} ?)", val));
                    }
                }
            }

            if (orConditions.Count > 0)
            {
                var keys = string.Join(" OR ", orConditions.Select(c => c.Key));
                var values = orConditions.SelectMany(c => c.Value is IEnumerable<object> seq ? seq : [c.Value]);
                conditions.Add(new KeyValuePair<string, object?>($"({keys})", values));
            }
        }

        private static void FilterSize(Filter filter, List<KeyValuePair<string, object?>> conditions)
        {
            if (filter.UseSize)
            {
                switch (filter.SizeOp)
                {
                    case "pixels":
                        AddNumericExprCondition("Height", filter.Height, allowFloat: false, conditions);
                        AddNumericExprCondition("Width", filter.Width, allowFloat: false, conditions);
                        break;

                    case "ratio":
                        if (double.TryParse(filter.Width, NumberStyles.Float, CultureInfo.InvariantCulture, out var rw) && rw > 0 &&
                            double.TryParse(filter.Height, NumberStyles.Float, CultureInfo.InvariantCulture, out var rh) && rh > 0)
                        {
                            var targetRatio = rw / rh;
                            conditions.Add(new KeyValuePair<string, object?>(
                                "(Width > 0 AND Height > 0 AND ABS((CAST(Width AS REAL) / CAST(Height AS REAL)) - ?) < 0.015)", targetRatio));
                        }
                        break;

                    case "landscape":
                        conditions.Add(new KeyValuePair<string, object?>("(Width > 0 AND Height > 0 AND Width > Height)", null));
                        break;

                    case "portrait":
                        conditions.Add(new KeyValuePair<string, object?>("(Width > 0 AND Height > 0 AND Width < Height)", null));
                        break;

                    case "square":
                        conditions.Add(new KeyValuePair<string, object?>("(Width > 0 AND Height > 0 AND Width = Height)", null));
                        break;
                }
            }
        }

        private static void FilterCFG(Filter filter, List<KeyValuePair<string, object?>> conditions)
        {
            if (filter.UseCFGScale && !string.IsNullOrWhiteSpace(filter.CFGScale))
            {
                AddNumericExprCondition("CFGScale", filter.CFGScale, allowFloat: true, conditions);
            }
        }

        private static void FilterHash(Filter filter, List<KeyValuePair<string, object?>> conditions)
        {
            if (filter.UseModelHash)
            {
                var match = HashRegex().Match("model_hash: " + filter.ModelHash);

                if (match.Success)
                {
                    var orConditions = new List<KeyValuePair<string, object?>>();

                    for (var i = 1; i < match.Groups.Count; i++)
                    {
                        if (match.Groups[i].Value.Length > 0)
                        {
                            orConditions.Add(new KeyValuePair<string, object?>("(ModelHash = ? COLLATE NOCASE)", match.Groups[i].Value));
                        }
                    }

                    var keys = string.Join(" OR ", orConditions.Select(c => c.Key));
                    var values = orConditions.Select(c => c.Value);

                    conditions.Add(new KeyValuePair<string, object?>($"({keys})", values));
                }

            }
        }

        private static void FilterModelName(Filter filter, List<KeyValuePair<string, object?>> conditions)
        {
            if (filter.UseModelName && !string.IsNullOrWhiteSpace(filter.ModelName))
            {
                var orConditions = new List<KeyValuePair<string, object?>>();

                var names = filter.ModelName.Split([','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

                foreach (var name in names)
                {
                    if (_models != null)
                    {
                        foreach (var model in _models)
                        {
                            if (model.Filename.Contains(name, StringComparison.InvariantCultureIgnoreCase))
                            {
                                orConditions.Add(new KeyValuePair<string, object?>("(ModelHash = ? COLLATE NOCASE)", model.Hash));
                                if (!string.IsNullOrEmpty(model.SHA256))
                                {
                                    var shortHash = model.SHA256.Length > 10 ? model.SHA256[..10] : model.SHA256;
                                    orConditions.Add(new KeyValuePair<string, object?>("(ModelHash = ? COLLATE NOCASE)", shortHash));
                                }
                            }
                        }
                    }

                    var pattern = (name.Contains('*') || name.Contains('%'))
                        ? name.Replace("*", "%")
                        : $"%{name}%";
                    orConditions.Add(new KeyValuePair<string, object?>("(Model LIKE ?)", pattern));
                }

                if (orConditions.Count > 0)
                {
                    var keys = string.Join(" OR ", orConditions.Select(c => c.Key));
                    var values = orConditions.Select(c => c.Value);

                    conditions.Add(new KeyValuePair<string, object?>($"({keys})", values));
                }
            }
        }

        private static void FilterSampler(Filter filter, List<KeyValuePair<string, object?>> conditions)
        {
            if (filter.UseSampler && !string.IsNullOrWhiteSpace(filter.Sampler))
            {
                var samplerList = filter.Sampler.Split([','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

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
            }
        }

        private static void FilterSteps(Filter filter, List<KeyValuePair<string, object?>> conditions)
        {
            if (filter.UseSteps && !string.IsNullOrWhiteSpace(filter.Steps))
            {
                AddNumericExprCondition("Steps", filter.Steps, allowFloat: false, conditions);
            }
        }

        private static void FilterSeed(Filter filter, List<KeyValuePair<string, object?>> conditions)
        {
            if (filter.UseSeed)
            {
                if (string.IsNullOrEmpty(filter.SeedStart))
                {
                    return;
                }
                if (!string.IsNullOrEmpty(filter.SeedEnd))
                {
                    conditions.Add(new KeyValuePair<string, object?>("(Seed BETWEEN ? AND ?)", new object[] { filter.SeedStart, filter.SeedEnd }));
                }
                else
                {
                    if (filter.SeedStart.Contains("?") || filter.SeedStart.Contains("*"))
                    {
                        conditions.Add(new KeyValuePair<string, object?>("(Seed LIKE ?)", filter.SeedStart.Replace("*", "%")));
                        return;
                    }

                    conditions.Add(new KeyValuePair<string, object?>("(Seed = ?)", filter.SeedStart));
                }
            }
        }

        private static void FilterInAlbum(Filter filter, List<KeyValuePair<string, object?>> conditions)
        {
            if (filter.UseInAlbum)
            {
                var value = filter.InAlbum;

                if (value)
                {
                    conditions.Add(new KeyValuePair<string, object?>("(SELECT COUNT(1) FROM AlbumImage WHERE ImageId = m1.Id) > 0", null));
                }
                else
                {
                    conditions.Add(new KeyValuePair<string, object?>("(SELECT COUNT(1) FROM AlbumImage WHERE ImageId = m1.Id) = 0", null));
                }
            }
        }

        private static void FilterUnavailable(Filter filter, List<KeyValuePair<string, object?>> conditions)
        {
            if (filter.UseUnavailable)
            {
                var value = filter.Unavailable;

                if (value)
                {
                    conditions.Add(new KeyValuePair<string, object?>("(Unavailable = 1)", null));
                }
                else
                {
                    conditions.Add(new KeyValuePair<string, object?>("(Unavailable = 0 OR Unavailable IS NULL)", null));
                }
            }
        }

        private static void FilterDate(Filter filter, List<KeyValuePair<string, object?>> conditions)
        {
            if (filter.UseCreationDate && (filter.Start.HasValue || filter.End.HasValue))
            {
                if (filter.Start.HasValue && filter.End.HasValue)
                {
                    var start = filter.Start.Value.Date;
                    var end = filter.End.Value.Date.AddDays(1).AddSeconds(-1);
                    if (start > end)
                    {
                        (start, end) = (filter.End.Value.Date, filter.Start.Value.Date.AddDays(1).AddSeconds(-1));
                    }
                    conditions.Add(new KeyValuePair<string, object?>("(CreatedDate BETWEEN ? AND ?)", new object[] { start, end }));
                }
                else if (filter.Start.HasValue)
                {
                    conditions.Add(new KeyValuePair<string, object?>("(CreatedDate >= ?)", filter.Start.Value.Date));
                }
                else if (filter.End.HasValue)
                {
                    conditions.Add(new KeyValuePair<string, object?>("(CreatedDate <= ?)", filter.End.Value.Date.AddDays(1).AddSeconds(-1)));
                }
            }
        }

        //private static DateTime FilterDate(string text)
        //{
        //    switch (text.ToLower())
        //    {
        //        case "today":
        //            return DateTime.Now;
        //        case "yesterday":
        //            return DateTime.Now.Subtract(TimeSpan.FromDays(1));
        //        default:
        //            var date = text.ToLower();
        //            var dateMatch = DateFormatRegex.Match(date);
        //            if (dateMatch.Success)
        //            {
        //                return DateTime.Filter(date);
        //            }
        //            throw new Exception($"Unknown date format {text}");
        //    }
        //}
    }
}
