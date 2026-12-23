using System.Collections.Concurrent;
using System.Diagnostics;
using DiffusionDeck.Database.Models;
using SQLite;

namespace DiffusionDeck.Database;

public partial class DataStore
{
    private readonly Lock _lock = new();

    public string DatabasePath { get; }

    public bool RescanRequired { get; set; }

    private SQLiteConnection? _readOnlyConnection;
    private readonly ConcurrentBag<SQLiteConnection> _readOnlyPool = new();
    private const int MaxReadOnlyPoolSize = 8;
    private int _poolGeneration;

    private (SQLiteConnection Connection, int Generation) RentReadonlyConnection()
    {
        var generation = Volatile.Read(ref _poolGeneration);
        if (_readOnlyPool.TryTake(out var pooled))
        {
            return (pooled, generation);
        }

        var conn = new SQLiteConnection(DatabasePath, SQLiteOpenFlags.ReadOnly | SQLiteOpenFlags.FullMutex)
        {
            BusyTimeout = TimeSpan.FromSeconds(5.0)
        };
        conn.Execute("pragma cache_size=-16000");
        return (conn, generation);
    }

    private void ReturnReadonlyConnection(SQLiteConnection db, int generation, bool faulted)
    {
        if (!faulted && Volatile.Read(ref _poolGeneration) == generation && _readOnlyPool.Count < MaxReadOnlyPoolSize)
        {
            _readOnlyPool.Add(db);
            return;
        }

        try
        {
            db.Close();
            db.Dispose();
        }
        catch { }
    }

    public SQLiteConnection OpenReadonlyConnection()
    {
        lock (_lock)
        {
            if (_readOnlyConnection == null)
            {
                _readOnlyConnection = new SQLiteConnection(DatabasePath, SQLiteOpenFlags.ReadOnly | SQLiteOpenFlags.FullMutex)
                {
                    BusyTimeout = TimeSpan.FromSeconds(5.0)
                };
                _readOnlyConnection.Execute("pragma cache_size=-1000000");
            }

            return _readOnlyConnection;
        }
    }

    public SQLiteConnection OpenConnection()
    {
        var db = new SQLiteConnection(DatabasePath, SQLiteOpenFlags.ReadWrite | SQLiteOpenFlags.Create | SQLiteOpenFlags.FullMutex, storeDateTimeAsTicks: true)
        {
            BusyTimeout = TimeSpan.FromSeconds(5.0)
        };
        db.ExecuteScalar<string>("PRAGMA synchronous=NORMAL;");
        db.ExecuteScalar<string>("PRAGMA temp_store=MEMORY;");
#if DEBUG
        if (Debugger.IsAttached)
        {
            db.Trace = true;
            db.Tracer = (args) => Debug.WriteLine(args);
        }
#endif
        return db;
    }

    public DataStore(string databasePath)
    {
        DatabasePath = databasePath;
    }

    public async Task Create(Func<object> notify, Action<object> complete)
    {
        var databaseDir = Path.GetDirectoryName(DatabasePath);

        if (!string.IsNullOrEmpty(databaseDir) && !Directory.Exists(databaseDir))
        {
            Directory.CreateDirectory(databaseDir);
        }

        using var db = OpenConnection();
        db.ExecuteScalar<string>("PRAGMA journal_mode=WAL;");

        var migrations = new Migrations(db);

        if (migrations.RequiresMigration(MigrationType.Pre))
        {
            var handle = notify?.Invoke();
            try
            {
                await Task.Run(() => migrations.Update(MigrationType.Pre));
            }
            finally
            {
                if (handle != null)
                {
                    complete?.Invoke(handle);
                }
            }
        }

        await Task.Run(() =>
        {
            object? handle = null;

            try
            {
                db.CreateTable<Image>();
                db.CreateIndex<Image>(image => image.RootFolderId);
                db.CreateIndex<Image>(image => image.FolderId);
                db.CreateIndex<Image>(image => image.Path, true);
                db.CreateIndex<Image>(image => image.FileName);
                db.CreateIndex<Image>(image => image.ModelHash);
                db.CreateIndex<Image>(image => image.Model);
                db.CreateIndex<Image>(image => image.Seed);
                db.CreateIndex<Image>(image => image.Sampler);
                db.CreateIndex<Image>(image => image.Height);
                db.CreateIndex<Image>(image => image.Width);
                db.CreateIndex<Image>(image => image.CFGScale);
                db.CreateIndex<Image>(image => image.Steps);
                db.CreateIndex<Image>(image => image.AestheticScore);
                db.CreateIndex<Image>(image => image.Favorite);
                db.CreateIndex<Image>(image => image.Rating);
                db.CreateIndex<Image>(image => image.ForDeletion);
                db.CreateIndex<Image>(image => image.NSFW);
                db.CreateIndex<Image>(image => image.Unavailable);
                db.CreateIndex<Image>(image => image.CreatedDate);
                db.CreateIndex<Image>(image => image.HyperNetwork);
                db.CreateIndex<Image>(image => image.HyperNetworkStrength);
                db.CreateIndex<Image>(image => image.FileSize);
                db.CreateIndex<Image>(image => image.ModifiedDate);

                db.CreateIndex<Image>(image => image.Prompt);
                db.CreateIndex<Image>(image => image.NegativePrompt);
                db.CreateIndex<Image>(image => image.Workflow);
                db.CreateIndex<Image>(image => image.WorkflowId);
                db.CreateIndex<Image>(image => image.HasError);
                db.CreateIndex<Image>(image => image.Hash);
                db.CreateIndex<Image>(image => image.ViewedDate);
                db.CreateIndex<Image>(image => image.TouchedDate);

                db.CreateCompositeIndex<Image>(image => new { image.HasError, image.CreatedDate });
                db.CreateCompositeIndex<Image>(image => new { image.ForDeletion, image.CreatedDate });
                db.CreateCompositeIndex<Image>(image => new { image.NSFW, image.CreatedDate });
                db.CreateCompositeIndex<Image>(image => new { image.Unavailable, image.CreatedDate });
                db.CreateCompositeIndex<Image>(image => new { image.ForDeletion, image.Unavailable, image.CreatedDate });
                db.CreateCompositeIndex<Image>(image => new { image.NSFW, image.ForDeletion, image.Unavailable, image.CreatedDate });
                db.CreateCompositeIndex<Image>(image => new { image.FolderId, image.CreatedDate });
                db.CreateCompositeIndex<Image>(image => new { image.Favorite, image.CreatedDate });
                db.CreateCompositeIndex<Image>(image => new { image.Type, image.CreatedDate });

                db.CreateIndex<Image>(image => image.Type);

                db.CreateTable<Tag>();
                db.CreateIndex<Tag>(tag => tag.Id);
                db.CreateIndex<Tag>(tag => tag.Name);

                db.CreateTable<ImageTag>();
                db.CreateCompositeIndex<ImageTag>(tag => new { tag.ImageId, tag.TagId }, true);
                db.CreateCompositeIndex<ImageTag>(tag => new { tag.TagId, tag.ImageId });

                db.CreateTable<Album>();
                db.CreateIndex<Album>(album => album.Name, true);
                db.CreateIndex<Album>(album => album.LastUpdated);

                CreateAlbumImageTable(db);
                db.CreateTable<AlbumImage>();
                db.CreateIndex<AlbumImage>(album => album.AlbumId);
                db.CreateIndex<AlbumImage>(album => album.ImageId);

                db.CreateTable<Node>();
                db.CreateIndex<Node>(node => node.ImageId);
                db.CreateIndex<Node>(node => node.Name);
                db.CreateCompositeIndex<Node>(node => new { node.ImageId, node.NodeId }, true);

                db.CreateTable<NodeProperty>();
                db.CreateIndex<NodeProperty>(property => property.NodeId);
                db.CreateIndex<NodeProperty>(property => property.Name);
                db.CreateIndex<NodeProperty>(property => property.Value);
                db.CreateCompositeIndex<NodeProperty>(property => new { property.Name, property.Value });

                db.CreateTable<Folder>();
                db.CreateIndex<Folder>(folder => folder.ParentId);
                db.CreateIndex<Folder>(folder => folder.Path, true);
                db.CreateIndex<Folder>(folder => folder.Archived);
                db.CreateIndex<Folder>(folder => folder.Unavailable);
                db.CreateIndex<Folder>(folder => folder.Excluded);

                db.CreateTable<Query>();
                db.CreateIndex<Query>(query => query.Name, true);

            }
            finally
            {
                if (handle != null)
                {
                    complete?.Invoke(handle);
                }
            }
        });


        if (migrations.RequiresMigration(MigrationType.Post))
        {
            var handle = notify?.Invoke();
            try
            {
                await Task.Run(() => migrations.Update(MigrationType.Post));
            }
            finally
            {
                if (handle != null)
                {
                    complete?.Invoke(handle);
                }
            }
        }


        RefreshKnownSamplers(db);

        db.Close();
    }

    private static void RefreshKnownSamplers(SQLiteConnection db)
    {
        var dbSamplers = db.QueryScalars<string>(
            "SELECT DISTINCT TRIM(Sampler) FROM Image WHERE Sampler IS NOT NULL AND TRIM(Sampler) != ''");
        QueryBuilder.SetDatabaseSamplers(dbSamplers);
    }

    void CreateAlbumImageTable(SQLiteConnection db)
    {
        const string sql = @"
        CREATE TABLE IF NOT EXISTS ""AlbumImage""(
            ""AlbumId""   integer,
            ""ImageId""   integer,
            CONSTRAINT ""FK_AlbumImage_AlbumId"" FOREIGN KEY(""AlbumId"") REFERENCES Album(""Id""),
            CONSTRAINT ""FK_AlbumImage_ImageId"" FOREIGN KEY(""ImageId"") REFERENCES Image(""Id"")
        );
        ";
        var command = db.CreateCommand(sql);
        command.ExecuteNonQuery();
    }

    public void Close()
    {
        lock (_lock)
        {
            Interlocked.Increment(ref _poolGeneration);

            while (_readOnlyPool.TryTake(out var pooled))
            {
                try
                {
                    pooled.Close();
                    pooled.Dispose();
                }
                catch { }
            }

            if (_readOnlyConnection != null)
            {
                _readOnlyConnection.Close();
                _readOnlyConnection.Dispose();
                _readOnlyConnection = null;
            }
        }
    }
}

public class ImagePath
{
    public int Id { get; set; }
    public int FolderId { get; set; }
    public string Path { get; set; } = string.Empty;
    public bool Unavailable { get; set; }
}

public class ImageFileState
{
    public int Id { get; set; }
    public int FolderId { get; set; }
    public int RootFolderId { get; set; }
    public string Path { get; set; } = string.Empty;
    public bool Unavailable { get; set; }
    public long FileSize { get; set; }
    public DateTime ModifiedDate { get; set; }
}

public class UsedPrompt
{
    public string? Prompt { get; set; }
    public int Usage { get; set; }
}
