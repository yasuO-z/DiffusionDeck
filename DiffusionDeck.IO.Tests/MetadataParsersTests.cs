using System.Text.Json;

namespace DiffusionDeck.IO.Tests;

[CollectionDefinition("Logger", DisableParallelization = true)]
public class LoggerCollection { }

[Collection("Logger")]
public class MetadataParsersTests : IDisposable
{
    public MetadataParsersTests()
    {
        DiffusionDeck.Common.Logger.Configure(null, _ => { });
    }

    public void Dispose()
    {
        DiffusionDeck.Common.Logger.Configure(null, null);
    }
    [Fact]
    public void ReadA111Parameters_FullMultiLine_ParsesAllFields()
    {
        var raw =
            "parameters: line1\nline2\n" +
            "Negative prompt: bad1\nbad2\n" +
            "Steps: 28, Sampler: DPM++ 2M Karras, CFG scale: 7.5, Seed: 123456789, " +
            "Size: 512x768, Model hash: deadbeef, Model: dreamshaper, Batch size: 4, " +
            "Hypernet: mynet, Hypernet strength: 0.8, aesthetic_score: 6.4";

        var fp = Metadata.ReadA111Parameters(raw);

        Assert.Equal("line1\nline2\n", fp.Prompt);
        Assert.Equal(" bad1bad2\n", fp.NegativePrompt);
        Assert.Equal(28, fp.Steps);
        Assert.Equal("DPM++ 2M Karras", fp.Sampler);
        Assert.Equal(7.5m, fp.CFGScale);
        Assert.Equal(123456789L, fp.Seed);
        Assert.Equal(512, fp.Width);
        Assert.Equal(768, fp.Height);
        Assert.Equal("deadbeef", fp.ModelHash);
        Assert.Equal("dreamshaper", fp.Model);
        Assert.Equal(4, fp.BatchSize);
        Assert.Equal("mynet", fp.HyperNetwork);
        Assert.Equal(0.8m, fp.HyperNetworkStrength);
        Assert.Equal(6.4m, fp.AestheticScore);
    }

    [Fact]
    public void ReadA111Parameters_PromptOnlyAndEmptyAndMalformedNumbers()
    {
        var promptOnly = Metadata.ReadA111Parameters("just a prompt");
        Assert.Equal("just a prompt\n", promptOnly.Prompt);
        Assert.Equal(string.Empty, promptOnly.NegativePrompt);

        var empty = Metadata.ReadA111Parameters(string.Empty);
        Assert.Equal("\n", empty.Prompt);
        Assert.Equal(0, empty.Steps);

        var malformed = Metadata.ReadA111Parameters("p\nSteps: abc, CFG scale: xyz, Seed: nope, Size: bad, Score: invalid");
        Assert.Equal(0, malformed.Steps);
        Assert.Equal(0m, malformed.CFGScale);
        Assert.Equal(0, malformed.Seed);
        Assert.Equal(0, malformed.Width);
        Assert.Equal(0, malformed.Height);
        Assert.Null(malformed.AestheticScore);
    }

    [Fact]
    public void ReadInvokeAIParameters_QuotedUnquotedAndUnclosedQuote()
    {
        var fp = Metadata.ReadInvokeAIParameters("f.png", """Dream: "red fox" -s 30 -S 98765 -W 512 -H 768 -C 8.5 -A k_euler""");
        Assert.Equal("red fox", fp.Prompt);
        Assert.Equal(30, fp.Steps);
        Assert.Equal(98765L, fp.Seed);
        Assert.Equal(512, fp.Width);
        Assert.Equal(768, fp.Height);
        Assert.Equal(8.5m, fp.CFGScale);
        Assert.Equal("k_euler", fp.Sampler);

        var unquoted = Metadata.ReadInvokeAIParameters("f.png", "plain dream prompt");
        Assert.Equal("plain dream prompt", unquoted.Prompt);

        var unclosed = Metadata.ReadInvokeAIParameters("f.png", "\"unclosed prompt");
        Assert.Equal("unclosed prompt", unclosed.Prompt);
    }

    [Fact]
    public void ReadInvokeAIParametersNew_SupportsAllPromptShapesAndThrowsOnInvalidJson()
    {
        var objPrompt = Metadata.ReadInvokeAIParametersNew(
            "f.png",
            """sd-metadata: {"model_hash":"h1","image":{"prompt":[{"prompt":"weighted cat","weight":1.2}],"steps":20,"cfg_scale":7.0,"width":512,"height":640,"seed":42,"sampler":"ddim"}}""");
        Assert.Equal("h1", objPrompt.ModelHash);
        Assert.Equal("weighted cat", objPrompt.Prompt);
        Assert.Equal(1.2m, objPrompt.PromptStrength);
        Assert.Equal(20, objPrompt.Steps);
        Assert.Equal(7.0m, objPrompt.CFGScale);
        Assert.Equal(512, objPrompt.Width);
        Assert.Equal(640, objPrompt.Height);
        Assert.Equal(42L, objPrompt.Seed);
        Assert.Equal("ddim", objPrompt.Sampler);

        var strArrPrompt = Metadata.ReadInvokeAIParametersNew(
            "f.png",
            """{"image":{"prompt":["string in array"]}}""");
        Assert.Equal("string in array", strArrPrompt.Prompt);

        var strPrompt = Metadata.ReadInvokeAIParametersNew(
            "f.png",
            """{"image":{"prompt":"plain string"}}""");
        Assert.Equal("plain string", strPrompt.Prompt);

        Assert.ThrowsAny<JsonException>(() => Metadata.ReadInvokeAIParametersNew("f.png", "{bad json"));
    }

    [Fact]
    public void ReadInvokeAIParameters2_ValidAndInvalidJson()
    {
        var fp = Metadata.ReadInvokeAIParameters2(
            "f.png",
            """invokeai_metadata: {"positive_prompt":"pos","negative_prompt":"neg","steps":25,"cfg_scale":6.0,"width":1024,"height":768,"seed":77,"scheduler":"dpmpp_2m"}""");

        Assert.Equal("pos", fp.Prompt);
        Assert.Equal("neg", fp.NegativePrompt);
        Assert.Equal(25, fp.Steps);
        Assert.Equal(6.0m, fp.CFGScale);
        Assert.Equal(1024, fp.Width);
        Assert.Equal(768, fp.Height);
        Assert.Equal(77L, fp.Seed);
        Assert.Equal("dpmpp_2m", fp.Sampler);

        Assert.ThrowsAny<JsonException>(() => Metadata.ReadInvokeAIParameters2("f.png", "{bad json"));
    }

    [Fact]
    public void ReadNovelAIParametersFromTags_ValidAndInvalidCommentJson()
    {
        var tags = new List<(string, string)>
        {
            ("Description", "  starry night"),
            ("Source", "NovelAI Diffusion A1B2C3D4"),
            ("Comment", """{"steps":28,"sampler":"k_euler","seed":101,"scale":11,"uc":"blurry","extra":"val","nil":null}""")
        };

        var fp = Metadata.ReadNovelAIParametersFromTags("nai.png", tags, 832, 1216);

        Assert.Equal("starry night", fp.Prompt);
        Assert.Equal("A1B2C3D4", fp.ModelHash);
        Assert.Equal(28, fp.Steps);
        Assert.Equal("k_euler", fp.Sampler);
        Assert.Equal(101L, fp.Seed);
        Assert.Equal(11m, fp.CFGScale);
        Assert.Equal("blurry", fp.NegativePrompt);
        Assert.Equal(832, fp.Width);
        Assert.Equal(1216, fp.Height);
        Assert.Contains("extra: val", fp.OtherParameters);
        Assert.Contains("model hash: A1B2C3D4", fp.OtherParameters);

        var invalidTags = new List<(string, string)>
        {
            ("Description", "ok"),
            ("Comment", "{broken json")
        };
        var fpInvalid = Metadata.ReadNovelAIParametersFromTags("nai2.png", invalidTags, 512, 512);
        Assert.Equal("ok", fpInvalid.Prompt);
        Assert.Equal(0, fpInvalid.Steps);
    }

    [Fact]
    public void ReadEasyDiffusionParametersFromTags_AllTagsAndInvalidNumbers()
    {
        var tags = new List<(string, string)>
        {
            ("prompt", "castle"),
            ("negative_prompt", "modern"),
            ("width", "768"),
            ("height", "512"),
            ("num_inference_steps", "30"),
            ("guidance_scale", "8.5"),
            ("seed", "999"),
            ("sampler_name", "ddim"),
            ("use_stable_diffusion_model", "sd-v1-5")
        };

        var fp = Metadata.ReadEasyDiffusionParametersFromTags(tags);
        Assert.Equal("castle", fp.Prompt);
        Assert.Equal("modern", fp.NegativePrompt);
        Assert.Equal(768, fp.Width);
        Assert.Equal(512, fp.Height);
        Assert.Equal(30, fp.Steps);
        Assert.Equal(8.5m, fp.CFGScale);
        Assert.Equal(999L, fp.Seed);
        Assert.Equal("ddim", fp.Sampler);
        Assert.Equal("sd-v1-5", fp.Model);

        var badTags = new List<(string, string)>
        {
            ("width", "not-an-int"),
            ("guidance_scale", "nan")
        };
        var fpBad = Metadata.ReadEasyDiffusionParametersFromTags(badTags);
        Assert.Equal(0, fpBad.Width);
        Assert.Equal(0m, fpBad.CFGScale);
    }

    [Fact]
    public void ReadFooocusMREParameters_JsonNonJsonAndInvalidJson()
    {
        var json = """Comment: {"prompt":"base","real_prompt":["r1","r2"],"negative_prompt":"neg","real_negative_prompt":["n1"],"positive_prompt_strength":0.9,"steps":30,"cfg":7,"width":1024,"height":1024,"seed":12,"sampler":"dpmpp","base_model":"sdxl"}""";
        var fp = Metadata.ReadFooocusMREParameters(json);

        Assert.Equal("base, r1, r2", fp.Prompt);
        Assert.Equal("neg, n1", fp.NegativePrompt);
        Assert.Equal(0.9m, fp.PromptStrength);
        Assert.Equal(30, fp.Steps);
        Assert.Equal(7m, fp.CFGScale);
        Assert.Equal(1024, fp.Width);
        Assert.Equal(1024, fp.Height);
        Assert.Equal(12L, fp.Seed);
        Assert.Equal("dpmpp", fp.Sampler);
        Assert.Equal("sdxl", fp.Model);

        var plain = Metadata.ReadFooocusMREParameters("not json text");
        Assert.Equal("not json text", plain.OtherParameters);

        var invalid = Metadata.ReadFooocusMREParameters("{broken");
        Assert.Equal("{broken", invalid.OtherParameters);
    }

    [Fact]
    public void ReadStableSwarmParameters_ValidMissingSectionAndInvalidJson()
    {
        var fp = Metadata.ReadStableSwarmParameters(
            """parameters: {"sui_image_params":{"prompt":"swarm","negativeprompt":"ugly","steps":20,"cfgscale":7.5,"width":800,"height":600,"seed":5,"sampler":"euler","model":"flux"}}""");
        Assert.Equal("swarm", fp.Prompt);
        Assert.Equal("ugly", fp.NegativePrompt);
        Assert.Equal(20, fp.Steps);
        Assert.Equal(7.5m, fp.CFGScale);
        Assert.Equal(800, fp.Width);
        Assert.Equal(600, fp.Height);
        Assert.Equal(5L, fp.Seed);
        Assert.Equal("euler", fp.Sampler);
        Assert.Equal("flux", fp.Model);

        var missing = Metadata.ReadStableSwarmParameters("""{"other":{}}""");
        Assert.Null(missing.Prompt);

        Assert.ThrowsAny<JsonException>(() => Metadata.ReadStableSwarmParameters("{bad"));
    }

    [Fact]
    public void ReadRuinedFooocusParameters_RuinedOtherAndFooocusFallback()
    {
        var rf = Metadata.ReadRuinedFooocusParameters(
            """parameters: {"software":"RuinedFooocus","Prompt":"rf p","Negative":"rf n","steps":18,"cfg":4.5,"width":1024,"height":768,"seed":33,"sampler_name":"euler","base_model_name":"m","base_model_hash":"h"}""");
        Assert.Equal("rf p", rf.Prompt);
        Assert.Equal("rf n", rf.NegativePrompt);
        Assert.Equal(18, rf.Steps);
        Assert.Equal(4.5m, rf.CFGScale);
        Assert.Equal(1024, rf.Width);
        Assert.Equal(768, rf.Height);
        Assert.Equal(33L, rf.Seed);
        Assert.Equal("euler", rf.Sampler);
        Assert.Equal("m", rf.Model);
        Assert.Equal("h", rf.ModelHash);

        var otherSw = Metadata.ReadRuinedFooocusParameters("""{"software":"Other","Prompt":"ignored"}""");
        Assert.Null(otherSw.Prompt);

        var fooocus = Metadata.ReadRuinedFooocusParameters(
            """{"full_prompt":["fp1","fp2"],"full_negative_prompt":["fn1"],"steps":30,"guidance_scale":7.0,"resolution":"(1024, 768)","seed":55,"sampler":"dpmpp","base_model":"sdxl","base_model_hash":"hh"}""");
        Assert.Equal("fp1\r\nfp2", fooocus.Prompt);
        Assert.Equal("fn1", fooocus.NegativePrompt);
        Assert.Equal(1024, fooocus.Width);
        Assert.Equal(768, fooocus.Height);
        Assert.Equal(7.0m, fooocus.CFGScale);
    }

    [Fact]
    public void ReadComfyUIParameters_ProperPrefixNaNDeterministicIdAndInvalidJson()
    {
        var parser = TestHelpers.CreateParser();

        var j1 = """{"1":{"class_type":"KSampler","inputs":{"steps":20,"val":NaN}}}""";
        var j2 = """{"1":{"class_type":"KSampler","inputs":{"steps":99,"val":123}}}""";

        var fp1 = Metadata.ReadComfyUIParameters(j1, parser, isProperJson: true);
        var fp2 = Metadata.ReadComfyUIParameters($"prompt: {j2}", parser, isProperJson: false);

        Assert.NotNull(fp1.WorkflowId);
        Assert.Equal(fp1.WorkflowId, fp2.WorkflowId);
        Assert.Contains("null", fp1.Workflow);
        Assert.DoesNotContain("NaN", fp1.Workflow);

        var invalid = Metadata.ReadComfyUIParameters("{invalid json", parser, isProperJson: true);
        Assert.Null(invalid.WorkflowId);
        Assert.Null(invalid.Nodes);
    }
}
