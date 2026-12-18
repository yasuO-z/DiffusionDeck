using System.Diagnostics;

namespace DiffusionDeck.Database;

public sealed class DbWriteTiming
{
    public long EnsureFolderTicks { get; set; }
    public int EnsureFolderCalls { get; set; }
    public int EnsureFolderDbLookups { get; set; }

    public long PrepareTicks { get; set; }
    public long ImageInsertSqlTicks { get; set; }
    public long ImageUpdateSqlTicks { get; set; }
    public long NodeDeleteTicks { get; set; }
    public long NodeInsertTicks { get; set; }
    public long NodePropertyInsertTicks { get; set; }
    public int NodePropertyChunks { get; set; }
    public long CommitTicks { get; set; }
    public long RegisterSamplersTicks { get; set; }

    public static double TicksToMs(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

    public double EnsureFolderMs => TicksToMs(EnsureFolderTicks);
    public double PrepareMs => TicksToMs(PrepareTicks);
    public double ImageInsertSqlMs => TicksToMs(ImageInsertSqlTicks);
    public double ImageUpdateSqlMs => TicksToMs(ImageUpdateSqlTicks);
    public double NodeDeleteMs => TicksToMs(NodeDeleteTicks);
    public double NodeInsertMs => TicksToMs(NodeInsertTicks);
    public double NodePropertyInsertMs => TicksToMs(NodePropertyInsertTicks);
    public double CommitMs => TicksToMs(CommitTicks);
    public double RegisterSamplersMs => TicksToMs(RegisterSamplersTicks);

    public long TotalMeasuredTicks =>
        EnsureFolderTicks +
        PrepareTicks +
        ImageInsertSqlTicks +
        ImageUpdateSqlTicks +
        NodeDeleteTicks +
        NodeInsertTicks +
        NodePropertyInsertTicks +
        CommitTicks +
        RegisterSamplersTicks;

    public void AddFrom(DbWriteTiming other)
    {
        EnsureFolderTicks += other.EnsureFolderTicks;
        EnsureFolderCalls += other.EnsureFolderCalls;
        EnsureFolderDbLookups += other.EnsureFolderDbLookups;
        PrepareTicks += other.PrepareTicks;
        ImageInsertSqlTicks += other.ImageInsertSqlTicks;
        ImageUpdateSqlTicks += other.ImageUpdateSqlTicks;
        NodeDeleteTicks += other.NodeDeleteTicks;
        NodeInsertTicks += other.NodeInsertTicks;
        NodePropertyInsertTicks += other.NodePropertyInsertTicks;
        NodePropertyChunks += other.NodePropertyChunks;
        CommitTicks += other.CommitTicks;
        RegisterSamplersTicks += other.RegisterSamplersTicks;
    }
}
