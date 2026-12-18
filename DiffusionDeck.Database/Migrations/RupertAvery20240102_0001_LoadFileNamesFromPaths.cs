using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace DiffusionDeck.Database
{
    public partial class Migrations
    {
        private class ImagePathRow
        {
            public int Id { get; set; }
            public string? Path { get; set; }
        }

        [Migrate]
        private string RupertAvery20240102_0001_LoadFileNamesFromPaths()
        {
            var rows = _db.Query<ImagePathRow>("SELECT Id, Path FROM Image WHERE FileName IS NULL OR FileName = ''");

            if (rows.Count > 0)
            {
                _db.RunInTransaction(() =>
                {
                    foreach (var row in rows)
                    {
                        if (string.IsNullOrEmpty(row.Path)) continue;
                        var normalized = row.Path.Replace('\\', '/');
                        var fileName = Path.GetFileName(normalized);
                        _db.Execute("UPDATE Image SET FileName = ? WHERE Id = ?", fileName, row.Id);
                    }
                });
            }

            return ";";
        }
    }
}
