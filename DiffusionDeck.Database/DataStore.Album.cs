using DiffusionDeck.Database.Models;

namespace DiffusionDeck.Database
{
    public partial class DataStore
    {

        public IEnumerable<AlbumListItem> GetAlbumsView()
        {
            using var db = OpenConnection();

            var lists = db.Query<AlbumListItem>($"SELECT A.Id, A.Name, A.[Order], A.LastUpdated, (SELECT COUNT(1) FROM {nameof(AlbumImage)} AI WHERE A.Id = AI.AlbumId) AS ImageCount FROM {nameof(Album)} A");

            db.Close();

            return lists;
        }

        public void RenameAlbum(int id, string name)
        {
            using var db = OpenConnection();

            var query = $"UPDATE {nameof(Album)} SET Name = @Name WHERE Id = @Id";

            var command = db.CreateCommand(query);

            command.Bind("@Name", name);
            command.Bind("@Id", id);

            lock (_lock)
            {
                command.ExecuteNonQuery();
            }

            db.Close();
        }

        public Album? GetAlbum(int id)
        {
            using var db = OpenConnection();

            var query = $"SELECT * FROM {nameof(Album)} WHERE Id = @Id LIMIT 1";

            var command = db.CreateCommand(query);

            command.Bind("@Id", id);

            var album = command.ExecuteQuery<Album>();

            db.Close();

            if (album.Count < 1)
                return null;

            return album[0];
        }


        //public Album GetAlbumByName(string name)
        //{
        //    using var db = OpenConnection();

        //    var query = $"SELECT * FROM {nameof(Album)} WHERE Name = @Name LIMIT 1";

        //    var command = db.CreateCommand(query);

        //    command.Bind("@Name", name);

        //    var album = command.ExecuteQuery<Album>();

        //    db.Close();

        //    return album[0];
        //}

        public Album CreateAlbum(Album album)
        {
            using var db = OpenConnection();

            var query = $"INSERT INTO {nameof(Album)} (Name, LastUpdated) VALUES (@Name, @LastUpdated)";

            var command = db.CreateCommand(query);

            command.Bind("@Name", album.Name);
            command.Bind("@LastUpdated", DateTime.Now);

            command.ExecuteNonQuery();

            var sql = "select last_insert_rowid();";

            command = db.CreateCommand(sql);

            album.Id = command.ExecuteScalar<int>();

            return album;
        }

        //public void CleanupOrphanedAlbumImages()
        //{
        //    using var db = OpenConnection();

        //    var query = "DELETE FROM AlbumImage WHERE AlbumId IN (SELECT AlbumId FROM AlbumImage WHERE AlbumId NOT IN (SELECT Id FROM Album))";

        //    var command = db.CreateCommand(query);

        //    command.ExecuteNonQuery();


        //    query = "DELETE FROM AlbumImage WHERE ImageId NOT IN(SELECT Id FROM Image)";

        //    command = db.CreateCommand(query);

        //    command.ExecuteNonQuery();

        //}

        public void RemoveAlbum(int id)
        {
            using var db = OpenConnection();

            lock (_lock)
            {
                db.BeginTransaction();

                var query = $"DELETE FROM {nameof(AlbumImage)} WHERE AlbumId = @Id";

                var command = db.CreateCommand(query);

                command.Bind("@Id", id);

                lock (_lock)
                {
                    command.ExecuteNonQuery();
                }

                query = $"DELETE FROM {nameof(Album)} WHERE Id = @Id";

                command = db.CreateCommand(query);

                command.Bind("@Id", id);

                command.ExecuteNonQuery();
                db.Commit();
            }

        }

        public bool AddImagesToAlbum(int albumId, IEnumerable<int> imageIds)
        {
            //add a check to make sure that album exists
            if (GetAlbum(albumId) == null)
                return false;

            using var db = OpenConnection();

            lock (_lock)
            {
                db.BeginTransaction();

                var selectedIds = InsertIds(db, "SelectedIds", imageIds);

                var query = $"INSERT INTO {nameof(AlbumImage)} (AlbumId, ImageId) " +
                            $"SELECT @AlbumId, S.Id FROM {selectedIds} S " +
                            $"WHERE NOT EXISTS (SELECT 1 FROM {nameof(AlbumImage)} E WHERE E.AlbumId = @AlbumId AND E.ImageId = S.Id)";

                var command = db.CreateCommand(query);
                command.Bind("@AlbumId", albumId);
                command.ExecuteNonQuery();

                query = $"UPDATE {nameof(Album)} SET LastUpdated = @LastUpdated WHERE Id = @Id";

                command = db.CreateCommand(query);

                command.Bind("@LastUpdated", DateTime.Now);
                command.Bind("@Id", albumId);


                command.ExecuteNonQuery();

                db.Commit();
            }

            return true;
        }

        public int RemoveImagesFromAlbum(int albumId, IEnumerable<int> imageIds)
        {
            using var db = OpenConnection();

            lock (_lock)
            {
                var selectedIds = InsertIds(db, "SelectedIds", imageIds);

                var query = $"DELETE FROM {nameof(AlbumImage)}  WHERE AlbumId = @AlbumId AND ImageId IN {selectedIds}";

                var command = db.CreateCommand(query);
                command.Bind("@AlbumId", albumId);

                int affected = 0;

                affected = command.ExecuteNonQuery();

                return affected;
            }

        }

        private class IdCountRow
        {
            public int Id { get; set; }
            public int Count { get; set; }
        }

        public Dictionary<int, int> GetAlbumCountsForImages(IEnumerable<int> imageIds)
        {
            var idList = imageIds.Distinct().ToList();
            if (idList.Count == 0) return new Dictionary<int, int>();

            using var db = OpenConnection();
            var selectedIds = InsertIds(db, "SelectedAlbumCountIds", idList);
            var rows = db.Query<IdCountRow>(
                $"SELECT AlbumId AS Id, COUNT(DISTINCT ImageId) AS Count FROM {nameof(AlbumImage)} WHERE ImageId IN {selectedIds} GROUP BY AlbumId");
            db.Close();

            return rows.ToDictionary(r => r.Id, r => r.Count);
        }
    }
}
