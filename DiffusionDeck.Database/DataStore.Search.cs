using DiffusionDeck.Common;
using DiffusionDeck.Common.Query;
using DiffusionDeck.Database.Models;
using System;

namespace DiffusionDeck.Database
{
    public class Paging
    {
        public int PageSize { get; set; }
        public int Offset { get; set; }
    }

    public class Sorting
    {
        public string SortBy { get; set; }
        public string SortDirection { get; set; }

        public Sorting(string sortBy, string sortDirection)
        {
            SortBy = sortBy switch
            {
                "Date Created" => nameof(Image.CreatedDate),
                "Last Viewed" => nameof(Image.ViewedDate),
                "Last Updated" => nameof(Image.TouchedDate),
                "Date Modified" => nameof(Image.ModifiedDate),
                "Rating" => nameof(Image.Rating),
                "Aesthetic Score" => nameof(Image.AestheticScore),
                "Prompt" => nameof(Image.Prompt),
                "Random" => "RANDOM()",
                "Name" => nameof(Image.FileName),
                "File Size" => nameof(Image.FileSize),
                _ => nameof(Image.CreatedDate),
            };

            SortDirection = sortDirection switch
            {
                "A-Z" => "ASC",
                "Z-A" => "DESC",
                _ => "DESC",
            };
        }

        public void Deconstruct(out string sortBy, out string sortDir)
        {
            sortBy = SortBy;
            sortDir = SortDirection;
        }
    }

    public partial class DataStore
    {
        public class LibraryModelUsage
        {
            public string? Name { get; set; }
            public string? Hash { get; set; }
            public int ImageCount { get; set; }
            public string Source { get; set; } = "Metadata";
        }

        public List<LibraryModelUsage> GetLibraryModels(bool hideNsfw, bool hideDeleted, bool hideUnavailable)
        {
            using var db = OpenConnection();
            var visWhere = BuildImageVisibilityWhere("i", hideNsfw, hideDeleted, hideUnavailable);
            var visAnd = string.IsNullOrEmpty(visWhere) ? string.Empty : $" AND {visWhere}";

            var metaRows = db.Query<LibraryModelUsage>($@"
SELECT TRIM(i.Model) AS Name, TRIM(i.ModelHash) AS Hash, COUNT(*) AS ImageCount, 'Metadata' AS Source
FROM {nameof(Image)} i
WHERE (COALESCE(TRIM(i.Model), '') != '' OR COALESCE(TRIM(i.ModelHash), '') != ''){visAnd}
GROUP BY TRIM(i.Model), TRIM(i.ModelHash)
ORDER BY ImageCount DESC");

            var comfyRows = db.Query<LibraryModelUsage>($@"
SELECT TRIM(np.Value) AS Name, '' AS Hash, COUNT(DISTINCT n.ImageId) AS ImageCount, 'ComfyUI' AS Source
FROM {nameof(NodeProperty)} np
INNER JOIN {nameof(Node)} n ON n.Id = np.NodeId
INNER JOIN {nameof(Image)} i ON i.Id = n.ImageId
WHERE LOWER(np.Name) IN ('ckpt_name', 'unet_name', 'model_name', 'lora_name')
  AND np.Value IS NOT NULL
  AND LENGTH(TRIM(np.Value)) > 0{visAnd}
GROUP BY TRIM(np.Value)
ORDER BY ImageCount DESC");

            db.Close();

            return [.. metaRows.Concat(comfyRows)
                .OrderByDescending(m => m.ImageCount)
                .ThenBy(m => m.Name ?? m.Hash, StringComparer.OrdinalIgnoreCase)];
        }

        public int GetTotal()
        {
            using var db = OpenConnection();

            const string query = "SELECT COUNT(*) FROM Image";

            var count = db.ExecuteScalar<int>(query + GetInitialWhereClause());

            db.Close();

            return count;
        }

        private string GetInitialWhereClause(bool forceDeleted = false)
        {

            var whereClauses = new List<string>();

            if (QueryBuilder.HideNSFW)
            {
                whereClauses.Add("(NSFW = 0 OR NSFW IS NULL)");
            }

            if (forceDeleted)
            {
                whereClauses.Add("ForDeletion = 1");
            }
            else if (QueryBuilder.HideDeleted)
            {
                whereClauses.Add("ForDeletion = 0");
            }

            if (QueryBuilder.HideUnavailable)
            {
                whereClauses.Add("(Unavailable = 0)");
            }

            var whereExpression = string.Join(" AND ", whereClauses);

            return whereClauses.Count > 0 ? $" WHERE {whereExpression}" : "";
        }

        public class ImageThumbnailInfo
        {
            public int Id { get; set; }
            public int RootFolderId { get; set; }
            public string Path { get; set; } = string.Empty;
            public ImageType Type { get; set; }
            public DateTime ModifiedDate { get; set; }
            public long FileSize { get; set; }
            public bool Unavailable { get; set; }
        }

        public ImageThumbnailInfo? GetImageThumbnailInfo(int id)
        {
            var (db, gen) = RentReadonlyConnection();
            bool faulted = false;
            try
            {
                return db.FindWithQuery<ImageThumbnailInfo>(
                    "SELECT Id, RootFolderId, Path, Type, ModifiedDate, FileSize, Unavailable FROM Image WHERE Id = ? LIMIT 1",
                    id);
            }
            catch
            {
                faulted = true;
                throw;
            }
            finally
            {
                ReturnReadonlyConnection(db, gen, faulted);
            }
        }

        public string? GetFolderPath(int folderId)
        {
            if (folderId <= 0) return null;

            var (db, gen) = RentReadonlyConnection();
            bool faulted = false;
            try
            {
                return db.ExecuteScalar<string?>("SELECT Path FROM Folder WHERE Id = ? LIMIT 1", folderId);
            }
            catch
            {
                faulted = true;
                throw;
            }
            finally
            {
                ReturnReadonlyConnection(db, gen, faulted);
            }
        }

        public CountSize CountAndFileSizeEx(QueryOptions options)
        {
            var (db, gen) = RentReadonlyConnection();
            bool faulted = false;
            try
            {
                if (QueryCombiner.TryBuildDirectQuery(options, "main", out var directJoin, out var directWhere, out var directBindings))
                {
                    var directWhereSql = directWhere.Length > 0 ? $"WHERE {directWhere}" : "";
                    var directCountSize = db.Query<CountSize>(
                        $"SELECT COUNT(*) AS Total, COALESCE(SUM(main.FileSize), 0) AS Size FROM Image main {directJoin} {directWhereSql}",
                        [.. directBindings]);
                    return directCountSize[0];
                }

                var q = QueryCombiner.ParseEx(options);
                var whereClause = QueryCombiner.GetInitialWhereClause("main", options);
                var join = $"INNER JOIN ({q.Query}) sub ON main.Id = sub.Id";
                var where = whereClause.Length > 0 ? $"WHERE {whereClause}" : "";
                var countSize = db.Query<CountSize>(
                    $"SELECT COUNT(*) AS Total, COALESCE(SUM(main.FileSize), 0) AS Size FROM Image main {join} {where}",
                    [.. q.Bindings]);
                return countSize[0];
            }
            catch
            {
                faulted = true;
                throw;
            }
            finally
            {
                ReturnReadonlyConnection(db, gen, faulted);
            }
        }

        public Image GetImage(int id)
        {
            var db = OpenReadonlyConnection();

            return db.FindWithQuery<Image>("SELECT Image.* FROM Image WHERE Id = ?", id);
        }

        public IEnumerable<Album> GetImageAlbums(int id)
        {
            var db = OpenReadonlyConnection();

            return db.Query<Album>("SELECT Album.* FROM Image INNER JOIN AlbumImage ON AlbumImage.ImageId = Image.Id INNER JOIN Album ON AlbumImage.AlbumId = Album.Id WHERE Image.Id = ?", id);
        }

        public IEnumerable<Album> GetImageAlbums(IEnumerable<int> ids)
        {
            using var db = OpenConnection();

            lock (_lock)
            {
                InsertIds(db, "SelectedIds", ids);

                return db.Query<Album>("SELECT DISTINCT Album.* FROM Image INNER JOIN AlbumImage ON AlbumImage.ImageId = Image.Id INNER JOIN Album ON AlbumImage.AlbumId = Album.Id WHERE Image.Id IN (SELECT Id FROM SelectedIds)");
            }
        }

        const string columns = "main.Favorite, main.ForDeletion, main.Rating, main.AestheticScore, main.CreatedDate, main.NSFW, main.HasError, main.Type";

        public List<ImageThumbnailInfo> SearchThumbnailInfosEx(QueryOptions options, Sorting sorting, Paging? paging = null)
        {
            var (db, gen) = RentReadonlyConnection();
            bool faulted = false;
            try
            {
                var (sortField, sortDir) = sorting;
                var orderByExpr = sortField == "RANDOM()" ? "RANDOM()" : $"main.{sortField}";
                var page = paging != null ? " LIMIT ? OFFSET ?" : "";
                const string thumbColumns = "main.Id, main.RootFolderId, main.Path, main.Type, main.ModifiedDate, main.FileSize, main.Unavailable";

                if (QueryCombiner.TryBuildDirectQuery(options, "main", out var directJoin, out var directWhere, out var directBindings))
                {
                    if (paging != null)
                    {
                        directBindings.Add(paging.PageSize);
                        directBindings.Add(paging.Offset);
                    }

                    var directWhereSql = directWhere.Length > 0 ? $"WHERE {directWhere}" : "";
                    return db.Query<ImageThumbnailInfo>(
                        $"SELECT {thumbColumns} FROM Image main {directJoin} {directWhereSql} ORDER BY {orderByExpr} {sortDir}{page}",
                        [.. directBindings]);
                }

                var q = QueryCombiner.ParseEx(options);
                var whereClause = QueryCombiner.GetInitialWhereClause("main", options);
                var join = $"INNER JOIN ({q.Query}) sub ON main.Id = sub.Id";
                var where = whereClause.Length > 0 ? $"WHERE {whereClause}" : "";
                var bindings = paging != null
                    ? q.Bindings.Concat([paging.PageSize, paging.Offset])
                    : q.Bindings;

                return db.Query<ImageThumbnailInfo>(
                    $"SELECT {thumbColumns} FROM Image main {join} {where} ORDER BY {orderByExpr} {sortDir}{page}",
                    [.. bindings]);
            }
            catch
            {
                faulted = true;
                throw;
            }
            finally
            {
                ReturnReadonlyConnection(db, gen, faulted);
            }
        }

        public IEnumerable<ImageView> SearchEx(QueryOptions options, Sorting sorting, Paging? paging = null)
        {
            var (db, gen) = RentReadonlyConnection();
            bool faulted = false;
            try
            {
                var (sortField, sortDir) = sorting;
                var orderByExpr = sortField == "RANDOM()" ? "RANDOM()" : $"main.{sortField}";
                var page = paging != null ? " LIMIT ? OFFSET ?" : "";

                if (QueryCombiner.TryBuildDirectQuery(options, "main", out var directJoin, out var directWhere, out var directBindings))
                {
                    if (paging != null)
                    {
                        directBindings.Add(paging.PageSize);
                        directBindings.Add(paging.Offset);
                    }

                    var directWhereSql = directWhere.Length > 0 ? $"WHERE {directWhere}" : "";
                    return db.Query<ImageView>(
                        $"SELECT main.Id, main.Path, {columns}, (SELECT COUNT(1) FROM AlbumImage WHERE ImageId = main.Id) AS AlbumCount FROM Image main {directJoin} {directWhereSql} ORDER BY {orderByExpr} {sortDir}{page}",
                        [.. directBindings]);
                }

                var q = QueryCombiner.ParseEx(options);
                var whereClause = QueryCombiner.GetInitialWhereClause("main", options);
                var join = $"INNER JOIN ({q.Query}) sub ON main.Id = sub.Id";
                var where = whereClause.Length > 0 ? $"WHERE {whereClause}" : "";
                var bindings = paging != null
                    ? q.Bindings.Concat([paging.PageSize, paging.Offset])
                    : q.Bindings;

                return db.Query<ImageView>(
                    $"SELECT main.Id, main.Path, {columns}, (SELECT COUNT(1) FROM AlbumImage WHERE ImageId = main.Id) AS AlbumCount FROM Image main {join} {where} ORDER BY {orderByExpr} {sortDir}{page}",
                    [.. bindings]);
            }
            catch
            {
                faulted = true;
                throw;
            }
            finally
            {
                ReturnReadonlyConnection(db, gen, faulted);
            }
        }

        public IEnumerable<ImageView> Search(Filter filter, QueryOptions options, Sorting sorting, Paging? paging = null)
        {
            var db = OpenReadonlyConnection();

            var q = QueryCombiner.Filter(filter, options);

            var whereClause = QueryCombiner.GetInitialWhereClause("main", options);

            var join = $"INNER JOIN ({q.Query}) sub ON main.Id = sub.Id";

            var where = whereClause.Length > 0 ? $"WHERE {whereClause}" : "";

            var bindings = q.Bindings;

            var page = "";

            if (paging != null)
            {
                page = " LIMIT ? OFFSET ?";
                bindings = bindings.Concat([paging.PageSize, paging.Offset]);
            }

            var (sortField, sortDir) = sorting;
            var orderByExpr = sortField == "RANDOM()" ? "RANDOM()" : $"main.{sortField}";

            var images = db.Query<ImageView>($"SELECT main.Id, main.Path, {columns}, (SELECT COUNT(1) FROM AlbumImage WHERE ImageId = main.Id) AS AlbumCount FROM Image main {join} {where} ORDER BY {orderByExpr} {sortDir} {page}", [.. bindings]);

            foreach (var image in images)
            {
                yield return image;
            }

            //db.Close();
        }

        public enum PromptSourceKind
        {
            Prompt,
            NegativePrompt,
            ComfyNode
        }

        private static string BuildImageVisibilityWhere(string alias, bool hideNsfw, bool hideDeleted, bool hideUnavailable)
        {
            var clauses = new List<string>();
            if (hideNsfw) clauses.Add($"({alias}.NSFW = 0 OR {alias}.NSFW IS NULL)");
            if (hideDeleted) clauses.Add($"({alias}.ForDeletion = 0 OR {alias}.ForDeletion IS NULL)");
            if (hideUnavailable) clauses.Add($"({alias}.Unavailable = 0 OR {alias}.Unavailable IS NULL)");
            return string.Join(" AND ", clauses);
        }

        private const string ComfyPromptPropertyFilterSql =
            "LOWER(np.Name) IN ('text', 'prompt', 'positive', 'negative', 'text_g', 'text_l', 'text_positive', 'text_negative', 'clip_l', 't5xxl')";

        public List<UsedPrompt> GetPromptStats(
            string? queryText,
            PromptSourceKind kind,
            bool fullText,
            int distance,
            bool hideNsfw,
            bool hideDeleted,
            bool hideUnavailable)
        {
            using var db = OpenConnection();
            var trimmed = queryText?.Trim() ?? string.Empty;
            var visWhere = BuildImageVisibilityWhere("i", hideNsfw, hideDeleted, hideUnavailable);

            List<UsedPrompt> rows;

            if (kind == PromptSourceKind.ComfyNode)
            {
                var whereParts = new List<string>
                {
                    ComfyPromptPropertyFilterSql,
                    "np.Value IS NOT NULL",
                    "LENGTH(TRIM(np.Value)) > 0"
                };
                if (!string.IsNullOrEmpty(visWhere)) whereParts.Add(visWhere);

                var bindings = new List<object>();

                if (!string.IsNullOrEmpty(trimmed))
                {
                    if (fullText && distance == 0)
                    {
                        whereParts.Add("TRIM(np.Value) = ?");
                        bindings.Add(trimmed);
                    }
                    else if (!fullText)
                    {
                        foreach (var token in CSVParser.Parse(trimmed))
                        {
                            var t = token.Trim();
                            if (t.Length == 0) continue;
                            whereParts.Add("np.Value LIKE ?");
                            bindings.Add($"%{t}%");
                        }
                    }
                }

                var sql = $@"
SELECT TRIM(np.Value) AS Prompt, COUNT(DISTINCT n.ImageId) AS Usage
FROM {nameof(NodeProperty)} np
INNER JOIN {nameof(Node)} n ON n.Id = np.NodeId
INNER JOIN {nameof(Image)} i ON i.Id = n.ImageId
WHERE {string.Join(" AND ", whereParts)}
GROUP BY TRIM(np.Value)
ORDER BY Usage DESC";

                rows = db.Query<UsedPrompt>(sql, [.. bindings]);
            }
            else
            {
                var col = kind == PromptSourceKind.NegativePrompt ? "i.NegativePrompt" : "i.Prompt";
                var whereParts = new List<string>
                {
                    $"{col} IS NOT NULL",
                    $"LENGTH(TRIM({col})) > 0"
                };
                if (!string.IsNullOrEmpty(visWhere)) whereParts.Add(visWhere);

                var bindings = new List<object>();

                if (!string.IsNullOrEmpty(trimmed))
                {
                    if (fullText && distance == 0)
                    {
                        whereParts.Add($"TRIM({col}) = ?");
                        bindings.Add(trimmed);
                    }
                    else if (!fullText)
                    {
                        foreach (var token in CSVParser.Parse(trimmed))
                        {
                            var t = token.Trim();
                            if (t.Length == 0) continue;
                            whereParts.Add($"{col} LIKE ?");
                            bindings.Add($"%{t}%");
                        }
                    }
                }

                var sql = $@"
SELECT TRIM({col}) AS Prompt, COUNT(*) AS Usage
FROM {nameof(Image)} i
WHERE {string.Join(" AND ", whereParts)}
GROUP BY TRIM({col})
ORDER BY Usage DESC";

                rows = db.Query<UsedPrompt>(sql, [.. bindings]);
            }

            db.Close();

            if (!string.IsNullOrEmpty(trimmed) && fullText && distance > 0)
            {
                rows = [.. rows.Where(r => !string.IsNullOrEmpty(r.Prompt) && ComputePromptDistance(trimmed, r.Prompt) <= distance)];
            }

            return rows;
        }

        public int CountImagesByExactPrompt(
            string promptText,
            PromptSourceKind kind,
            bool hideNsfw,
            bool hideDeleted,
            bool hideUnavailable)
        {
            using var db = OpenConnection();
            var trimmed = promptText.Trim();
            var visWhere = BuildImageVisibilityWhere("i", hideNsfw, hideDeleted, hideUnavailable);
            var visSuffix = string.IsNullOrEmpty(visWhere) ? string.Empty : $" AND {visWhere}";

            int count;
            if (kind == PromptSourceKind.ComfyNode)
            {
                var sql = $@"
SELECT COUNT(DISTINCT i.Id)
FROM {nameof(Image)} i
INNER JOIN {nameof(Node)} n ON n.ImageId = i.Id
INNER JOIN {nameof(NodeProperty)} np ON np.NodeId = n.Id
WHERE {ComfyPromptPropertyFilterSql} AND TRIM(np.Value) = ?{visSuffix}";
                count = db.ExecuteScalar<int>(sql, trimmed);
            }
            else
            {
                var col = kind == PromptSourceKind.NegativePrompt ? "i.NegativePrompt" : "i.Prompt";
                var sql = $"SELECT COUNT(*) FROM {nameof(Image)} i WHERE TRIM({col}) = ?{visSuffix}";
                count = db.ExecuteScalar<int>(sql, trimmed);
            }

            db.Close();
            return count;
        }

        public List<ImageView> GetImagesByExactPrompt(
            string promptText,
            PromptSourceKind kind,
            bool hideNsfw,
            bool hideDeleted,
            bool hideUnavailable,
            int pageSize,
            int offset)
        {
            using var db = OpenConnection();
            var trimmed = promptText.Trim();
            var visWhere = BuildImageVisibilityWhere("main", hideNsfw, hideDeleted, hideUnavailable);
            var visSuffix = string.IsNullOrEmpty(visWhere) ? string.Empty : $" AND {visWhere}";

            List<ImageView> images;
            if (kind == PromptSourceKind.ComfyNode)
            {
                var sql = $@"
SELECT DISTINCT main.Id, main.Path, {columns}, (SELECT COUNT(1) FROM AlbumImage WHERE ImageId = main.Id) AS AlbumCount
FROM {nameof(Image)} main
INNER JOIN {nameof(Node)} n ON n.ImageId = main.Id
INNER JOIN {nameof(NodeProperty)} np ON np.NodeId = n.Id
WHERE {ComfyPromptPropertyFilterSql} AND TRIM(np.Value) = ?{visSuffix}
ORDER BY main.CreatedDate DESC
LIMIT ? OFFSET ?";
                images = db.Query<ImageView>(sql, trimmed, pageSize, offset);
            }
            else
            {
                var col = kind == PromptSourceKind.NegativePrompt ? "main.NegativePrompt" : "main.Prompt";
                var sql = $@"
SELECT main.Id, main.Path, {columns}, (SELECT COUNT(1) FROM AlbumImage WHERE ImageId = main.Id) AS AlbumCount
FROM {nameof(Image)} main
WHERE TRIM({col}) = ?{visSuffix}
ORDER BY main.CreatedDate DESC
LIMIT ? OFFSET ?";
                images = db.Query<ImageView>(sql, trimmed, pageSize, offset);
            }

            db.Close();
            return images;
        }

        private static int ComputePromptDistance(string str1, string str2)
        {
            var minLen = Math.Min(str1.Length, str2.Length);
            int diff = Math.Abs(str1.Length - str2.Length);
            for (int i = 0; i < minLen; i++)
            {
                if (str1[i] != str2[i]) diff++;
            }
            return diff;
        }

    }
}
