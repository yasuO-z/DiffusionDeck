using DiffusionDeck.Web.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace DiffusionDeck.Web.Tests;

[Collection("WebServices")]
public class UnavailableFilesServiceTests
{
    [Fact]
    public async Task ScanRestoreAndPurge_HandlesMissingRestoredOfflineExcludedAndBoundaries()
    {
        var (store, tempDir) = await WebTestHelper.CreateTempDbAsync();
        try
        {
            var root = Path.Combine(tempDir, "root");
            var root2 = Path.Combine(tempDir, "root2");
            var excluded = Path.Combine(root, "excluded");
            var offlineRoot = Path.Combine(tempDir, "offline");
            Directory.CreateDirectory(root);
            Directory.CreateDirectory(root2);
            Directory.CreateDirectory(excluded);

            var rootId = store.AddRootFolder(root, true, true);
            var root2Id = store.AddRootFolder(root2, true, true);
            var offlineId = store.AddRootFolder(offlineRoot, true, true);

            // Mark excluded subfolder
            using (var db = store.OpenConnection())
            {
                var cache = new Dictionary<string, DiffusionDeck.Database.Models.Folder>();
                store.EnsureFolderExists(db, excluded, cache, out var exId);
                db.Execute("UPDATE Folder SET Excluded = 1 WHERE Id = ?", exId);
            }

            var presentFile = Path.Combine(root, "present.png");
            File.WriteAllBytes(presentFile, [1]);
            var presentId = WebTestHelper.SeedImage(store, rootId, root, "present.png");
            var missingId = WebTestHelper.SeedImage(store, rootId, root, "missing.png");
            var excludedMissingId = WebTestHelper.SeedImage(store, rootId, excluded, "ignored.png");
            var root2MissingId = WebTestHelper.SeedImage(store, root2Id, root2, "other_root.png");
            var offlineMissingId = WebTestHelper.SeedImage(store, offlineId, offlineRoot, "offline.png");

            var svc = new UnavailableFilesService(store, NullLogger<UnavailableFilesService>.Instance);

            // Scan root only, skipping offline roots
            var res1 = await svc.ScanAsync([rootId, offlineId], includeOfflineRoots: false, UnavailableScanAction.MarkUnavailable);
            Assert.Equal(2, res1.CheckedCount); // present + missing (excluded & root2 ignored)
            Assert.Equal(1, res1.MissingCount);
            Assert.Equal(1, res1.OfflineRootCount);
            Assert.Equal(1, svc.GetUnavailableCount());
            Assert.False(store.GetImage(excludedMissingId).Unavailable);
            Assert.False(store.GetImage(root2MissingId).Unavailable);
            Assert.False(store.GetImage(offlineMissingId).Unavailable);

            // Mark missing file back on disk -> RestoreAvailableAsync
            File.WriteAllBytes(Path.Combine(root, "missing.png"), [2]);
            var restored = await svc.RestoreAvailableAsync();
            Assert.Equal(1, restored);
            Assert.Equal(0, svc.GetUnavailableCount());

            // Delete file again and scan with MarkForDeletion
            File.Delete(Path.Combine(root, "missing.png"));
            var res2 = await svc.ScanAsync([rootId], includeOfflineRoots: false, UnavailableScanAction.MarkForDeletion);
            Assert.Equal(1, res2.MissingCount);
            Assert.True(store.GetImage(missingId).ForDeletion);
            Assert.True(store.GetImage(missingId).Unavailable);

            // PurgeAllUnavailableFromDatabase removes marked records
            var purged = svc.PurgeAllUnavailableFromDatabase();
            Assert.Equal(1, purged);
            Assert.Equal(0, svc.GetUnavailableCount());
            Assert.True(store.ImageExists(presentFile));

            // RemoveFromDatabase action with includeOfflineRoots = true
            var res3 = await svc.ScanAsync([offlineId], includeOfflineRoots: true, UnavailableScanAction.RemoveFromDatabase);
            Assert.Equal(1, res3.MissingCount);
            Assert.False(store.ImageExists(Path.Combine(offlineRoot, "offline.png")));

            Assert.NotNull(store.GetImage(presentId));
        }
        finally
        {
            store.Close();
            WebTestHelper.DeleteTempDir(tempDir);
        }
    }
}
