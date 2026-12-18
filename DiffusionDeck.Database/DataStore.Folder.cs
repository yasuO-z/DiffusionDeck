using System.Diagnostics;
using SQLite;
using DiffusionDeck.Common;
using DiffusionDeck.Database.Models;

namespace DiffusionDeck.Database
{
    public partial class DataStore
    {
        private string DirectoryTreeCTE => @"WITH RECURSIVE
	directoryTree(Id, ParentId, RootId, Depth) AS
	(
		SELECT Id, ParentId, Id AS RootId, 0 AS Depth FROM Folder 
		UNION ALL
		SELECT f.Id, f.ParentId, t.RootId, t.Depth + 1 FROM Folder f JOIN directoryTree t ON f.ParentId = t.Id
	)";

        public void SetFolderWatched(int id, bool watched)
        {
            using var db = OpenConnection();

            var query = "UPDATE Folder SET Watched = ? WHERE Id = ?";

            lock (_lock)
            {
                db.Execute(query, watched, id);
            }

            db.Close();
        }


        public void SetFolderRecursive(int id, bool recursive)
        {
            using var db = OpenConnection();

            var query = "UPDATE Folder SET Recursive = ? WHERE Id = ?";

            lock (_lock)
            {
                db.Execute(query, recursive, id);
            }

            db.Close();
        }

        public int AddRootFolder(string path, bool watched, bool recursive)
        {
            using var db = OpenConnection();

            int id;

            lock (_lock)
            {
                id = db.ExecuteScalar<int>($"INSERT INTO Folder (ParentId, Path, ImageCount, ScannedDate, Unavailable, Archived, Excluded, IsRoot, Recursive, Watched) VALUES (0, ?, 0, NULL, 0, 0, 0, 1, ?, ?) ON CONFLICT (Path) DO UPDATE SET ParentId = 0, Excluded = 0, IsRoot = 1, Recursive = ?, Watched = ? RETURNING Id", path, recursive, watched, recursive, watched);
            }

            db.Close();

            return id;
        }

        public static bool EnsureFolderExistsExt(SQLiteConnection db, string path, Dictionary<string, Folder>? folderCache,
            out int folderId)
        {
            if (folderCache?.TryGetValue(path, out var folder) ?? false)
            {
                folderId = folder.Id;
                return true;
            }

            var rootFolders = db.Query<Folder>($"SELECT {FolderColumns} FROM Folder WHERE IsRoot = 1");

            var sep = Path.DirectorySeparatorChar;
            var pathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            var normalizedPath = path.TrimEnd(sep);

            var root = rootFolders.FirstOrDefault(d =>
            {
                var rootPath = d.Path.TrimEnd(sep);
                return normalizedPath.Equals(rootPath, pathComparison)
                    || normalizedPath.StartsWith(rootPath + sep, pathComparison);
            });
            if (root == null)
            {
                folderId = -1;
                return false;
            }

            var current = root.Path.TrimEnd(sep);
            var currentParentId = root.Id;

            if (normalizedPath.Equals(current, pathComparison))
            {
                folderId = root.Id;
                return true;
            }

            // skip root
            int nextSeparator;
            do
            {
                nextSeparator = normalizedPath.IndexOf(sep, current.Length + 1);
                current = nextSeparator > 0 ? normalizedPath[..nextSeparator] : normalizedPath;

                var existing = db.Query<Folder>("SELECT Id, Unavailable FROM Folder WHERE Path = ? LIMIT 1", current).FirstOrDefault();

                if (existing != null)
                {
                    if (existing.Unavailable)
                    {
                        db.Execute("UPDATE Folder SET Unavailable = 0 WHERE Id = ?", existing.Id);
                        if (folderCache != null && folderCache.TryGetValue(current, out var cached))
                        {
                            cached.Unavailable = false;
                        }
                    }
                    currentParentId = existing.Id;
                }
                else
                {
                    var id = db.ExecuteScalar<int>("INSERT INTO Folder (ParentId, Path, Unavailable, Archived, Excluded, IsRoot) VALUES (?, ?, 0, 0, 0, 0) RETURNING Id", currentParentId, current);
                    folderCache?.Add(current, new Folder() { Id = id, ParentId = currentParentId, Path = current });
                    currentParentId = id;
                }


            } while (nextSeparator > 0);

            folderId = currentParentId;

            return true;
        }

        public bool EnsureFolderExists(SQLiteConnection db, string path, Dictionary<string, Folder>? folderCache, out int folderId, DbWriteTiming? timing = null)
        {
            long tStart = timing != null ? Stopwatch.GetTimestamp() : 0;
            if (timing != null) timing.EnsureFolderCalls++;

            if (folderCache?.TryGetValue(path, out var folder) ?? false)
            {
                if (folder.Unavailable)
                {
                    if (timing != null) timing.EnsureFolderDbLookups++;
                    lock (_lock)
                    {
                        db.Execute("UPDATE Folder SET Unavailable = 0 WHERE Id = ?", folder.Id);
                    }
                    folder.Unavailable = false;
                }
                folderId = folder.Id;
                if (timing != null) timing.EnsureFolderTicks += Stopwatch.GetTimestamp() - tStart;
                return true;
            }

            if (timing != null) timing.EnsureFolderDbLookups++;
            var rootFolders = db.Query<Folder>($"SELECT {FolderColumns} FROM Folder WHERE IsRoot = 1");

            var sep = Path.DirectorySeparatorChar;
            var pathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            var normalizedPath = path.TrimEnd(sep);

            var root = rootFolders.FirstOrDefault(d =>
            {
                var rootPath = d.Path.TrimEnd(sep);
                return normalizedPath.Equals(rootPath, pathComparison)
                    || normalizedPath.StartsWith(rootPath + sep, pathComparison);
            });
            if (root == null)
            {
                folderId = -1;
                if (timing != null) timing.EnsureFolderTicks += Stopwatch.GetTimestamp() - tStart;
                return false;
            }

            var current = root.Path.TrimEnd(sep);
            var currentParentId = root.Id;

            if (normalizedPath.Equals(current, pathComparison))
            {
                folderId = root.Id;
                if (timing != null) timing.EnsureFolderTicks += Stopwatch.GetTimestamp() - tStart;
                return true;
            }

            // skip root
            int nextSeparator;
            do
            {
                nextSeparator = normalizedPath.IndexOf(sep, current.Length + 1);
                current = nextSeparator > 0 ? normalizedPath[..nextSeparator] : normalizedPath;

                var existing = db.Query<Folder>("SELECT Id, Unavailable FROM Folder WHERE Path = ? LIMIT 1", current).FirstOrDefault();

                if (existing != null)
                {
                    if (existing.Unavailable)
                    {
                        lock (_lock)
                        {
                            db.Execute("UPDATE Folder SET Unavailable = 0 WHERE Id = ?", existing.Id);
                        }
                        if (folderCache != null && folderCache.TryGetValue(current, out var cached))
                        {
                            cached.Unavailable = false;
                        }
                    }
                    currentParentId = existing.Id;
                }
                else
                {
                    int id;
                    lock (_lock)
                    {
                        id = db.ExecuteScalar<int>("INSERT INTO Folder (ParentId, Path, Unavailable, Archived, Excluded, IsRoot) VALUES (?, ?, 0, 0, 0, 0) RETURNING Id", currentParentId, current);
                    }
                    if (folderCache != null)
                    {
                        folderCache[current] = new Folder() { Id = id, ParentId = currentParentId, Path = current };
                    }
                    currentParentId = id;
                }


            } while (nextSeparator > 0);

            folderId = currentParentId;
            if (timing != null) timing.EnsureFolderTicks += Stopwatch.GetTimestamp() - tStart;

            return true;
        }

        public IEnumerable<Folder> GetRootFolders()
        {
            using var db = OpenConnection();

            var folders = db.Query<Folder>($"SELECT {FolderColumns} FROM Folder WHERE IsRoot = 1");

            foreach (var folder in folders)
            {
                yield return folder;
            }

            db.Close();
        }

        private static string FolderColumns = "Id, ParentId, Path, ImageCount, ScannedDate, Unavailable, Archived, Excluded, IsRoot, Recursive, Watched";

        public IEnumerable<Folder> GetFolders()
        {
            using var db = OpenConnection();

            var query = $"SELECT {FolderColumns} FROM Folder";

            var folders = db.Query<FolderView>(query);

            foreach (var folder in folders)
            {
                yield return folder;
            }

            db.Close();
        }

        public List<Folder> GetFoldersSnapshot()
        {
            using var db = new SQLiteConnection(DatabasePath, SQLiteOpenFlags.ReadOnly | SQLiteOpenFlags.FullMutex);
            db.BusyTimeout = TimeSpan.FromSeconds(5.0);
            return db.Query<Folder>($"SELECT {FolderColumns} FROM Folder");
        }

        public int SetSubfoldersUnavailableByPrefix(string directoryPath, bool unavailable)
        {
            if (string.IsNullOrWhiteSpace(directoryPath)) return 0;

            var sep = Path.DirectorySeparatorChar;
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            var normalizedTarget = directoryPath.TrimEnd(sep);
            if (string.IsNullOrEmpty(normalizedTarget)) return 0;

            using var db = OpenConnection();
            var candidates = db.Query<Folder>("SELECT Id, Path, Unavailable FROM Folder WHERE IsRoot = 0");
            var idsToUpdate = new List<int>();

            foreach (var f in candidates)
            {
                if (string.IsNullOrWhiteSpace(f.Path)) continue;
                var norm = f.Path.TrimEnd(sep);
                if ((norm.Equals(normalizedTarget, comparison) || norm.StartsWith(normalizedTarget + sep, comparison))
                    && f.Unavailable != unavailable)
                {
                    idsToUpdate.Add(f.Id);
                }
            }

            if (idsToUpdate.Count == 0) return 0;

            lock (_lock)
            {
                foreach (var id in idsToUpdate)
                {
                    db.Execute("UPDATE Folder SET Unavailable = ? WHERE Id = ?", unavailable, id);
                }
            }

            return idsToUpdate.Count;
        }

        public int PruneMissingEmptySubfolders()
        {
            var sep = Path.DirectorySeparatorChar;
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

            using var db = OpenConnection();
            var allFolders = db.Query<Folder>($"SELECT {FolderColumns} FROM Folder");

            var onlineRoots = allFolders
                .Where(f => f.IsRoot && !string.IsNullOrWhiteSpace(f.Path) && Directory.Exists(f.Path))
                .Select(f => f.Path.TrimEnd(sep))
                .ToList();

            var offlineRoots = allFolders
                .Where(f => f.IsRoot && !string.IsNullOrWhiteSpace(f.Path) && !Directory.Exists(f.Path))
                .Select(f => f.Path.TrimEnd(sep))
                .ToList();

            var candidates = allFolders
                .Where(f => !f.IsRoot && !f.Excluded && !f.Archived && !string.IsNullOrWhiteSpace(f.Path))
                .OrderByDescending(f => f.Path.Length)
                .ToList();

            int pruned = 0;

            foreach (var folder in candidates)
            {
                if (Directory.Exists(folder.Path)) continue;

                var norm = folder.Path.TrimEnd(sep);
                bool underOnlineRoot = onlineRoots.Any(r => norm.StartsWith(r + sep, comparison));
                bool underOfflineRoot = offlineRoots.Any(r => norm.StartsWith(r + sep, comparison));
                if (underOfflineRoot && !underOnlineRoot)
                {
                    continue;
                }

                lock (_lock)
                {
                    var imgCount = db.ExecuteScalar<int>("SELECT COUNT(1) FROM Image WHERE FolderId = ?", folder.Id);
                    if (imgCount > 0) continue;

                    var childCount = db.ExecuteScalar<int>("SELECT COUNT(1) FROM Folder WHERE ParentId = ?", folder.Id);
                    if (childCount > 0) continue;

                    db.Execute("DELETE FROM Folder WHERE Id = ?", folder.Id);
                    pruned++;
                }
            }

            return pruned;
        }

        public int SyncSubfolderAvailability(IEnumerable<int>? rootFolderIds = null)
        {
            var sep = Path.DirectorySeparatorChar;
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            var filterIds = rootFolderIds?.ToHashSet();

            int changed = 0;
            using (var db = OpenConnection())
            {
                var allFolders = db.Query<Folder>($"SELECT {FolderColumns} FROM Folder");
                var targetRoots = allFolders
                    .Where(f => f.IsRoot && !string.IsNullOrWhiteSpace(f.Path) && Directory.Exists(f.Path))
                    .Where(f => filterIds == null || filterIds.Count == 0 || filterIds.Contains(f.Id))
                    .Select(f => f.Path.TrimEnd(sep))
                    .ToList();

                if (targetRoots.Count > 0)
                {
                    var updates = new List<(int Id, bool Unavailable)>();
                    foreach (var folder in allFolders.Where(f => !f.IsRoot && !f.Excluded && !f.Archived && !string.IsNullOrWhiteSpace(f.Path)))
                    {
                        var norm = folder.Path.TrimEnd(sep);
                        if (!targetRoots.Any(r => norm.StartsWith(r + sep, comparison)))
                        {
                            continue;
                        }

                        var shouldBeUnavailable = !Directory.Exists(folder.Path);
                        if (folder.Unavailable != shouldBeUnavailable)
                        {
                            updates.Add((folder.Id, shouldBeUnavailable));
                        }
                    }

                    if (updates.Count > 0)
                    {
                        lock (_lock)
                        {
                            foreach (var (id, unavail) in updates)
                            {
                                db.Execute("UPDATE Folder SET Unavailable = ? WHERE Id = ?", unavail, id);
                                changed++;
                            }
                        }
                    }
                }
            }

            changed += PruneMissingEmptySubfolders();
            return changed;
        }

        public int RemoveFolder(int id)
        {
            using var db = OpenConnection();

            int images = 0;

            lock (_lock)
            {
                db.BeginTransaction();

                var insertQuery = $"{DirectoryTreeCTE} INSERT INTO {{table}} SELECT Id FROM Image WHERE FolderId IN (SELECT Id FROM directoryTree WHERE RootId = @Id)";

                var deletedIds = CustomInsertIds(db, "DeletedIds", insertQuery, new Dictionary<string, object>() { { "@Id", id } });

                var propsQuery = $"DELETE FROM NodeProperty WHERE NodeId IN (Select Id FROM Node WHERE ImageId IN {deletedIds})";
                var propsCommand = db.CreateCommand(propsQuery);
                propsCommand.ExecuteNonQuery();

                var nodesQuery = $"DELETE FROM Node WHERE ImageId IN {deletedIds}";
                var nodesCommand = db.CreateCommand(nodesQuery);
                nodesCommand.ExecuteNonQuery();

                var albumQuery = $"DELETE FROM AlbumImage WHERE ImageId IN {deletedIds}";
                var albumCommand = db.CreateCommand(albumQuery);
                albumCommand.ExecuteNonQuery();

                var query = $"DELETE FROM Image WHERE Id IN {deletedIds}";
                var command = db.CreateCommand(query);
                images = command.ExecuteNonQuery();

                var deleteSubFolderQuery = $"{DirectoryTreeCTE} DELETE FROM Folder WHERE Id IN (SELECT Id FROM directoryTree WHERE RootId = @Id)";
                var deleteSubFolderCommand = db.CreateCommand(deleteSubFolderQuery);
                deleteSubFolderCommand.Bind("@Id", id);
                deleteSubFolderCommand.ExecuteNonQuery();

                var deleteFolderQuery = "DELETE FROM Folder WHERE Id = @Id";
                var deleteFolderCommand = db.CreateCommand(deleteFolderQuery);
                deleteFolderCommand.Bind("@Id", id);
                deleteFolderCommand.ExecuteNonQuery();

                db.Commit();
            }

            db.Close();

            return images;
        }
    }
}
