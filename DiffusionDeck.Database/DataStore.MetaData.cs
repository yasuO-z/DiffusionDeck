using System.Text;
using DiffusionDeck.Database.Models;
using Microsoft.VisualBasic;
using SQLite;
using ComfyUINode = DiffusionDeck.ComfyUI.Node;

namespace DiffusionDeck.Database
{
    public partial class DataStore
    {

        public void SetDeleted(int id, bool forDeletion)
        {
            using var db = OpenConnection();

            var query = "UPDATE Image SET ForDeletion = @ForDeletion, TouchedDate = @Date WHERE Id = @Id";

            var command = db.CreateCommand(query);

            command.Bind("@ForDeletion", forDeletion);
            command.Bind("@Id", id);
            command.Bind("@Date", DateTime.Now);

            lock (_lock)
            {
                command.ExecuteNonQuery();
            }
        }

        public void SetDeleted(IEnumerable<int> ids, bool forDeletion)
        {
            var idList = ids.Distinct().ToList();
            if (idList.Count == 0) return;

            using var db = OpenConnection();

            InsertIds(db, "MarkedIds", idList);

            var query = "UPDATE Image SET ForDeletion = @ForDeletion, TouchedDate = @Date WHERE Id IN (SELECT Id FROM MarkedIds)";
            var command = db.CreateCommand(query);
            command.Bind("@ForDeletion", forDeletion);
            command.Bind("@Date", DateTime.Now);

            lock (_lock)
            {
                command.ExecuteNonQuery();
            }
        }

        public void SetFavorite(int id, bool favorite)
        {
            using var db = OpenConnection();

            var query = "UPDATE Image SET Favorite = @Favorite, TouchedDate = @Date WHERE Id = @Id";

            var command = db.CreateCommand(query);

            command.Bind("@Favorite", favorite);
            command.Bind("@Id", id);
            command.Bind("@Date", DateTime.Now);

            lock (_lock)
            {
                command.ExecuteNonQuery();
            }
        }


        public void SetFavorite(IEnumerable<int> ids, bool favorite)
        {
            var idList = ids.Distinct().ToList();
            if (idList.Count == 0) return;

            using var db = OpenConnection();

            InsertIds(db, "MarkedIds", idList);

            var query = "UPDATE Image SET Favorite = @Favorite, TouchedDate = @Date WHERE Id IN (SELECT Id FROM MarkedIds)";
            var command = db.CreateCommand(query);
            command.Bind("@Favorite", favorite);
            command.Bind("@Date", DateTime.Now);

            lock (_lock)
            {
                command.ExecuteNonQuery();
            }
        }

        public void SetNSFW(int id, bool nsfw)
        {
            using var db = OpenConnection();

            var query = "UPDATE Image SET NSFW = @NSFW, TouchedDate = @Date WHERE Id = @Id";

            var command = db.CreateCommand(query);

            command.Bind("@NSFW", nsfw);
            command.Bind("@Id", id);
            command.Bind("@Date", DateTime.Now);

            lock (_lock)
            {
                command.ExecuteNonQuery();
            }
        }


        public void SetNSFW(IEnumerable<int> ids, bool nsfw, bool preserve = false)
        {
            var idList = ids.Distinct().ToList();
            if (idList.Count == 0) return;

            using var db = OpenConnection();

            var update = preserve ? "NSFW = NSFW OR @NSFW" : "NSFW = @NSFW";

            InsertIds(db, "MarkedIds", idList);

            var query = $"UPDATE Image SET {update}, TouchedDate = @Date WHERE Id IN (SELECT Id FROM MarkedIds)";
            var command = db.CreateCommand(query);
            command.Bind("@NSFW", nsfw);
            command.Bind("@Date", DateTime.Now);

            lock (_lock)
            {
                command.ExecuteNonQuery();
            }
        }


        public void SetRating(int id, int? rating)
        {
            using var db = OpenConnection();

            var query = "UPDATE Image SET Rating = @Rating, TouchedDate = @Date WHERE Id = @Id";

            var command = db.CreateCommand(query);

            command.Bind("@Rating", rating);
            command.Bind("@Id", id);
            command.Bind("@Date", DateTime.Now);

            lock (_lock)
            {
                command.ExecuteNonQuery();
            }
        }

        public void SetRating(IEnumerable<int> ids, int? rating)
        {
            var idList = ids.Distinct().ToList();
            if (idList.Count == 0) return;

            using var db = OpenConnection();

            InsertIds(db, "MarkedIds", idList);

            var query = $"UPDATE Image SET Rating = @Rating, TouchedDate = @Date WHERE Id IN (SELECT Id FROM MarkedIds)";
            var command = db.CreateCommand(query);
            command.Bind("@Rating", rating);
            command.Bind("@Date", DateTime.Now);

            lock (_lock)
            {
                command.ExecuteNonQuery();
            }
        }

        public IEnumerable<ImagePath> GetUnavailable(bool unavailable)
        {
            using var db = OpenConnection();

            var query = "SELECT Id, Path FROM Image WHERE Unavailable = ?";

            var images = db.Query<ImagePath>(query, unavailable ? 1 : 0);

            db.Close();

            return images;
        }

        public int CountUnavailable()
        {
            using var db = OpenConnection();
            var count = db.ExecuteScalar<int>("SELECT COUNT(1) FROM Image WHERE Unavailable = 1");
            db.Close();
            return count;
        }


        public void SetUnavailable(IEnumerable<int> ids, bool unavailable)
        {
            var idList = ids.Distinct().ToList();
            if (idList.Count == 0) return;

            using var db = OpenConnection();

            InsertIds(db, "UnavailableIds", idList);

            var query = "UPDATE Image SET Unavailable = @Unavailable WHERE Id IN (SELECT Id FROM UnavailableIds)";
            var command = db.CreateCommand(query);
            command.Bind("@Unavailable", unavailable);

            lock (_lock)
            {
                command.ExecuteNonQuery();
            }
        }

        //public void SetCustomTags(int id, string tags)
        //{
        //    using var db = OpenConnection();

        //    var query = "UPDATE Image SET CustomTags = @CustomTags WHERE Id = @Id";

        //    var command = db.CreateCommand(query);

        //    command.Bind("@CustomTags", tags);
        //    command.Bind("@Id", id);

        //    command.ExecuteNonQuery();
        //}

        public void AddNodes(SQLiteConnection db, IEnumerable<ComfyUINode> nodes, CancellationToken cancellationToken)
        {
            AddNodesInternal(db, nodes);
        }

        private void AddNodesInternal(SQLiteConnection db, IEnumerable<ComfyUINode> nodes)
        {
            var nodeQuery = new StringBuilder($"INSERT INTO {nameof(Node)} (ImageId, NodeId, Name) VALUES ");

            var nodeValues = new List<object>();
            var nodeHolders = new List<string>();

            foreach (var node in nodes)
            {
                var image = (Image)node.ImageRef!;
                nodeValues.Add(image.Id);
                nodeValues.Add(node.Id);
                nodeValues.Add(node.Name);
                nodeHolders.Add("(?,?,?)");
            }

            nodeQuery.Append(string.Join(",", nodeHolders));

            nodeQuery.Append(" RETURNING Id;");

            var nodeCommand = db.CreateCommand(nodeQuery.ToString(), nodeValues.ToArray());

            var nodeIds = nodeCommand.ExecuteQuery<ReturnId>();

            foreach (var node in nodes.Zip(nodeIds))
            {
                node.First.RefId = node.Second.Id;
            }

            var nodeProperties = nodes.SelectMany(n => n.Inputs.Select(p => new NodeProperty()
            {
                NodeId = n.RefId,
                Name = p.Name,
                Value = p.Value?.ToString() ?? string.Empty
            }));

            // Break up large workflows into smaller chunks
            foreach (var chunk in nodeProperties.Chunk(100))
            {
                var chunkSet = chunk.ToList();

                var propertyQuery = new StringBuilder($"INSERT INTO {nameof(NodeProperty)} (NodeId, Name, Value) VALUES ");

                var propertyValues = new List<object>();
                var propertyHolders = new List<string>();

                foreach (var property in chunkSet)
                {
                    propertyValues.Add(property.NodeId);
                    propertyValues.Add(property.Name);
                    propertyValues.Add(property.Value);
                    propertyHolders.Add("(?, ?, ?)");
                }

                propertyQuery.Append(string.Join(",", propertyHolders));

                var propertyCommand = db.CreateCommand(propertyQuery.ToString(), propertyValues.ToArray());

                lock (_lock)
                {
                    propertyCommand.ExecuteNonQuery();
                }
            }
        }

        public class ReturnId
        {
            public int Id { get; set; }
        }

        public void UpdateNodes(SQLiteConnection db, IReadOnlyCollection<ComfyUINode> nodes, CancellationToken cancellationToken)
        {
            DeleteNodesInternal(db, nodes);

            AddNodesInternal(db, nodes);
        }

        private void DeleteNodesInternal(SQLiteConnection db, IReadOnlyCollection<ComfyUINode> nodes)
        {
            var imageIds = nodes.Select(d => (Image)d.ImageRef!).Select(d => d.Id).Distinct();

            InsertIds(db, "DeletedIds", imageIds);

            var delNodePropQuery = $"DELETE FROM {nameof(NodeProperty)} WHERE NodeId IN (SELECT Id FROM {nameof(Node)} WHERE ImageId IN (SELECT Id FROM DeletedIds))";
            var delNodePropCommand = db.CreateCommand(delNodePropQuery);

            lock (_lock)
            {
                delNodePropCommand.ExecuteNonQuery();
            }

            var delNodeQuery = $"DELETE FROM {nameof(Node)} WHERE ImageId IN (SELECT Id FROM DeletedIds)";
            var delNodeCommand = db.CreateCommand(delNodeQuery);
            
            lock (_lock)
            {
                delNodeCommand.ExecuteNonQuery();
            }
        }

        public List<string> GetDistinctNodeNames(int limit = 500)
        {
            using var db = new SQLiteConnection(DatabasePath, SQLiteOpenFlags.ReadOnly | SQLiteOpenFlags.FullMutex);
            db.BusyTimeout = TimeSpan.FromSeconds(5.0);
            return db.QueryScalars<string>(
                "SELECT Name FROM Node WHERE Name IS NOT NULL AND Name != '' GROUP BY Name ORDER BY COUNT(*) DESC, Name ASC LIMIT ?",
                limit);
        }

        public List<string> GetDistinctNodeProperties(string? nodeName = null, int limit = 500)
        {
            using var db = new SQLiteConnection(DatabasePath, SQLiteOpenFlags.ReadOnly | SQLiteOpenFlags.FullMutex);
            db.BusyTimeout = TimeSpan.FromSeconds(5.0);

            var trimmedNode = nodeName?.Trim();
            if (string.IsNullOrEmpty(trimmedNode))
            {
                return db.QueryScalars<string>(
                    "SELECT Name FROM NodeProperty WHERE Name IS NOT NULL AND Name != '' GROUP BY Name ORDER BY COUNT(*) DESC, Name ASC LIMIT ?",
                    limit);
            }

            if (trimmedNode.Contains('*'))
            {
                var pattern = trimmedNode.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_").Replace("*", "%");
                return db.QueryScalars<string>(
                    @"SELECT np.Name FROM NodeProperty np INNER JOIN Node n ON n.Id = np.NodeId WHERE n.Name LIKE ? ESCAPE '\' AND np.Name IS NOT NULL AND np.Name != '' GROUP BY np.Name ORDER BY COUNT(*) DESC, np.Name ASC LIMIT ?",
                    pattern, limit);
            }

            return db.QueryScalars<string>(
                "SELECT np.Name FROM NodeProperty np INNER JOIN Node n ON n.Id = np.NodeId WHERE n.Name = ? COLLATE NOCASE AND np.Name IS NOT NULL AND np.Name != '' GROUP BY np.Name ORDER BY COUNT(*) DESC, np.Name ASC LIMIT ?",
                trimmedNode, limit);
        }

        public List<string> GetDistinctNodePropertyValues(string? nodeName, string? propertyName, string? search = null, int limit = 40)
        {
            using var db = new SQLiteConnection(DatabasePath, SQLiteOpenFlags.ReadOnly | SQLiteOpenFlags.FullMutex);
            db.BusyTimeout = TimeSpan.FromSeconds(5.0);

            var whereParts = new List<string>
            {
                "np.Value IS NOT NULL",
                "np.Value != ''",
                "LENGTH(np.Value) <= 180"
            };
            var args = new List<object>();

            var trimmedNode = nodeName?.Trim();
            if (!string.IsNullOrEmpty(trimmedNode))
            {
                if (trimmedNode.Contains('*'))
                {
                    whereParts.Add(@"n.Name LIKE ? ESCAPE '\'");
                    args.Add(trimmedNode.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_").Replace("*", "%"));
                }
                else
                {
                    whereParts.Add("n.Name = ? COLLATE NOCASE");
                    args.Add(trimmedNode);
                }
            }

            var trimmedProp = propertyName?.Trim();
            if (!string.IsNullOrEmpty(trimmedProp))
            {
                if (trimmedProp.Contains('*'))
                {
                    whereParts.Add(@"np.Name LIKE ? ESCAPE '\'");
                    args.Add(trimmedProp.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_").Replace("*", "%"));
                }
                else
                {
                    whereParts.Add("np.Name = ? COLLATE NOCASE");
                    args.Add(trimmedProp);
                }
            }

            var trimmedSearch = search?.Trim();
            if (!string.IsNullOrEmpty(trimmedSearch))
            {
                whereParts.Add(@"np.Value LIKE ? ESCAPE '\'");
                args.Add("%" + trimmedSearch.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_") + "%");
            }

            args.Add(limit);

            var sql = $"SELECT np.Value FROM NodeProperty np INNER JOIN Node n ON n.Id = np.NodeId WHERE {string.Join(" AND ", whereParts)} GROUP BY np.Value ORDER BY COUNT(*) DESC, np.Value ASC LIMIT ?";
            return db.QueryScalars<string>(sql, args.ToArray());
        }
    }
}
