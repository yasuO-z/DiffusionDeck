using System.Linq;
using DiffusionDeck.Common.Query;

namespace DiffusionDeck.Database;

public static class ComfyUIQueryBuilder
{


    public static (string Query, IEnumerable<object> Bindings) Parse(string? prompt, QueryOptions options)
    {
        var conditions = new List<KeyValuePair<string, object?>>();

        if (prompt is not null)
        {
            ParsePrompt(prompt, conditions);
        }

        var whereClause = string.Join(" AND ", conditions.Select(c => c.Key));

        var bindings = conditions.SelectMany(c =>
        {
            return c.Value switch
            {
                IEnumerable<object> orConditions => orConditions.Select(o => o),
                _ => [c.Value]
            };
        }).Where(o => o != null);

        string? properties = null;

        if (options.SearchNodes && options.ComfyQueryOptions.SearchProperties is { } searchProperties)
        {
            List<string> propertyList = [.. searchProperties];
            if (propertyList.Count > 0)
            {
                properties = string.Join(" OR ", propertyList.Select(_ => "(cmfyp.Name = ?)"));
                bindings = propertyList.Cast<object>().Concat(bindings);
            }
        }

        return (
            "SELECT cmfyn.ImageId AS Id FROM Node cmfyn " +
            "INNER JOIN NodeProperty cmfyp ON cmfyp.NodeId = cmfyn.Id " +
            "WHERE " +
            (properties is { Length: > 0 } ? $"( {properties} ) AND " : "") +
            $"{whereClause}",
            bindings
        );
    }

    private static void ParsePrompt(string prompt, List<KeyValuePair<string, object?>> conditions)
    {
        if (prompt.Trim().Length == 0)
        {
            conditions.Add(new KeyValuePair<string, object?>("(cmfyp.Value LIKE ? OR cmfyp.Value IS NULL)", "%%"));
            return;
        }

        var tokens = CSVParser.Parse(prompt);

        foreach (var token in tokens)
        {
            conditions.Add(new KeyValuePair<string, object?>("(cmfyp.Value LIKE ?)", $"%{token.Trim()}%"));
        }
    }

    public static bool IsEffectiveNodeFilter(NodeFilter? node)
    {
        return node?.IsActive is true
               && (!string.IsNullOrWhiteSpace(node.Node)
                   || !string.IsNullOrWhiteSpace(node.Property)
                   || !string.IsNullOrWhiteSpace(node.Value));
    }

    public static bool HasActiveNodeFilters(Filter? filter)
    {
        return filter?.NodeFilters != null && filter.NodeFilters.Any(IsEffectiveNodeFilter);
    }

    public static (string Query, IEnumerable<object> Bindings) Filter(Filter filter)
    {
        var queries = new List<string>();
        var bindings = new List<object>();

        var index = 0;

        foreach (var node in (filter.NodeFilters ?? []).Where(IsEffectiveNodeFilter))
        {
            var (localOperation, localQuery, localBindings) = ParseNode(node);
            if (index == 0)
            {
                if (localOperation == NodeOperation.EXCEPT)
                {
                    queries.Add($"SELECT Id FROM Image EXCEPT {localQuery}");
                }
                else
                {
                    queries.Add(localQuery);
                }
            }
            else
            {
                queries.Add($" {localOperation} {localQuery}");
            }

            bindings.AddRange(localBindings);
            index++;
        }

        var query = string.Concat(queries);

        return (query, bindings);
    }

    private static string EscapeLike(string input)
    {
        return input
            .Replace(@"\", @"\\")
            .Replace("%", @"\%")
            .Replace("_", @"\_");
    }

    private static (NodeOperation Operation, string Query, List<object> Bindings) ParseNode(NodeFilter node)
    {
        var whereParts = new List<string>();
        var bindings = new List<object>();

        var nodeName = node.Node?.Trim() ?? string.Empty;
        var propName = node.Property?.Trim() ?? string.Empty;
        var rawValue = node.Value?.Trim() ?? string.Empty;

        bool needsPropertyJoin = propName.Length > 0 || rawValue.Length > 0;

        if (nodeName.Length > 0)
        {
            if (nodeName.Contains('*'))
            {
                var pattern = EscapeLike(nodeName).Replace("*", "%");
                whereParts.Add(@"(cmfyn.Name LIKE ? ESCAPE '\')");
                bindings.Add(pattern);
            }
            else
            {
                whereParts.Add("(cmfyn.Name = ? COLLATE NOCASE)");
                bindings.Add(nodeName);
            }
        }

        if (propName.Length > 0)
        {
            if (propName.Contains('*'))
            {
                var pattern = EscapeLike(propName).Replace("*", "%");
                whereParts.Add(@"(cmfyp.Name LIKE ? ESCAPE '\')");
                bindings.Add(pattern);
            }
            else
            {
                whereParts.Add("(cmfyp.Name = ? COLLATE NOCASE)");
                bindings.Add(propName);
            }
        }

        if (rawValue.Length > 0)
        {
            switch (node.Comparison)
            {
                case NodeComparison.Contains:
                    whereParts.Add(@"(cmfyp.Value LIKE ? ESCAPE '\')");
                    bindings.Add($"%{EscapeLike(rawValue)}%");
                    break;
                case NodeComparison.StartsWith:
                    whereParts.Add(@"(cmfyp.Value LIKE ? ESCAPE '\')");
                    bindings.Add($"{EscapeLike(rawValue)}%");
                    break;
                case NodeComparison.EndsWith:
                    whereParts.Add(@"(cmfyp.Value LIKE ? ESCAPE '\')");
                    bindings.Add($"%{EscapeLike(rawValue)}");
                    break;
                case NodeComparison.Equals:
                    whereParts.Add("(cmfyp.Value = ? COLLATE NOCASE)");
                    bindings.Add(rawValue);
                    break;
            }
        }

        var joinClause = needsPropertyJoin
            ? "INNER JOIN NodeProperty cmfyp ON cmfyp.NodeId = cmfyn.Id "
            : string.Empty;

        var sql = $"SELECT DISTINCT cmfyn.ImageId AS Id FROM Node cmfyn {joinClause}WHERE {string.Join(" AND ", whereParts)}";

        return (node.Operation, sql, bindings);
    }
}