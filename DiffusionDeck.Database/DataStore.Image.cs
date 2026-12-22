using System.Diagnostics;
using System.Reflection;
using SQLite;
using System.Text;
using DiffusionDeck.Common;
using DiffusionDeck.Database.Models;

namespace DiffusionDeck.Database
{
    public partial class DataStore
    {
        public void RemoveImage(int id)
        {
            RemoveImages([id]);
        }

        private string InsertIds(SQLiteConnection db, string table, IEnumerable<int> ids)
        {
            var dropTableQuery = $"DROP TABLE IF EXISTS {table}";
            var dropCommand = db.CreateCommand(dropTableQuery);
            dropCommand.ExecuteNonQuery();

            var tempTableQuery = $"CREATE TEMP TABLE {table} (Id INT)";
            var tempCommand = db.CreateCommand(tempTableQuery);
            tempCommand.ExecuteNonQuery();

            var idList = ids.Distinct().ToList();
            foreach (var chunk in idList.Chunk(500))
            {
                var insertQuery = new StringBuilder();
                insertQuery.Append($"INSERT INTO {table} (Id) VALUES ");
                insertQuery.AppendJoin(",", chunk.Select(d => $"({d})"));

                var insertCommand = db.CreateCommand(insertQuery.ToString());
                insertCommand.ExecuteNonQuery();
            }

            return $"(SELECT Id FROM {table})";
        }

        private string CustomInsertIds(SQLiteConnection db, string table, string insertQuery, Dictionary<string, object>? bindings = null)
        {
            var dropTableQuery = $"DROP TABLE IF EXISTS {table}";
            var dropCommand = db.CreateCommand(dropTableQuery);
            dropCommand.ExecuteNonQuery();

            var tempTableQuery = $"CREATE TEMP TABLE {table} (Id INT)";
            var tempCommand = db.CreateCommand(tempTableQuery);
            tempCommand.ExecuteNonQuery();

            insertQuery = insertQuery.Replace("{table}", table);
            var insertCommand = db.CreateCommand(insertQuery);

            if (bindings != null)
            {
                foreach (var binding in bindings)
                {
                    insertCommand.Bind(binding.Key, binding.Value);
                }
            }

            insertCommand.ExecuteNonQuery();

            return $"(SELECT Id FROM {table})";
        }

        private string InsertIds(SQLiteConnection db, string table, string whereClause, Dictionary<string, object>? bindings = null)
        {
            var dropTableQuery = $"DROP TABLE IF EXISTS {table}";
            var dropCommand = db.CreateCommand(dropTableQuery);
            dropCommand.ExecuteNonQuery();

            var tempTableQuery = $"CREATE TEMP TABLE {table} (Id INT)";
            var tempCommand = db.CreateCommand(tempTableQuery);
            tempCommand.ExecuteNonQuery();

            var insertQuery = $"INSERT INTO {table} SELECT Id FROM Image WHERE {whereClause}";
            var insertCommand = db.CreateCommand(insertQuery);

            if (bindings != null)
            {
                foreach (var binding in bindings)
                {
                    insertCommand.Bind(binding.Key, binding.Value);
                }
            }

            insertCommand.ExecuteNonQuery();

            return $"(SELECT Id FROM {table})";
        }

        public void RemoveImages(IEnumerable<int> ids)
        {
            if (!ids.Any())
            {
                return;
            }

            using var db = OpenConnection();

            lock (_lock)
            {
                db.BeginTransaction();


                var deletedIds = InsertIds(db, "DeletedIds", ids);

                var propsQuery = $"DELETE FROM NodeProperty WHERE NodeId IN (Select Id FROM Node WHERE ImageId IN {deletedIds})";
                var propsCommand = db.CreateCommand(propsQuery);
                propsCommand.ExecuteNonQuery();

                var nodesQuery = $"DELETE FROM Node WHERE ImageId IN {deletedIds}";
                var nodesCommand = db.CreateCommand(nodesQuery);
                nodesCommand.ExecuteNonQuery();

                var albumQuery = $"DELETE FROM AlbumImage WHERE ImageId IN {deletedIds}";
                var albumCommand = db.CreateCommand(albumQuery);
                albumCommand.ExecuteNonQuery();

                var tagQuery = $"DELETE FROM ImageTag WHERE ImageId IN {deletedIds}";
                var tagCommand = db.CreateCommand(tagQuery);
                tagCommand.ExecuteNonQuery();

                var query = $"DELETE FROM Image WHERE Id IN {deletedIds}";
                var command = db.CreateCommand(query);
                command.ExecuteNonQuery();

                db.Commit();

            }

        }

        public IEnumerable<ImagePath> GetImagesTaggedForDeletion()
        {
            var db = OpenReadonlyConnection();

            var images = db.Query<ImagePath>("SELECT Id, Path FROM Image WHERE ForDeletion = 1");

            foreach (var image in images)
            {
                yield return image;
            }
        }

        public IEnumerable<ImagePath> GetAllPathImages(string path)
        {
            var db = OpenReadonlyConnection();

            var images = db.Query<ImagePath>("SELECT Id, FolderId, Path, Unavailable FROM Image WHERE PATH LIKE ? || '%'", path);

            foreach (var image in images)
            {
                yield return image;
            }
        }

        public int UpdateImagesByPath(SQLiteConnection db, IEnumerable<Image> images, IEnumerable<string> includeProperties, Dictionary<string, Folder> folderCache, CancellationToken cancellationToken, DbWriteTiming? timing = null)
        {
            var updated = 0;

            long tPrep0 = timing != null ? Stopwatch.GetTimestamp() : 0;

            // These are user-defined metadata and should NOT be overwritten when the user
            // re-scans the images
            var exclude = new string[]
            {
                nameof(Image.Id),
                nameof(Image.CustomTags),
                nameof(Image.Rating),
                nameof(Image.Favorite),
                nameof(Image.ForDeletion),
                nameof(Image.NSFW),
                nameof(Image.Unavailable),
                nameof(Image.Workflow),
                nameof(Image.ViewedDate),
                nameof(Image.TouchedDate),
            };


            exclude = [.. exclude.Except(includeProperties)];

            var properties = typeof(Image).GetProperties().Where(p => !exclude.Contains(p.Name)).ToList();

            var setProperties = properties.Where(p => p.Name != nameof(Image.Path)).ToList();

            var query = new StringBuilder("UPDATE Image SET ");
            var setList = new List<string>();

            foreach (var property in setProperties)
            {
                if (property.Name == nameof(Image.NSFW))
                {
                    setList.Add($"{property.Name} = ? OR {property.Name}");
                }
                else
                {
                    setList.Add($"{property.Name} = ?");
                }
            }

            query.AppendJoin(", ", setList);
            query.Append(" WHERE Path = ? RETURNING Id;");
            var updateQuery = query.ToString();
            timing?.PrepareTicks += Stopwatch.GetTimestamp() - tPrep0;

            foreach (var image in images)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                var dirName = Path.GetDirectoryName(image.Path);
                var fileName = Path.GetFileName(image.Path);

                if (string.IsNullOrEmpty(dirName) || !EnsureFolderExists(db, dirName, folderCache, out int folderId, timing))
                {
                    Logger.Log($"Root folder not found for {dirName}");
                    image.HasError = true;
                }
                else
                {
                    image.FolderId = folderId;
                }


                long tBind = timing != null ? Stopwatch.GetTimestamp() : 0;
                var values = new List<object>();

                foreach (var property in setProperties)
                {
                    var value = property.GetValue(image);
                    values.Add(value!);
                }

                values.Add(image.Path);
                timing?.PrepareTicks += Stopwatch.GetTimestamp() - tBind;

                try
                {
                    long tSql = timing != null ? Stopwatch.GetTimestamp() : 0;
                    var command = db.CreateCommand(updateQuery, values.ToArray());
                    lock (_lock)
                    {
                        var ids = command.ExecuteQuery<ReturnId>();
                        if (ids.Count > 0)
                        {
                            image.Id = ids[0].Id;
                            updated++;
                        }
                    }
                    timing?.ImageUpdateSqlTicks += Stopwatch.GetTimestamp() - tSql;
                }
                catch (Exception e)
                {
                    Logger.Log(e.Message);
                    if (!string.IsNullOrEmpty(e.StackTrace)) Logger.Log(e.StackTrace);
                    Logger.Log(updateQuery);
                    Logger.Log(string.Join("\r\n", values));
                    throw;
                }

            }

            long tSampler = timing != null ? Stopwatch.GetTimestamp() : 0;
            QueryBuilder.RegisterSamplers(images.Select(i => i.Sampler));
            timing?.RegisterSamplersTicks += Stopwatch.GetTimestamp() - tSampler;

            return updated;
        }

        private sealed class ReturnIdPath
        {
            public int Id { get; set; }
            public string Path { get; set; } = string.Empty;
        }

        public int AddImages(SQLiteConnection db, IEnumerable<Image> images, IEnumerable<string> includeProperties, Dictionary<string, Folder> folderCache, CancellationToken cancellationToken, DbWriteTiming? timing = null)
        {
            var imageList = images as IReadOnlyList<Image> ?? [.. images];
            if (imageList.Count == 0)
            {
                return 0;
            }

            int added = 0;

            long tPrepStart = timing != null ? Stopwatch.GetTimestamp() : 0;
            long ensureBefore = timing?.EnsureFolderTicks ?? 0;

            var exclude = new string[]
            {
                nameof(Image.Id),
                nameof(Image.CustomTags),
                nameof(Image.Rating),
                // Make sure these values are populated with 0 (False)
                // so DO NOT Exclude them
                //nameof(Image.Favorite),
                //nameof(Image.ForDeletion),
                //nameof(Image.NSFW),
                //nameof(Image.Unavailable),
                nameof(Image.Workflow),
                nameof(Image.Rating),
                nameof(Image.ViewedDate),
                nameof(Image.TouchedDate),
            };

            exclude = [.. exclude.Except(includeProperties)];

            var properties = typeof(Image).GetProperties().Where(p => !exclude.Contains(p.Name)).ToList();
            var fieldList = properties.Select(p => p.Name);
            var insertPrefix = $"INSERT INTO Image ({string.Join(", ", fieldList)}) VALUES ";
            var propertySet = $"({string.Join(",", properties.Select(_ => "?"))})";

            timing?.PrepareTicks += Stopwatch.GetTimestamp() - tPrepStart;

            foreach (var chunk in imageList.Chunk(250))
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    break;
                }

                long tChunkPrep = timing != null ? Stopwatch.GetTimestamp() : 0;
                long chunkEnsureBefore = timing?.EnsureFolderTicks ?? 0;

                var query = new StringBuilder(insertPrefix);
                var valueGroups = new List<string>(chunk.Length);
                var values = new List<object>(chunk.Length * properties.Count);

                foreach (var image in chunk)
                {
                    if (cancellationToken.IsCancellationRequested)
                    {
                        break;
                    }

                    var dirName = Path.GetDirectoryName(image.Path);

                    int folderId = 0;
                    if (string.IsNullOrEmpty(dirName) || !EnsureFolderExists(db, dirName, folderCache, out folderId, timing))
                    {
                        Logger.Log($"Root folder not found for {dirName}");
                        image.HasError = true;
                    }

                    image.FolderId = folderId;

                    foreach (var property in properties)
                    {
                        var value = property.GetValue(image);
                        values.Add(value!);
                    }

                    valueGroups.Add(propertySet);
                }

                if (valueGroups.Count == 0 || cancellationToken.IsCancellationRequested)
                {
                    break;
                }

                query.AppendJoin(", ", valueGroups);
                query.Append(" ON CONFLICT (Path) DO NOTHING RETURNING Id, Path;");

                if (timing != null)
                {
                    long prepElapsed = Stopwatch.GetTimestamp() - tChunkPrep - (timing.EnsureFolderTicks - chunkEnsureBefore);
                    if (prepElapsed > 0) timing.PrepareTicks += prepElapsed;
                }

                try
                {
                    long tSql = timing != null ? Stopwatch.GetTimestamp() : 0;
                    var command = db.CreateCommand(query.ToString(), values.ToArray());

                    List<ReturnIdPath> returnIds;

                    lock (_lock)
                    {
                        returnIds = command.ExecuteQuery<ReturnIdPath>();
                    }
                    timing?.ImageInsertSqlTicks += Stopwatch.GetTimestamp() - tSql;

                    if (returnIds.Count == valueGroups.Count)
                    {
                        for (int i = 0; i < returnIds.Count; i++)
                        {
                            chunk[i].Id = returnIds[i].Id;
                        }
                    }
                    else if (returnIds.Count > 0)
                    {
                        var idByPath = new Dictionary<string, int>(returnIds.Count, StringComparer.Ordinal);
                        foreach (var row in returnIds)
                        {
                            idByPath[row.Path] = row.Id;
                        }

                        for (int i = 0; i < valueGroups.Count; i++)
                        {
                            if (idByPath.Remove(chunk[i].Path, out var id))
                            {
                                chunk[i].Id = id;
                            }
                        }
                    }

                    added += returnIds.Count;
                }
                catch (Exception e)
                {
                    Logger.Log(e.Message);
                    if (!string.IsNullOrEmpty(e.StackTrace)) Logger.Log(e.StackTrace);
                    Logger.Log(query.ToString());
                    Logger.Log(string.Join("\r\n", values));
                    throw;
                }
            }

            long tSampler = timing != null ? Stopwatch.GetTimestamp() : 0;
            QueryBuilder.RegisterSamplers(imageList.Select(i => i.Sampler));
            timing?.RegisterSamplersTicks += Stopwatch.GetTimestamp() - tSampler;

            return added;
        }

        public IEnumerable<ImagePath> GetImagePaths()
        {
            var db = OpenReadonlyConnection();

            var images = db.Query<ImagePath>("SELECT Id, FolderId, Path FROM Image");

            foreach (var image in images)
            {
                yield return image;
            }
        }

        public IEnumerable<ImagePath> GetImagePaths(IEnumerable<int> ids)
        {
            var db = OpenReadonlyConnection();

            var selectedIds = InsertIds(db, "SelectedIds", ids);

            var images = db.Query<ImagePath>($"SELECT Id, FolderId, Path FROM Image WHERE Id IN {selectedIds}");

            foreach (var image in images)
            {
                yield return image;
            }
        }

        public void MoveImage(int id, string newPath, Dictionary<string, Folder> folderCache)
        {
            using var db = OpenConnection();

            var dirName = Path.GetDirectoryName(newPath);

            int folderId = 0;
            if (string.IsNullOrEmpty(dirName) || !EnsureFolderExists(db, dirName, folderCache, out folderId))
            {
                Logger.Log($"Root folder not found for {dirName}");
            }

            var fileName = Path.GetFileName(newPath);

            lock (_lock)
            {
                db.Execute("UPDATE Image SET Path = ?, FileName = ?, FolderId = ? WHERE Id = ?", newPath, fileName, folderId, id);
            }

            db.Close();
        }

        public SQLiteConnection Open()
        {
            return OpenConnection();
        }

        public void MoveImage(SQLiteConnection db, int id, string newPath, Dictionary<string, Folder> folderCache)
        {
            var dirName = Path.GetDirectoryName(newPath);

            int folderId = 0;
            if (string.IsNullOrEmpty(dirName) || !EnsureFolderExists(db, dirName, folderCache, out folderId))
            {
                Logger.Log($"Root folder not found for {dirName}");
            }

            var fileName = Path.GetFileName(newPath);

            lock (_lock)
            {
                db.Execute("UPDATE Image SET Path = ?, FileName = ?, FolderId = ? WHERE Id = ?", newPath, fileName, folderId, id);
            }
        }

        public bool ImageExists(string path)
        {
            var db = OpenReadonlyConnection();

            var result = db.ExecuteScalar<int>("SELECT COUNT(1) FROM Image WHERE Path = ?", path);

            return result > 0;
        }

        public ImageFileState? GetImageFileStateByPath(string path)
        {
            using var db = new SQLiteConnection(DatabasePath, SQLiteOpenFlags.ReadOnly | SQLiteOpenFlags.FullMutex);
            db.BusyTimeout = TimeSpan.FromSeconds(5.0);
            return db.Query<ImageFileState>(
                "SELECT Id, FolderId, RootFolderId, Path, Unavailable, FileSize, ModifiedDate FROM Image WHERE Path = ? LIMIT 1",
                path).FirstOrDefault();
        }

        public List<ImageFileState> GetImagesUnderDirectoryPrefix(string directoryPath)
        {
            if (string.IsNullOrWhiteSpace(directoryPath))
            {
                return [];
            }

            var sep = System.IO.Path.DirectorySeparatorChar;
            var normalized = directoryPath.TrimEnd(sep);
            var prefix = string.IsNullOrEmpty(normalized) ? sep.ToString() : normalized + sep;
            var escapedPrefix = prefix
                .Replace(@"\", @"\\")
                .Replace("%", @"\%")
                .Replace("_", @"\_") + "%";

            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

            using var db = new SQLiteConnection(DatabasePath, SQLiteOpenFlags.ReadOnly | SQLiteOpenFlags.FullMutex);
            db.BusyTimeout = TimeSpan.FromSeconds(5.0);
            return [.. db.Query<ImageFileState>(
                @"SELECT Id, FolderId, RootFolderId, Path, Unavailable, FileSize, ModifiedDate FROM Image WHERE Path LIKE ? ESCAPE '\'",
                escapedPrefix)
                .Where(i => i.Path.StartsWith(prefix, comparison))];
        }
    }
}
