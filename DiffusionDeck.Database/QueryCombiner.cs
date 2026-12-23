using System.Net.Sockets;
using DiffusionDeck.Common;
using DiffusionDeck.Common.Query;

namespace DiffusionDeck.Database;

public static class QueryCombiner
{
    public static string GetInitialWhereClause(string imageAlias, QueryOptions options)
    {

        var whereClauses = new List<string>();

        if (options.HideNSFW && options.Filter?.UseNSFW is not true)
        {
            whereClauses.Add($"({imageAlias}.NSFW = 0 OR {imageAlias}.NSFW IS NULL)");
        }

        if (options.SearchView != SearchView.Deleted && options.HideDeleted && options.Filter?.UseForDeletion is not true)
        {
            whereClauses.Add($"({imageAlias}.ForDeletion = 0)");
        }

        if (options.SearchView != SearchView.Unavailable && options.HideUnavailable && options.Filter?.UseUnavailable is not true)
        {
            whereClauses.Add($"({imageAlias}.Unavailable = 0)");
        }

        var whereExpression = string.Join(" AND ", whereClauses);

        return whereClauses.Count > 0 ? $"{whereExpression}" : "";
    }


    public static (string Query, IEnumerable<object> Bindings) ParseEx(QueryOptions options)
    {
        if (options.Filter?.IsEmpty is false)
        {
            var filtered = Filter(options.Filter, options);
            if (!string.IsNullOrWhiteSpace(options.Query))
            {
                var (query, bindings) = Parse(options);
                return ($"SELECT Id FROM ({filtered.Query}) INTERSECT SELECT Id FROM ({query})",
                    filtered.Bindings.Concat(bindings));
            }
            return filtered;
        }
        else
        {
            return Parse(options);
        }
    }

    public static (string Query, IEnumerable<object> Bindings) SearchRawData(string prompt, string query, IEnumerable<object> bindings, QueryOptions options)
    {
        if (prompt is { Length: > 0 } && options.SearchRawData)
        {
            var conditions = new List<KeyValuePair<string, object?>>();

            var tokens = CSVParser.Parse(prompt);

            foreach (var token in tokens)
            {
                conditions.Add(new KeyValuePair<string, object?>("(Workflow LIKE ?)", $"%{token.Trim()}%"));
            }

            var whereClause = string.Join(" AND ", conditions.Select(c => c.Key));
            var pbindings = conditions.SelectMany(c =>
            {
                return c.Value switch
                {
                    IEnumerable<object> orConditions => orConditions.Select(o => o),
                    _ => [c.Value]
                };
            }).Where(o => o != null);

            var q = $"SELECT m1.Id FROM Image m1 WHERE {whereClause}";

            query = $"{query} UNION {q}";

            bindings = bindings.Concat(pbindings);

            return (query, bindings);
        }

        return (query, bindings);
    }

    public static bool TryBuildDirectQuery(
        QueryOptions options,
        string imageAlias,
        out string joinClause,
        out string whereClause,
        out List<object> bindings)
    {
        joinClause = string.Empty;
        whereClause = string.Empty;
        bindings = [];

        if (options.Filter?.IsEmpty is false)
        {
            return false;
        }

        if (options.Models is { Count: > 0 })
        {
            return false;
        }

        var whereClauses = new List<string>();

        if (!string.IsNullOrWhiteSpace(options.Query))
        {
            var trimmed = options.Query.Trim();
            if (trimmed.StartsWith("type:", StringComparison.OrdinalIgnoreCase))
            {
                var typeValue = trimmed[5..].Trim();
                if (string.Equals(typeValue, "video", StringComparison.OrdinalIgnoreCase))
                {
                    whereClauses.Add($"({imageAlias}.Type = ?)");
                    bindings.Add((int)ImageType.Video);
                }
                else if (string.Equals(typeValue, "image", StringComparison.OrdinalIgnoreCase))
                {
                    whereClauses.Add($"({imageAlias}.Type = ?)");
                    bindings.Add((int)ImageType.Image);
                }
                else
                {
                    return false;
                }
            }
            else
            {
                return false;
            }
        }

        switch (options.SearchView)
        {
            case SearchView.Search:
                break;
            case SearchView.Favorites:
                whereClauses.Add($"({imageAlias}.Favorite = 1)");
                break;
            case SearchView.Deleted:
                whereClauses.Add($"({imageAlias}.ForDeletion = 1)");
                break;
            case SearchView.Unavailable:
                whereClauses.Add($"({imageAlias}.Unavailable = 1)");
                break;
            case SearchView.Folder:
                if (string.IsNullOrWhiteSpace(options.Folder))
                {
                    return false;
                }
                joinClause = $"INNER JOIN Folder f ON f.Id = {imageAlias}.FolderId";
                whereClauses.Add("(f.Path = ?)");
                bindings.Add(options.Folder!);
                break;
            default:
                return false;
        }

        if (options.AlbumIds is { Count: > 0 })
        {
            var placeholders = string.Join(",", options.AlbumIds.Select(_ => "?"));
            whereClauses.Add($"EXISTS (SELECT 1 FROM AlbumImage ai WHERE ai.ImageId = {imageAlias}.Id AND ai.AlbumId IN ({placeholders}))");
            bindings.AddRange(options.AlbumIds.Cast<object>());
        }

        if (options.TagIds is { Count: > 0 })
        {
            switch (options.TagsMode)
            {
                case TagsMode.OR:
                {
                    var placeholders = string.Join(",", options.TagIds.Select(_ => "?"));
                    whereClauses.Add($"EXISTS (SELECT 1 FROM ImageTag it WHERE it.ImageId = {imageAlias}.Id AND it.TagId IN ({placeholders}))");
                    bindings.AddRange(options.TagIds.Cast<object>());
                    break;
                }
                case TagsMode.AND:
                {
                    foreach (var tagId in options.TagIds)
                    {
                        whereClauses.Add($"EXISTS (SELECT 1 FROM ImageTag it WHERE it.ImageId = {imageAlias}.Id AND it.TagId = ?)");
                        bindings.Add(tagId);
                    }
                    break;
                }
            }
        }

        var initialWhere = GetInitialWhereClause(imageAlias, options);
        if (initialWhere.Length > 0)
        {
            whereClauses.Add(initialWhere);
        }

        whereClause = string.Join(" AND ", whereClauses);
        return true;
    }

    public static (string Query, IEnumerable<object> Bindings) Parse(QueryOptions options)
    {
        var (rWhereClause, rBindings, rJoins, rTextPrompt) = QueryBuilder.ParseParameters(options.Query ?? string.Empty);
        var rJoinList = rJoins as ICollection<object> ?? [.. rJoins];
        var where0Clause = rWhereClause is { Length: > 0 } ? $" WHERE {rWhereClause}" : "";
        var query0 = $"SELECT m1.Id FROM Image m1 {string.Join(' ', rJoinList)} {where0Clause}";
        bool hasParamFilter = rWhereClause.Length > 0 || rJoinList.Count > 0;

        var (qWhereClause, qBindings, qJoins, qTextPrompt) = QueryBuilder.Parse(rTextPrompt);
        var qJoinList = qJoins as ICollection<object> ?? [.. qJoins];
        var where1Clause = qWhereClause is { Length: > 0 } ? $" WHERE {qWhereClause}" : "";
        var query = $"SELECT m1.Id FROM Image m1 {string.Join(' ', qJoinList)} {where1Clause}";
        var bindings = qBindings;

        bool hasRawSearch = qTextPrompt is { Length: > 0 } && options.SearchRawData;
        bool hasNodeSearch = qTextPrompt is { Length: > 0 } && (options.SearchAllProperties || options.SearchNodes);
        bool hasTextFilter = qWhereClause.Length > 0 || qJoinList.Count > 0 || hasRawSearch || hasNodeSearch;

        (query, bindings) = SearchRawData(qTextPrompt, query, bindings, options);

        if (hasNodeSearch)
        {
            var (pQuery, pBindings) = ComfyUIQueryBuilder.Parse(qTextPrompt, options);

            query += " UNION " +
                     $"{pQuery}";

            bindings = bindings.Concat(pBindings);
        }

        if (hasParamFilter && hasTextFilter)
        {
            query += " INTERSECT " +
                     $"{query0}";
            bindings = bindings.Concat(rBindings);
        }
        else if (hasParamFilter)
        {
            query = query0;
            bindings = rBindings;
        }

        ApplyFilters(ref query, ref bindings, options);

        return (query, bindings);
    }


    public static (string Query, IEnumerable<object> Bindings) Filter(Filter filter, QueryOptions options)
    {
        if (options.SearchView == SearchView.Deleted)
        {
            filter.UseForDeletion = false;
        }

        var (rWhereClause, rBindings, rJoins) = QueryBuilder.PreFilter(filter);
        var rJoinList = rJoins as ICollection<object> ?? [.. rJoins];
        var where0Clause = rWhereClause is { Length: > 0 } ? $" WHERE {rWhereClause}" : "";
        var query0 = $"SELECT m1.Id FROM Image m1 {string.Join(' ', rJoinList)} {where0Clause}";
        bool hasPreFilter = rWhereClause.Length > 0 || rJoinList.Count > 0;

        var (qWhereClause, qBindings, qJoins) = QueryBuilder.Filter(filter);
        var qJoinList = qJoins as ICollection<object> ?? [.. qJoins];
        var where1Clause = qWhereClause is { Length: > 0 } ? $" WHERE {qWhereClause}" : "";
        var query = $"SELECT m1.Id FROM Image m1 {string.Join(' ', qJoinList)} {where1Clause}";
        var bindings = qBindings;
        bool hasMainFilter = qWhereClause.Length > 0 || qJoinList.Count > 0;

        bool hasNodeFilters = ComfyUIQueryBuilder.HasActiveNodeFilters(filter);
        if (hasNodeFilters)
        {
            var (pQuery, pBindings) = ComfyUIQueryBuilder.Filter(filter);

            query = (hasMainFilter ? query + " INTERSECT " : "") +
                     $"SELECT Id FROM ({pQuery})";

            bindings = bindings.Concat(pBindings);
            hasMainFilter = true;
        }

        if (hasPreFilter && hasMainFilter)
        {
            query += " INTERSECT " +
                     $"{query0}";
            bindings = bindings.Concat(rBindings);
        }
        else if (hasPreFilter)
        {
            query = query0;
            bindings = rBindings;
        }

        ApplyFilters(ref query, ref bindings, options);

        return (query, bindings);
    }

    private static void ApplyFilters(ref string query, ref IEnumerable<object> bindings, QueryOptions options)
    {
        var filters = new List<string>();

        switch (options.SearchView)
        {
            case SearchView.Favorites:
                filters.Add("SELECT m1.Id FROM Image m1 WHERE m1.Favorite = 1");
                break;
            case SearchView.Deleted:
                filters.Add("SELECT m1.Id FROM Image m1 WHERE m1.ForDeletion = 1");
                break;
            case SearchView.Unavailable:
                filters.Add("SELECT m1.Id FROM Image m1 WHERE m1.Unavailable = 1");
                break;
        }

        if (options.AlbumIds is { Count: > 0 })
        {
            var placeholders = string.Join(",", options.AlbumIds.Select(a => "?"));
            filters.Add($"SELECT DISTINCT m1.Id FROM Image m1 INNER JOIN AlbumImage ai ON ai.ImageId = m1.Id INNER JOIN Album a ON a.Id = ai.AlbumId WHERE a.Id IN ({placeholders})");
            bindings = bindings.Concat(options.AlbumIds.Cast<object>());
        }

        if (options.TagIds is { Count: > 0 })
        {
            switch (options.TagsMode)
            {
                case TagsMode.OR:
                {
                    // OR
                    var placeholders = string.Join(",", options.TagIds.Select(a => "?"));
                    filters.Add($"SELECT DISTINCT m1.Id FROM Image m1 INNER JOIN ImageTag it ON it.ImageId = m1.Id INNER JOIN Tag t ON t.Id = it.TagId WHERE t.Id IN ({placeholders})");
                    bindings = bindings.Concat(options.TagIds.Cast<object>());
                    break;
                }
                case TagsMode.AND:
                {
                    foreach (var tagId in options.TagIds)
                    {
                        filters.Add("SELECT DISTINCT m1.Id FROM Image m1 INNER JOIN ImageTag it ON it.ImageId = m1.Id WHERE it.TagId = ?");
                        bindings = bindings.Append(tagId);
                    }
                    break;
                }
            }
        }

        if (options.Models is { Count: > 0 })
        {
            var orFilters = new List<string>();

            var hashes = options.Models.Where(d => !string.IsNullOrEmpty(d.Hash)).Select(d => d.Hash!).ToList();
            var hashPlaceholders = string.Join(",", hashes.Select(a => "?"));

            orFilters.Add($"SELECT m1.Id FROM Image m1 WHERE m1.ModelHash IN ({hashPlaceholders})");
            bindings = bindings.Concat(hashes);

            var names = options.Models.Where(d => !string.IsNullOrEmpty(d.Name)).Select(d => d.Name)
                .Except(hashes)
                .ToList();

            var namePlaceholders = string.Join(",", names.Select(a => "?"));

            orFilters.Add($"SELECT m1.Id FROM Image m1 WHERE m1.Model IN ({namePlaceholders})");
            bindings = bindings.Concat(names);

            var modelUnion = string.Join(" UNION ", orFilters.Select(d => $"{d}"));

            filters.Add($"SELECT Id FROM ({modelUnion})");
        }

        //if (options.FolderIds is { Count: > 0 })
        //{
        //    var folderIds = string.Join(",", options.FolderIds.Select(a => "?"));
        //    filters.Add($"SELECT m1.Id FROM Image m1 INNER JOIN Folder f ON f.Id = m1.FolderId WHERE f.Id IN ({folderIds})");
        //    bindings = bindings.Concat(options.AlbumIds.Cast<object>());
        //}

        if (options.SearchView == SearchView.Folder)
        {
            filters.Add("SELECT m1.Id FROM Image m1 INNER JOIN Folder f ON f.Id = m1.FolderId WHERE f.Path = ?");
            bindings = bindings.Concat([(object)options.Folder!]);
        }

        if (filters.Count > 0)
        {
            query = $"SELECT Id FROM ({query}) INTERSECT " + string.Join(" INTERSECT ", filters);
        }
    }

}