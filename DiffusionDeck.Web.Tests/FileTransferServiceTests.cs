using DiffusionDeck.Database;
using DiffusionDeck.Database.Models;
using DiffusionDeck.IO;
using DiffusionDeck.Web.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace DiffusionDeck.Web.Tests;

[Collection("WebServices")]
public class FileTransferServiceTests
{
    [Fact]
    public void FormatAllParameters_PrefersFileParamsAndFallsBackToImageAndHandlesEmpty()
    {
        var empty = FileTransferService.FormatAllParameters(new Image(), null);
        Assert.Equal(string.Empty, empty);

        var img = new Image
        {
            Prompt = "img prompt",
            NegativePrompt = "img neg",
            Steps = 20,
            Sampler = "Euler",
            CFGScale = 7m,
            Seed = 111,
            Width = 512,
            Height = 768,
            ModelHash = "abc",
            Model = "modelA"
        };
        var fromImg = FileTransferService.FormatAllParameters(img, null);
        Assert.Contains("img prompt", fromImg);
        Assert.Contains("Negative prompt: img neg", fromImg);
        Assert.Contains("Steps: 20", fromImg);
        Assert.Contains("Size: 512x768", fromImg);

        var fp = new FileParameters
        {
            Prompt = "fp prompt",
            OtherParameters = "custom other"
        };
        var fromFp = FileTransferService.FormatAllParameters(img, fp);
        Assert.Contains("fp prompt", fromFp);
        Assert.Contains("custom other", fromFp);
        Assert.DoesNotContain("Steps: 20", fromFp);
    }

    [Fact]
    public async Task IsInsideRootFolder_AndQuickCopyMemory_WorkProperly()
    {
        WebTestHelper.CleanAppDataFiles();
        var (store, tempDir) = await WebTestHelper.CreateTempDbAsync();
        try
        {
            var root = Path.Combine(tempDir, "root");
            var root2 = Path.Combine(tempDir, "root2");
            var sub = Path.Combine(root, "sub");
            Directory.CreateDirectory(root);
            Directory.CreateDirectory(root2);
            Directory.CreateDirectory(sub);
            store.AddRootFolder(root, true, true);

            var settings = new SettingsService(NullLogger<SettingsService>.Instance);
            var svc = new FileTransferService(store, settings, NullLogger<FileTransferService>.Instance);

            Assert.True(svc.IsInsideRootFolder(root));
            Assert.True(svc.IsInsideRootFolder(sub));
            Assert.False(svc.IsInsideRootFolder(root2)); // boundary check

            svc.RememberQuickCopyFolder("   ");
            for (int i = 0; i < 10; i++)
            {
                svc.RememberQuickCopyFolder(Path.Combine(tempDir, $"dir{i}"));
            }
            Assert.Equal(8, settings.Current.QuickCopyFolders.Count);
            Assert.Equal(Path.Combine(tempDir, "dir9"), settings.Current.QuickCopyFolders[0]);

            // Re-remembering moves to front without duplicating
            svc.RememberQuickCopyFolder(Path.Combine(tempDir, "dir5"));
            Assert.Equal(8, settings.Current.QuickCopyFolders.Count);
            Assert.Equal(Path.Combine(tempDir, "dir5"), settings.Current.QuickCopyFolders[0]);

            svc.RemoveQuickCopyFolder(Path.Combine(tempDir, "dir5"));
            Assert.DoesNotContain(Path.Combine(tempDir, "dir5"), settings.Current.QuickCopyFolders);
        }
        finally
        {
            store.Close();
            WebTestHelper.DeleteTempDir(tempDir);
        }
    }

    [Fact]
    public async Task CopyAndMoveFiles_HandlesSidecarCollisionsMissingAndDbUpdates()
    {
        WebTestHelper.CleanAppDataFiles();
        var (store, tempDir) = await WebTestHelper.CreateTempDbAsync();
        try
        {
            var root = Path.Combine(tempDir, "root");
            var inRootDest = Path.Combine(root, "dest_in");
            var outRootDest = Path.Combine(tempDir, "dest_out");
            Directory.CreateDirectory(root);
            var rootId = store.AddRootFolder(root, true, true);

            var src1 = Path.Combine(root, "a.png");
            var src1Txt = Path.Combine(root, "a.txt");
            File.WriteAllBytes(src1, [1, 2, 3]);
            File.WriteAllText(src1Txt, "meta");
            var id1 = WebTestHelper.SeedImage(store, rootId, root, "a.png");

            var src2 = Path.Combine(root, "b.png");
            File.WriteAllBytes(src2, [4, 5, 6]);
            var id2 = WebTestHelper.SeedImage(store, rootId, root, "b.png");

            var settings = new SettingsService(NullLogger<SettingsService>.Instance);
            var svc = new FileTransferService(store, settings, NullLogger<FileTransferService>.Instance);

            // Copy including same-directory collision and missing file
            var sameDirCopy = await svc.CopyFilesToFolderAsync(
                [new ImagePath { Id = id1, Path = src1 }, new ImagePath { Id = 999, Path = Path.Combine(root, "missing.png") }],
                root);
            Assert.Equal(1, sameDirCopy.Succeeded);
            Assert.Equal(1, sameDirCopy.Failed);
            Assert.True(sameDirCopy.DestinationInRoot);
            Assert.True(File.Exists(Path.Combine(root, "a (1).png")));
            Assert.True(File.Exists(Path.Combine(root, "a (1).txt")));

            // Move inside root updates DB path; same dir is skipped
            var moveIn = await svc.MoveFilesToFolderAsync(
                [new ImagePath { Id = id1, Path = src1 }],
                inRootDest);
            Assert.Equal(1, moveIn.Succeeded);
            Assert.True(moveIn.DestinationInRoot);
            Assert.Equal(Path.Combine(inRootDest, "a.png"), store.GetImage(id1).Path);
            Assert.True(File.Exists(Path.Combine(inRootDest, "a.txt")));

            var moveSame = await svc.MoveFilesToFolderAsync(
                [new ImagePath { Id = id1, Path = Path.Combine(inRootDest, "a.png") }],
                inRootDest);
            Assert.Equal(1, moveSame.Skipped);

            // Move outside root removes record from DB
            var moveOut = await svc.MoveFilesToFolderAsync(
                [new ImagePath { Id = id2, Path = src2 }, new ImagePath { Id = 888, Path = Path.Combine(root, "nope.png") }],
                outRootDest);
            Assert.Equal(1, moveOut.Succeeded);
            Assert.Equal(1, moveOut.Failed);
            Assert.False(moveOut.DestinationInRoot);
            Assert.False(store.ImageExists(src2));
            Assert.True(File.Exists(Path.Combine(outRootDest, "b.png")));
        }
        finally
        {
            store.Close();
            WebTestHelper.DeleteTempDir(tempDir);
        }
    }
}
