namespace DiffusionDeck.IO.Tests;

public class PngFastReaderTests
{
    [Fact]
    public void Read_TruncatedOrInvalidSignature_ReturnsFalseAndEmptyOutputs()
    {
        using var shortMs = new MemoryStream([0x89, 0x50, 0x4E]);
        var hasExif = PngFastReader.Read(shortMs, "x.png", TestHelpers.CreateParser(), null, out var fp, out var w, out var h);
        Assert.False(hasExif);
        Assert.Null(fp);
        Assert.Equal(0, w);
        Assert.Equal(0, h);

        using var badSig = new MemoryStream("NOTAPNG!"u8.ToArray());
        hasExif = PngFastReader.Read(badSig, "x.png", TestHelpers.CreateParser(), null, out fp, out w, out h);
        Assert.False(hasExif);
        Assert.Null(fp);
        Assert.Equal(0, w);
        Assert.Equal(0, h);
    }

    [Fact]
    public void Read_IhdrAndTextA1111_ExtractsMetadataAndDimensions()
    {
        var bytes = new PngBuilder(512, 768)
            .AddText("parameters", "sunny beach\nNegative prompt: rain\nSteps: 20, Sampler: Euler, CFG scale: 7.5, Seed: 42")
            .Build();
        var timing = new MetadataReadTiming();

        using var ms = new MemoryStream(bytes);
        var hasExif = PngFastReader.Read(ms, "a.png", TestHelpers.CreateParser(), timing, out var fp, out var w, out var h);

        Assert.False(hasExif);
        Assert.Equal(512, w);
        Assert.Equal(768, h);
        Assert.NotNull(fp);
        Assert.Equal(512, fp.Width);
        Assert.Equal(768, fp.Height);
        Assert.Equal(20, fp.Steps);
        Assert.Equal("A1111", timing.DetectedFormat);
    }

    [Fact]
    public void Read_ZtxtChunk_DecompressesAndParses()
    {
        var bytes = new PngBuilder(640, 480)
            .AddZtxt("parameters", "compressed prompt\nSteps: 15, Sampler: DPM++ 2M, CFG scale: 6, Seed: 99")
            .Build();

        using var ms = new MemoryStream(bytes);
        PngFastReader.Read(ms, "z.png", TestHelpers.CreateParser(), null, out var fp, out _, out _);

        Assert.NotNull(fp);
        Assert.Contains("compressed prompt", fp.Prompt);
        Assert.Equal(15, fp.Steps);
        Assert.Equal(99, fp.Seed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Read_ItxtChunk_DecodesUtf8CompressedAndUncompressed(bool compressed)
    {
        var bytes = new PngBuilder(320, 240)
            .AddItxt("parameters", "桜の風景\nSteps: 12, Sampler: Euler, CFG scale: 5, Seed: 7", compressed: compressed)
            .Build();

        using var ms = new MemoryStream(bytes);
        PngFastReader.Read(ms, "i.png", TestHelpers.CreateParser(), null, out var fp, out _, out _);

        Assert.NotNull(fp);
        Assert.Contains("桜の風景", fp.Prompt);
        Assert.Equal(12, fp.Steps);
    }

    [Fact]
    public void Read_ParametersJsonVariants_DetectsSwarmUiRuinedFooocusAndFallbackA1111()
    {
        var swarmBytes = new PngBuilder()
            .AddText("parameters", """{"sui_image_params":{"prompt":"swarm cat","steps":18,"cfgscale":6.5,"width":512,"height":512,"seed":1}}""")
            .Build();
        var timingSwarm = new MetadataReadTiming();
        using (var ms = new MemoryStream(swarmBytes))
            PngFastReader.Read(ms, "s.png", TestHelpers.CreateParser(), timingSwarm, out var fp, out _, out _);
        Assert.Equal("SwarmUI", timingSwarm.DetectedFormat);

        var rfBytes = new PngBuilder()
            .AddText("parameters", """{"software":"RuinedFooocus","Prompt":"rf dog","steps":22,"cfg":5.0,"width":768,"height":768,"seed":2}""")
            .Build();
        var timingRf = new MetadataReadTiming();
        using (var ms = new MemoryStream(rfBytes))
        {
            PngFastReader.Read(ms, "rf.png", TestHelpers.CreateParser(), timingRf, out var fp, out _, out _);
            Assert.NotNull(fp);
            Assert.Equal("rf dog", fp.Prompt);
        }
        Assert.Equal("RuinedFooocus", timingRf.DetectedFormat);

        var invalidJsonBytes = new PngBuilder()
            .AddText("parameters", "{not json\nSteps: 10, Sampler: Euler, CFG scale: 7, Seed: 3")
            .Build();
        var timingFallback = new MetadataReadTiming();
        using (var ms = new MemoryStream(invalidJsonBytes))
        {
            PngFastReader.Read(ms, "fb.png", TestHelpers.CreateParser(), timingFallback, out var fp, out _, out _);
            Assert.NotNull(fp);
            Assert.Equal(10, fp.Steps);
        }
        Assert.Equal("A1111", timingFallback.DetectedFormat);
    }

    [Fact]
    public void Read_NovelAiAndFooocusMre_DetectsCorrectFormat()
    {
        var naiBytes = new PngBuilder(832, 1216)
            .AddText("Software", "NovelAI")
            .AddText("Description", "anime portrait")
            .AddText("Source", "Stable Diffusion 1A2B3C4D")
            .AddText("Comment", """{"steps":28,"sampler":"k_euler_ancestral","seed":55,"scale":5.0,"uc":"lowres"}""")
            .Build();
        var timingNai = new MetadataReadTiming();
        using (var ms = new MemoryStream(naiBytes))
        {
            PngFastReader.Read(ms, "nai.png", TestHelpers.CreateParser(), timingNai, out var fp, out _, out _);
            Assert.NotNull(fp);
            Assert.Equal("anime portrait", fp.Prompt);
            Assert.Equal("1A2B3C4D", fp.ModelHash);
            Assert.Equal(28, fp.Steps);
        }
        Assert.Equal("NovelAI", timingNai.DetectedFormat);

        var mreBytes = new PngBuilder()
            .AddText("Comment", """{"prompt":"mre castle","steps":30,"cfg":7,"width":1024,"height":1024,"seed":88}""")
            .Build();
        var timingMre = new MetadataReadTiming();
        using (var ms = new MemoryStream(mreBytes))
        {
            PngFastReader.Read(ms, "mre.png", TestHelpers.CreateParser(), timingMre, out var fp, out _, out _);
            Assert.NotNull(fp);
            Assert.Equal("mre castle", fp.Prompt);
            Assert.Equal(30, fp.Steps);
        }
        Assert.Equal("FooocusMRE", timingMre.DetectedFormat);
    }

    [Fact]
    public void Read_InvokeAiVariants_DetectsAndParses()
    {
        var v1Bytes = new PngBuilder()
            .AddText("Dream", "\"forest\" -s 25 -S 1234 -W 512 -H 512 -C 7.5 -A k_lms")
            .Build();
        var t1 = new MetadataReadTiming();
        using (var ms = new MemoryStream(v1Bytes))
        {
            PngFastReader.Read(ms, "i1.png", TestHelpers.CreateParser(), t1, out var fp, out _, out _);
            Assert.NotNull(fp);
            Assert.Equal("forest", fp.Prompt);
            Assert.Equal(25, fp.Steps);
        }
        Assert.Equal("InvokeAI", t1.DetectedFormat);

        var v2Bytes = new PngBuilder()
            .AddText("sd-metadata", """{"model_hash":"abc","image":{"prompt":"mountain","steps":20,"cfg_scale":7,"width":640,"height":480,"seed":99,"sampler":"ddim"}}""")
            .Build();
        var t2 = new MetadataReadTiming();
        using (var ms = new MemoryStream(v2Bytes))
        {
            PngFastReader.Read(ms, "i2.png", TestHelpers.CreateParser(), t2, out var fp, out _, out _);
            Assert.NotNull(fp);
            Assert.Equal("mountain", fp.Prompt);
            Assert.Equal("abc", fp.ModelHash);
        }
        Assert.Equal("InvokeAINew", t2.DetectedFormat);

        var v3Bytes = new PngBuilder()
            .AddText("invokeai_metadata", """{"positive_prompt":"ocean","negative_prompt":"storm","steps":30,"cfg_scale":6.5,"width":512,"height":512,"seed":5,"scheduler":"euler"}""")
            .Build();
        var t3 = new MetadataReadTiming();
        using (var ms = new MemoryStream(v3Bytes))
        {
            PngFastReader.Read(ms, "i3.png", TestHelpers.CreateParser(), t3, out var fp, out _, out _);
            Assert.NotNull(fp);
            Assert.Equal("ocean", fp.Prompt);
            Assert.Equal("storm", fp.NegativePrompt);
        }
        Assert.Equal("InvokeAI2", t3.DetectedFormat);
    }

    [Fact]
    public void Read_PromptJsonAndPlainText_DetectsComfyUiAndEasyDiffusion()
    {
        var comfyBytes = new PngBuilder()
            .AddText("prompt", """{"1":{"class_type":"KSampler","inputs":{"steps":20}}}""")
            .Build();
        var tComfy = new MetadataReadTiming();
        using (var ms = new MemoryStream(comfyBytes))
        {
            PngFastReader.Read(ms, "c.png", TestHelpers.CreateParser(), tComfy, out var fp, out _, out _);
            Assert.NotNull(fp);
            Assert.NotEmpty(fp.WorkflowId!);
        }
        Assert.Equal("ComfyUI", tComfy.DetectedFormat);

        var edBytes = new PngBuilder()
            .AddText("prompt", "easy prompt")
            .AddText("num_inference_steps", "16")
            .AddText("guidance_scale", "7.5")
            .Build();
        var tEd = new MetadataReadTiming();
        using (var ms = new MemoryStream(edBytes))
        {
            PngFastReader.Read(ms, "ed.png", TestHelpers.CreateParser(), tEd, out var fp, out _, out _);
            Assert.NotNull(fp);
            Assert.Equal("easy prompt", fp.Prompt);
            Assert.Equal(16, fp.Steps);
        }
        Assert.Equal("EasyDiffusion", tEd.DetectedFormat);
    }

    [Fact]
    public void Read_DeferredWorkflowChunk_UsedOnlyWhenNoPrimaryMetadata()
    {
        var wfOnly = new PngBuilder()
            .AddText("workflow", """{"nodes":[]}""")
            .Build();
        var tWf = new MetadataReadTiming();
        using (var ms = new MemoryStream(wfOnly))
        {
            PngFastReader.Read(ms, "wf.png", TestHelpers.CreateParser(), tWf, out var fp, out _, out _);
            Assert.NotNull(fp);
            Assert.NotNull(fp.Workflow);
        }
        Assert.Equal("ComfyUI", tWf.DetectedFormat);

        var withPrimary = new PngBuilder()
            .AddText("workflow", """{"nodes":[]}""")
            .AddText("parameters", "primary prompt\nSteps: 11, Sampler: Euler, CFG scale: 7, Seed: 1")
            .Build();
        var tPrimary = new MetadataReadTiming();
        using (var ms = new MemoryStream(withPrimary))
        {
            PngFastReader.Read(ms, "p.png", TestHelpers.CreateParser(), tPrimary, out var fp, out _, out _);
            Assert.NotNull(fp);
            Assert.Contains("primary prompt", fp.Prompt);
        }
        Assert.Equal("A1111", tPrimary.DetectedFormat);
    }

    [Theory]
    [InlineData("Score", "6.25")]
    [InlineData("aesthetic_score", "7.5")]
    public void Read_AestheticScoreChunk_SetsScoreAndAppendsOtherParameters(string key, string value)
    {
        var bytes = new PngBuilder()
            .AddText(key, value)
            .Build();

        using var ms = new MemoryStream(bytes);
        PngFastReader.Read(ms, "score.png", TestHelpers.CreateParser(), null, out var fp, out _, out _);

        Assert.NotNull(fp);
        Assert.Equal(decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture), fp.AestheticScore);
        Assert.Contains("aesthetic_score:", fp.OtherParameters);
    }

    [Fact]
    public void Read_ExifChunk_ReturnsHasExifTrue()
    {
        var bytes = new PngBuilder(10, 10)
            .AddExif()
            .Build();

        using var ms = new MemoryStream(bytes);
        var hasExif = PngFastReader.Read(ms, "exif.png", TestHelpers.CreateParser(), null, out var fp, out var w, out var h);

        Assert.True(hasExif);
        Assert.Null(fp);
        Assert.Equal(10, w);
        Assert.Equal(10, h);
    }

    [Fact]
    public void Read_TruncatedChunk_TerminatesCleanlyWithoutThrowing()
    {
        var bytes = new PngBuilder(64, 64)
            .AddTruncatedChunk("tEXt"u8, declaredLength: 500, partialData: [1, 2, 3])
            .BuildWithoutIend();

        using var ms = new MemoryStream(bytes);
        var hasExif = PngFastReader.Read(ms, "trunc.png", TestHelpers.CreateParser(), null, out var fp, out var w, out var h);

        Assert.False(hasExif);
        Assert.Null(fp);
        Assert.Equal(64, w);
        Assert.Equal(64, h);
    }

    [Fact]
    public void Read_StopsAtIdatWhenPrimaryMetadataPresent_AndReadsPostIdatWhenMissing()
    {
        // Build PNG: IHDR + prompt tEXt + large 64KB IDAT + IEND
        byte[] idatPayload = new byte[65536];
        byte[] pngEarly = BuildCustomPngWithIdat(
            preIdatChunks: [("tEXt", System.Text.Encoding.Latin1.GetBytes("prompt\0{\"1\":{\"class_type\":\"KSampler\",\"inputs\":{\"steps\":20}}}"))],
            idatPayload: idatPayload,
            postIdatChunks: []);

        using (var baseMs = new MemoryStream(pngEarly))
        using (var tracking = new TrackingReadStream(baseMs))
        {
            var hasExif = PngFastReader.Read(tracking, "early.png", TestHelpers.CreateParser(), null, out var fp, out var w, out var h);
            Assert.False(hasExif);
            Assert.NotNull(fp);
            Assert.Equal(64, w);
            Assert.Equal(64, h);
            // Must stop right at the IDAT header without seeking past the 64KB IDAT payload
            Assert.True(tracking.MaxPositionReached < pngEarly.Length - idatPayload.Length / 2,
                $"Expected early stop at IDAT, but MaxPositionReached={tracking.MaxPositionReached} of {pngEarly.Length}");
        }

        // Build PNG: IHDR + large 64KB IDAT + parameters tEXt AFTER IDAT + IEND
        byte[] pngLate = BuildCustomPngWithIdat(
            preIdatChunks: [],
            idatPayload: idatPayload,
            postIdatChunks: [("tEXt", System.Text.Encoding.Latin1.GetBytes("parameters\0post idat prompt\nSteps: 15, Sampler: Euler, CFG scale: 7, Seed: 42"))]);

        using (var baseMs = new MemoryStream(pngLate))
        using (var tracking = new TrackingReadStream(baseMs))
        {
            PngFastReader.Read(tracking, "late.png", TestHelpers.CreateParser(), null, out var fp, out _, out _);
            Assert.NotNull(fp);
            Assert.Contains("post idat prompt", fp.Prompt);
            Assert.Equal(15, fp.Steps);
        }
    }

    private static byte[] BuildCustomPngWithIdat(
        (string Type, byte[] Data)[] preIdatChunks,
        byte[] idatPayload,
        (string Type, byte[] Data)[] postIdatChunks)
    {
        using var ms = new MemoryStream();
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var ihdr = new byte[13];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0, 4), 64);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4, 4), 64);
        ihdr[8] = 8; ihdr[9] = 6;
        WriteChunk(ms, "IHDR", ihdr);
        foreach (var (type, data) in preIdatChunks) WriteChunk(ms, type, data);
        WriteChunk(ms, "IDAT", idatPayload);
        foreach (var (type, data) in postIdatChunks) WriteChunk(ms, type, data);
        WriteChunk(ms, "IEND", []);
        return ms.ToArray();
    }

    private static void WriteChunk(Stream s, string type, byte[] data)
    {
        Span<byte> len = stackalloc byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(len, (uint)data.Length);
        s.Write(len);
        s.Write(System.Text.Encoding.ASCII.GetBytes(type));
        if (data.Length > 0) s.Write(data);
        s.Write([0, 0, 0, 0]);
    }

    private sealed class TrackingReadStream(Stream inner) : Stream
    {
        public long MaxPositionReached { get; private set; }
        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => inner.CanSeek;
        public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position
        {
            get => inner.Position;
            set { inner.Position = value; if (value > MaxPositionReached) MaxPositionReached = value; }
        }
        public override void Flush() => inner.Flush();
        public override int Read(byte[] buffer, int offset, int count)
        {
            int n = inner.Read(buffer, offset, count);
            if (inner.Position > MaxPositionReached) MaxPositionReached = inner.Position;
            return n;
        }
        public override long Seek(long offset, SeekOrigin origin)
        {
            long pos = inner.Seek(offset, origin);
            if (pos > MaxPositionReached) MaxPositionReached = pos;
            return pos;
        }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
