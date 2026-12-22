using System.Diagnostics;

namespace DiffusionDeck.IO.Tests;

public class MetadataReadTimingTests
{
    [Fact]
    public void Defaults_AreInitializedCorrectly()
    {
        var timing = new MetadataReadTiming();

        Assert.Equal(string.Empty, timing.FileType);
        Assert.Equal("None", timing.DetectedFormat);
        Assert.Equal(0, timing.FileSizeBytes);
        Assert.Equal(0, timing.RetryCount);
        Assert.Equal(0, timing.TotalTicks);
        Assert.False(timing.FfprobeInvoked);
        Assert.False(timing.StealthPngInvoked);
        Assert.False(timing.ImageSizeInvoked);
    }

    [Fact]
    public void TicksToMs_ConvertsAccurately()
    {
        Assert.Equal(0.0, MetadataReadTiming.TicksToMs(0));
        Assert.Equal(1000.0, MetadataReadTiming.TicksToMs(Stopwatch.Frequency), precision: 6);
    }

    [Fact]
    public void AllMsProperties_MatchTicksToMs()
    {
        var t = new MetadataReadTiming
        {
            TotalTicks = 1000,
            RetryWaitTicks = 2000,
            FileReadAndHashTicks = 3000,
            MagicDetectTicks = 4000,
            ContainerReadTicks = 5000,
            TagParseTicks = 6000,
            ComfyParseTicks = 7000,
            FfprobeTicks = 8000,
            TxtFallbackTicks = 9000,
            StealthPngTicks = 10000,
            ImageSizeTicks = 11000,
            FinalizeTicks = 12000
        };

        Assert.Equal(MetadataReadTiming.TicksToMs(t.TotalTicks), t.TotalMs);
        Assert.Equal(MetadataReadTiming.TicksToMs(t.RetryWaitTicks), t.RetryWaitMs);
        Assert.Equal(MetadataReadTiming.TicksToMs(t.FileReadAndHashTicks), t.FileReadAndHashMs);
        Assert.Equal(MetadataReadTiming.TicksToMs(t.MagicDetectTicks), t.MagicDetectMs);
        Assert.Equal(MetadataReadTiming.TicksToMs(t.ContainerReadTicks), t.ContainerReadMs);
        Assert.Equal(MetadataReadTiming.TicksToMs(t.TagParseTicks), t.TagParseMs);
        Assert.Equal(MetadataReadTiming.TicksToMs(t.ComfyParseTicks), t.ComfyParseMs);
        Assert.Equal(MetadataReadTiming.TicksToMs(t.FfprobeTicks), t.FfprobeMs);
        Assert.Equal(MetadataReadTiming.TicksToMs(t.TxtFallbackTicks), t.TxtFallbackMs);
        Assert.Equal(MetadataReadTiming.TicksToMs(t.StealthPngTicks), t.StealthPngMs);
        Assert.Equal(MetadataReadTiming.TicksToMs(t.ImageSizeTicks), t.ImageSizeMs);
        Assert.Equal(MetadataReadTiming.TicksToMs(t.FinalizeTicks), t.FinalizeMs);
    }
}
