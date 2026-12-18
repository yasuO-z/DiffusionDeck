using DiffusionDeck.Common;
using DiffusionDeck.Common.Query;
using DiffusionDeck.Database.Models;
using System;
using System.Reflection.Emit;
using System.Text;
using System.Xml.Linq;

namespace DiffusionDeck.Database
{

    public partial class DataStore
    {
        public IEnumerable<Tag> GetTags()
        {
            using var db = OpenConnection();

            var query = $"SELECT Id, Name FROM Tag ORDER BY Name";

            var models = db.Query<Tag>(query);

            db.Close();

            return models;
        }

        public IEnumerable<TagCount> GetTagsWithCount()
        {
            using var db = OpenConnection();

            var query = $"SELECT Id, Name, (SELECT COUNT(1) FROM {nameof(ImageTag)} IT WHERE T.Id = IT.TagId) AS [Count] FROM Tag T ORDER BY Name";

            var models = db.Query<TagCount>(query);

            db.Close();

            return models;
        }


        public int CreateTag(string name)
        {
            using var db = OpenConnection();

            lock (_lock)
            {
                var existing = db.ExecuteScalar<int?>("SELECT Id FROM Tag WHERE Name = ? COLLATE NOCASE LIMIT 1", name);
                if (existing.HasValue)
                {
                    return existing.Value;
                }

                var id = db.ExecuteScalar<int>("INSERT INTO Tag (Name) VALUES (?) RETURNING Id", name);
                return id;
            }
        }

        public void UpdateTag(int id, string name)
        {
            using var db = OpenConnection();

            var command = db.CreateCommand("UPDATE Tag SET Name = ? WHERE Id = ?", name, id);

            lock (_lock)
            {
                command.ExecuteNonQuery();
            }

            db.Close();
        }

        public void RemoveTag(int id)
        {
            using var db = OpenConnection();

            lock (_lock)
            {
                db.BeginTransaction();
                db.Execute("DELETE FROM ImageTag WHERE TagId = ?", id);
                db.Execute("DELETE FROM Tag WHERE Id = ?", id);
                db.Commit();
            }

            db.Close();
        }

        private class TagIdTemp
        {
            public int TagId { get; set; }
        }

        public IEnumerable<int> GetImageTags(int id)
        {
            using var db = OpenConnection();

            var query = $"SELECT TagId FROM ImageTag WHERE ImageId = {id}";

            var results = db.Query<TagIdTemp>(query);

            db.Close();

            return results.Select(d => d.TagId).ToList();
        }

        public void AddImageTag(int id, int tagId)
        {
            using var db = OpenConnection();

            var command = db.CreateCommand("INSERT OR IGNORE INTO ImageTag (ImageId, TagId) VALUES (?,?)", id, tagId);

            lock (_lock)
            {
                command.ExecuteNonQuery();
            }

            db.Close();
        }

        public void RemoveImageTag(int id, int tagId)
        {
            using var db = OpenConnection();

            var command = db.CreateCommand("DELETE FROM ImageTag WHERE ImageId = ? AND TagId = ?", id, tagId);

            lock (_lock)
            {
                command.ExecuteNonQuery();
            }

            db.Close();
        }

        public void AddImagesTag(IEnumerable<int> ids, int tagId)
        {
            var idList = ids.Distinct().ToList();
            if (idList.Count == 0) return;

            using var db = OpenConnection();

            var values = idList.Select(id => $"({id}, {tagId})");

            var command = db.CreateCommand($"INSERT OR IGNORE INTO ImageTag (ImageId, TagId) VALUES {string.Join(", ", values)}");

            lock (_lock)
            {
                command.ExecuteNonQuery();
            }

            db.Close();
        }

        public void RemoveImagesTag(IEnumerable<int> ids, int tagId)
        {
            var idList = ids.Distinct().ToList();
            if (idList.Count == 0) return;

            using var db = OpenConnection();

            var command = db.CreateCommand($"DELETE FROM ImageTag WHERE ImageId IN ({string.Join(", ", idList)}) AND TagId = ?", tagId);

            lock (_lock)
            {
                command.ExecuteNonQuery();
            }

            db.Close();
        }

        public Dictionary<int, int> GetTagCountsForImages(IEnumerable<int> imageIds)
        {
            var idList = imageIds.Distinct().ToList();
            if (idList.Count == 0) return new Dictionary<int, int>();

            using var db = OpenConnection();
            var selectedIds = InsertIds(db, "SelectedTagCountIds", idList);
            var rows = db.Query<IdCountRow>(
                $"SELECT TagId AS Id, COUNT(DISTINCT ImageId) AS Count FROM {nameof(ImageTag)} WHERE ImageId IN {selectedIds} GROUP BY TagId");
            db.Close();

            return rows.ToDictionary(r => r.Id, r => r.Count);
        }
    }
}
