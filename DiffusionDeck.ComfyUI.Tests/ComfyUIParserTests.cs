using System.Text.Json;

namespace DiffusionDeck.ComfyUI.Tests;

public class ComfyUIParserTests
{
    private static ComfyUIParser CreateParser() =>
        new(new StubNodePropertyCache(new Dictionary<string, List<string>>
        {
            ["CLIPTextEncode"] = ["text"]
        }));

    [Fact]
    public void Parse_NullWorkflowString_ReturnsNull()
    {
        Assert.Null(CreateParser().Parse("wf", (string?)null));
    }

    [Fact]
    public void Parse_InvalidJsonString_ThrowsJsonException()
    {
        Assert.ThrowsAny<JsonException>(() => CreateParser().Parse("wf", "{invalid"));
    }

    [Fact]
    public void Parse_UnwrapsPromptAndWorkflowObjectsAndStrings()
    {
        var parser = CreateParser();

        var promptObj = parser.Parse("wf", """{"prompt":{"1":{"class_type":"KSampler","inputs":{"steps":20}}}}""");
        Assert.Single(promptObj!);
        Assert.Equal("KSampler", promptObj!.First().Name);

        var promptStr = parser.Parse("wf", """{"prompt":"{\"1\":{\"class_type\":\"PromptStr\",\"inputs\":{}}}"}""");
        Assert.Single(promptStr!);
        Assert.Equal("PromptStr", promptStr!.First().Name);

        var wfObj = parser.Parse("wf", """{"workflow":{"nodes":[{"id":1,"type":"CLIPTextEncode","widgets_values":["from wf"]}]}}""");
        Assert.Single(wfObj!);
        Assert.Equal("from wf", wfObj!.First().Inputs[0].Value);

        var wfStr = parser.Parse("wf", """{"workflow":"{\"nodes\":[{\"id\":2,\"type\":\"CLIPTextEncode\",\"widgets_values\":[\"from wf str\"]}]}"}""");
        Assert.Single(wfStr!);
        Assert.Equal("from wf str", wfStr!.First().Inputs[0].Value);
    }

    [Fact]
    public void Parse_WhenBothPromptAndWorkflowExist_PromptTakesPrecedence()
    {
        const string json = """
            {
              "prompt": {"1": {"class_type": "FromPrompt", "inputs": {}}},
              "workflow": {"nodes": [{"id": 2, "type": "CLIPTextEncode", "widgets_values": ["ignored"]}]}
            }
            """;

        var nodes = CreateParser().Parse("wf", json);
        Assert.Single(nodes!);
        Assert.Equal("FromPrompt", nodes!.First().Name);
    }

    [Theory]
    [InlineData("""{"prompt":""}""")]
    [InlineData("""{"prompt":"   "}""")]
    [InlineData("""{"workflow":""}""")]
    [InlineData("""{"workflow":"  \t "}""")]
    public void Parse_EmptyOrWhitespaceWrappedString_ReturnsNull(string json)
    {
        Assert.Null(CreateParser().Parse("wf", json));
    }

    [Fact]
    public void Parse_InvalidJsonInsidePromptString_ThrowsJsonException()
    {
        Assert.ThrowsAny<JsonException>(() => CreateParser().Parse("wf", """{"prompt":"{bad json"}"""));
    }

    [Fact]
    public void Parse_RoutesBetweenAnimatedWebPAndSimpleWorkflowParser()
    {
        var parser = CreateParser();

        var animated = parser.Parse("wf", """{"nodes":[{"id":1,"type":"CLIPTextEncode","widgets_values":["anim"]}]}""");
        Assert.Single(animated!);
        Assert.Equal("CLIPTextEncode", animated!.First().Name);

        var nonArrayNodes = parser.Parse("wf", """{"nodes":{"class_type":"SimpleNode","inputs":{"k":"v"}}}""");
        Assert.Single(nonArrayNodes!);
        Assert.Equal("nodes", nonArrayNodes!.First().Id);
        Assert.Equal("SimpleNode", nonArrayNodes!.First().Name);

        var topLevelString = parser.Parse("wf", "\"{\\\"5\\\":{\\\"class_type\\\":\\\"TopStr\\\",\\\"inputs\\\":{}}}\"");
        Assert.Single(topLevelString!);
        Assert.Equal("TopStr", topLevelString!.First().Name);
    }
}
