using DiffusionDeck.ComfyUI;
using DiffusionDeck.Web.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace DiffusionDeck.Web.Tests;

[Collection("WebServices")]
public class ModelServiceAndLifecycleTests
{
    [Fact]
    public void ModelDtos_PageUrlAndAutoV2_ComputeExpectedValues()
    {
        var civ = new CivitaiModelInfo { ModelId = 123, VersionId = 456, SourceHost = "civitai.red" };
        Assert.Equal("https://civitai.red/models/123?modelVersionId=456", civ.PageUrl);
        Assert.Equal(string.Empty, new CivitaiModelInfo().PageUrl);

        var rec = new LocalModelRecord { Sha256 = "0123456789abcdef" };
        Assert.Equal("0123456789", rec.AutoV2);
        Assert.Null(new LocalModelRecord { Sha256 = "short" }.AutoV2);
    }

    [Fact]
    public void ModelService_FolderManagementAndLookups()
    {
        WebTestHelper.CleanAppDataFiles();
        var settings = new SettingsService(NullLogger<SettingsService>.Instance);
        using var svc = new ModelService(settings, NullLogger<ModelService>.Instance);

        var tempDir = WebTestHelper.CreateTempDir();
        try
        {
            var dir1 = Path.Combine(tempDir, "ckpts");
            var dir2 = Path.Combine(tempDir, "loras");
            Directory.CreateDirectory(dir1);
            Directory.CreateDirectory(dir2);

            svc.AddModelFolder("   ");
            svc.AddModelFolder(dir1, "checkpoints");
            Assert.Equal("checkpoints", svc.GetFolderCategory(dir1));

            int changed = 0;
            svc.OnChanged += () => changed++;

            var added = svc.ImportModelFolders(
                [(dir1, "checkpoints"), (dir2, "loras"), ("", null)],
                yamlSourcePath: "/tmp/extra.yaml");
            Assert.Equal(1, added);
            Assert.Equal("/tmp/extra.yaml", settings.Current.ExtraModelPathsYaml);
            Assert.Equal("loras", svc.GetFolderCategory(dir2));
            Assert.True(changed >= 1);

            Assert.Empty(svc.GetLocalModels());
            Assert.Null(svc.GetLocalPreviewPathByKey(""));
            Assert.Null(svc.GetCachedCivitaiByHash(null));
            var (local, civ) = svc.MatchLibraryModel("missing", "deadbeef");
            Assert.Null(local);
            Assert.Null(civ);

            svc.RemoveModelFolder(dir1);
            Assert.Null(svc.GetFolderCategory(dir1));
        }
        finally
        {
            WebTestHelper.DeleteTempDir(tempDir);
        }
    }

    [Fact]
    public async Task AppShutdownService_CancelsAndStopsApplicationOnce()
    {
        WebTestHelper.CleanAppDataFiles();
        var (store, tempDir) = await WebTestHelper.CreateTempDbAsync();
        try
        {
            var settings = new SettingsService(NullLogger<SettingsService>.Instance);
            var scan = new ScanService(store, new NodePropertyCache(), settings, NullLogger<ScanService>.Instance);
            using var model = new ModelService(settings, NullLogger<ModelService>.Instance);
            var lifetime = new FakeHostApplicationLifetime();

            var shutdown = new AppShutdownService(lifetime, scan, model, NullLogger<AppShutdownService>.Instance);
            Assert.False(shutdown.IsBusy);
            Assert.False(shutdown.IsShuttingDown);

            shutdown.RequestShutdown(delayMs: 0);
            shutdown.RequestShutdown(delayMs: 0); // idempotent second call
            Assert.True(shutdown.IsShuttingDown);

            for (int i = 0; i < 50 && lifetime.StopCallCount == 0; i++)
            {
                await Task.Delay(20);
            }
            Assert.Equal(1, lifetime.StopCallCount);
        }
        finally
        {
            store.Close();
            WebTestHelper.DeleteTempDir(tempDir);
        }
    }

    [Fact]
    public async Task MaintenanceService_ClearsCacheAndResetsDataWithAndWithoutRoots()
    {
        WebTestHelper.CleanAppDataFiles();
        var (store, tempDir) = await WebTestHelper.CreateTempDbAsync();
        try
        {
            var root = Path.Combine(tempDir, "root");
            Directory.CreateDirectory(root);
            var rootId = store.AddRootFolder(root, true, true);
            WebTestHelper.SeedImage(store, rootId, root, "a.png");

            var settings = new SettingsService(NullLogger<SettingsService>.Instance);
            var thumbs = new ThumbnailService(NullLogger<ThumbnailService>.Instance);
            var scan = new ScanService(store, new NodePropertyCache(), settings, NullLogger<ScanService>.Instance);
            var maint = new MaintenanceService(store, settings, thumbs, scan, NullLogger<MaintenanceService>.Instance);

            Assert.True(maint.ClearThumbnailCache() >= 0);

            int beforeCount = 0;
            int afterCount = 0;
            maint.OnBeforeDataReset += () => { beforeCount++; return Task.CompletedTask; };
            maint.OnDataReset += () => afterCount++;

            settings.Update(s => s.PageSize = 55);
            await maint.ResetAllDataAsync(preserveRootFolders: true);
            Assert.Equal(1, beforeCount);
            Assert.Equal(1, afterCount);
            Assert.Equal(0, store.GetTotal());
            Assert.Single(store.GetRootFolders());
            Assert.Equal(100, settings.Current.PageSize);
            Assert.True(settings.Current.FolderWatchInitialized);

            await maint.ResetAllDataAsync(preserveRootFolders: false);
            Assert.Empty(store.GetRootFolders());
        }
        finally
        {
            store.Close();
            WebTestHelper.DeleteTempDir(tempDir);
        }
    }
}
