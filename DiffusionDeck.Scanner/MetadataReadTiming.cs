using System.Diagnostics;

namespace DiffusionDeck.IO;

public sealed class MetadataReadTiming
{
    public string FileType { get; set; } = string.Empty;
    public string DetectedFormat { get; set; } = "None";
    public long FileSizeBytes { get; set; }
    public int RetryCount { get; set; }

    public long TotalTicks { get; set; }
    public long RetryWaitTicks { get; set; }
    public long FileReadAndHashTicks { get; set; }
    public long MagicDetectTicks { get; set; }
    public long ContainerReadTicks { get; set; }
    public long TagParseTicks { get; set; }
    public long ComfyParseTicks { get; set; }
    public long FfprobeTicks { get; set; }
    public long TxtFallbackTicks { get; set; }
    public long StealthPngTicks { get; set; }
    public long ImageSizeTicks { get; set; }
    public long FinalizeTicks { get; set; }

    public bool FfprobeInvoked { get; set; }
    public bool StealthPngInvoked { get; set; }
    public bool ImageSizeInvoked { get; set; }

    public static double TicksToMs(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

    public double TotalMs => TicksToMs(TotalTicks);
    public double RetryWaitMs => TicksToMs(RetryWaitTicks);
    public double FileReadAndHashMs => TicksToMs(FileReadAndHashTicks);
    public double MagicDetectMs => TicksToMs(MagicDetectTicks);
    public double ContainerReadMs => TicksToMs(ContainerReadTicks);
    public double TagParseMs => TicksToMs(TagParseTicks);
    public double ComfyParseMs => TicksToMs(ComfyParseTicks);
    public double FfprobeMs => TicksToMs(FfprobeTicks);
    public double TxtFallbackMs => TicksToMs(TxtFallbackTicks);
    public double StealthPngMs => TicksToMs(StealthPngTicks);
    public double ImageSizeMs => TicksToMs(ImageSizeTicks);
    public double FinalizeMs => TicksToMs(FinalizeTicks);
}
