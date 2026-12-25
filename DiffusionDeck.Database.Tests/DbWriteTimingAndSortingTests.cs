using System.Diagnostics;

namespace DiffusionDeck.Database.Tests;

public class DbWriteTimingAndSortingTests
{
    [Fact]
    public void DbWriteTiming_DefaultsAndTicksToMsAndTotalAndAddFrom()
    {
        var empty = new DbWriteTiming();
        Assert.Equal(0, empty.TotalMeasuredTicks);
        Assert.Equal(0.0, DbWriteTiming.TicksToMs(0));
        Assert.Equal(1000.0, DbWriteTiming.TicksToMs(Stopwatch.Frequency), precision: 6);

        var t1 = new DbWriteTiming
        {
            EnsureFolderTicks = 10,
            EnsureFolderCalls = 1,
            EnsureFolderDbLookups = 2,
            PrepareTicks = 20,
            ImageInsertSqlTicks = 30,
            ImageUpdateSqlTicks = 40,
            NodeDeleteTicks = 50,
            NodeInsertTicks = 60,
            NodePropertyInsertTicks = 70,
            NodePropertyChunks = 3,
            CommitTicks = 80,
            RegisterSamplersTicks = 90
        };

        Assert.Equal(DbWriteTiming.TicksToMs(10), t1.EnsureFolderMs);
        Assert.Equal(DbWriteTiming.TicksToMs(20), t1.PrepareMs);
        Assert.Equal(DbWriteTiming.TicksToMs(30), t1.ImageInsertSqlMs);
        Assert.Equal(DbWriteTiming.TicksToMs(40), t1.ImageUpdateSqlMs);
        Assert.Equal(DbWriteTiming.TicksToMs(50), t1.NodeDeleteMs);
        Assert.Equal(DbWriteTiming.TicksToMs(60), t1.NodeInsertMs);
        Assert.Equal(DbWriteTiming.TicksToMs(70), t1.NodePropertyInsertMs);
        Assert.Equal(DbWriteTiming.TicksToMs(80), t1.CommitMs);
        Assert.Equal(DbWriteTiming.TicksToMs(90), t1.RegisterSamplersMs);
        Assert.Equal(450, t1.TotalMeasuredTicks);

        var t2 = new DbWriteTiming { EnsureFolderTicks = 5, EnsureFolderCalls = 4, CommitTicks = 15, NodePropertyChunks = 2 };
        t1.AddFrom(t2);

        Assert.Equal(15, t1.EnsureFolderTicks);
        Assert.Equal(5, t1.EnsureFolderCalls);
        Assert.Equal(2, t1.EnsureFolderDbLookups);
        Assert.Equal(95, t1.CommitTicks);
        Assert.Equal(5, t1.NodePropertyChunks);
        Assert.Equal(470, t1.TotalMeasuredTicks);
    }

    [Fact]
    public void FolderDbTiming_DefaultsTicksToMsAndTotals()
    {
        var empty = new FolderDbTiming();
        Assert.Equal(0, empty.TotalMeasuredTicks);
        Assert.Equal(0.0, empty.TotalMeasuredMs);
        Assert.Equal(0, empty.RowCount);
        Assert.Equal(0.0, FolderDbTiming.TicksToMs(0));
        Assert.Equal(1000.0, FolderDbTiming.TicksToMs(Stopwatch.Frequency), precision: 6);

        var t = new FolderDbTiming
        {
            OpenConnectionTicks = 10,
            LockWaitTicks = 20,
            SqlExecuteTicks = 30,
            CloseTicks = 40,
            RowCount = 5
        };

        Assert.Equal(FolderDbTiming.TicksToMs(10), t.OpenConnectionMs);
        Assert.Equal(FolderDbTiming.TicksToMs(20), t.LockWaitMs);
        Assert.Equal(FolderDbTiming.TicksToMs(30), t.SqlExecuteMs);
        Assert.Equal(FolderDbTiming.TicksToMs(40), t.CloseMs);
        Assert.Equal(100, t.TotalMeasuredTicks);
        Assert.Equal(FolderDbTiming.TicksToMs(100), t.TotalMeasuredMs);
        Assert.Equal(5, t.RowCount);
    }

    [Theory]
    [InlineData("Date Created", "A-Z", "CreatedDate", "ASC")]
    [InlineData("Last Viewed", "Z-A", "ViewedDate", "DESC")]
    [InlineData("Last Updated", "other", "TouchedDate", "DESC")]
    [InlineData("Date Modified", "A-Z", "ModifiedDate", "ASC")]
    [InlineData("Rating", "Z-A", "Rating", "DESC")]
    [InlineData("Aesthetic Score", "Z-A", "AestheticScore", "DESC")]
    [InlineData("Prompt", "A-Z", "Prompt", "ASC")]
    [InlineData("Random", "A-Z", "RANDOM()", "ASC")]
    [InlineData("Name", "A-Z", "FileName", "ASC")]
    [InlineData("File Size", "Z-A", "FileSize", "DESC")]
    [InlineData("UnknownKey", "A-Z", "CreatedDate", "ASC")]
    public void Sorting_MapsKeysDirectionsAndDeconstructs(string key, string dir, string expectedBy, string expectedDir)
    {
        var sorting = new Sorting(key, dir);
        var (sortBy, sortDir) = sorting;

        Assert.Equal(expectedBy, sortBy);
        Assert.Equal(expectedDir, sortDir);
    }
}
