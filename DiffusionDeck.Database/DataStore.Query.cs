using DiffusionDeck.Database.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Xml.Linq;
using DiffusionDeck.Common.Query;

namespace DiffusionDeck.Database
{
    public partial class DataStore
    {
        public bool QueryExists(string name)
        {
            using var db = OpenConnection();

            var count = db.ExecuteScalar<int>("SELECT COUNT(1) FROM Query WHERE Name = ?", name);

            db.Close();

            return count == 1;
        }

        public void CreateOrUpdateQuery(string name, QueryOptions queryOptions)
        {
            var json = JsonSerializer.Serialize(queryOptions);
            var now = DateTime.Now;

            using var db = OpenConnection();

            var command = db.CreateCommand(
                "INSERT INTO Query (Name, QueryJson, CreatedDate, ModifiedDate) VALUES (?,?,?,?) " +
                "ON CONFLICT (Name) DO UPDATE SET QueryJson = excluded.QueryJson, ModifiedDate = excluded.ModifiedDate",
                name, json, now, now);

            lock (_lock)
            {
                command.ExecuteNonQuery();
            }

            db.Close();
        }


        public IEnumerable<QueryItem> GetQueries()
        {
            using var db = OpenConnection();

            var items = db.Query<QueryItem>("SELECT Id, Name, CreatedDate FROM Query ORDER BY Name ASC");

            db.Close();

            return items;
        }

        public QueryOptions? GetQuery(int id)
        {
            using var db = OpenConnection();

            var queries = db.Query<Query>("SELECT Id, Name, QueryJson, CreatedDate, ModifiedDate FROM Query WHERE Id = ?", id);

            db.Close();

            if (queries.Count == 0 || string.IsNullOrWhiteSpace(queries[0].QueryJson))
            {
                return null;
            }

            return JsonSerializer.Deserialize<QueryOptions>(queries[0].QueryJson);
        }

        public void RenameQuery(int id, string name)
        {
            using var db = OpenConnection();

            var command = db.CreateCommand("UPDATE Query SET Name = ?, ModifiedDate = ? WHERE Id = ?", name, DateTime.Now, id);

            lock (_lock)
            {
                command.ExecuteNonQuery();
            }

            db.Close();
        }

        public void RemoveQuery(int id)
        {
            using var db = OpenConnection();

            var command = db.CreateCommand("DELETE FROM Query WHERE Id = ?", id);

            lock (_lock)
            {
                command.ExecuteNonQuery();
            }

            db.Close();
        }

    }
}
