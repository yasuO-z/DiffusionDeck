using System.Diagnostics;

namespace DiffusionDeck.Database;

public sealed class FolderDbTiming
{
    public long OpenConnectionTicks { get; set; }
    public long LockWaitTicks { get; set; }
    public long SqlExecuteTicks { get; set; }
    public long CloseTicks { get; set; }
    public int RowCount { get; set; }

    public static double TicksToMs(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

    public double OpenConnectionMs => TicksToMs(OpenConnectionTicks);
    public double LockWaitMs => TicksToMs(LockWaitTicks);
    public double SqlExecuteMs => TicksToMs(SqlExecuteTicks);
    public double CloseMs => TicksToMs(CloseTicks);

    public long TotalMeasuredTicks =>
        OpenConnectionTicks +
        LockWaitTicks +
        SqlExecuteTicks +
        CloseTicks;

    public double TotalMeasuredMs => TicksToMs(TotalMeasuredTicks);
}
