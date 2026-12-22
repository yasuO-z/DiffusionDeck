using System.Text.Json;

namespace DiffusionDeck.ComfyUI.Tests;

internal sealed class StubNodePropertyCache(Dictionary<string, List<string>> lookup) : INodePropertyCache
{
    public Dictionary<string, List<string>> GetPropertiesLookup() => lookup;
}

public class AnimatedWebPWorkflowParserTests
{
    private static AnimatedWebPWorkflowParser CreateParser() =>
        new(new StubNodePropertyCache(new Dictionary<string, List<string>>
        {
            ["KSampler"] = ["seed", "steps", "cfg", "sampler_name", "scheduler"],
            ["CLIPTextEncode"] = ["text", "extra"]
        }));

    [Fact]
    public void Parse_ValidNodes_MapsIdsTypesAndWidgets()
    {
        const string json = """
            {
              "nodes": [
                {
                  "id": 1,
                  "type": "KSampler",
                  "widgets_values": [9999999999, 25, 7.5, null, "normal", "ignored-extra"]
                },
                {
                  "id": "node-2",
                  "type": "CLIPTextEncode",
                  "widgets_values": ["forest", true]
                },
                {
                  "id": 3,
                  "type": "CLIPTextEncode",
                  "widgets_values": [{"obj": 1}, [1, 2]]
                },
                {
                  "id": 4,
                  "type": "CLIPTextEncode",
                  "widgets_values": []
                }
              ]
            }
            """;

        using var doc = JsonDocument.Parse(json);
        var nodes = CreateParser().Parse("wf", doc.RootElement).ToList();

        Assert.Equal(4, nodes.Count);

        var ks = nodes[0];
        Assert.Equal("1", ks.Id);
        Assert.Equal("KSampler", ks.Name);
        Assert.Equal(4, ks.Inputs.Count);
        Assert.Equal(9999999999.0, ks.Inputs.Single(i => i.Name == "seed").Value);
        Assert.Equal(25, ks.Inputs.Single(i => i.Name == "steps").Value);
        Assert.Equal(7.5, ks.Inputs.Single(i => i.Name == "cfg").Value);
        Assert.Equal("normal", ks.Inputs.Single(i => i.Name == "scheduler").Value);

        var clip1 = nodes[1];
        Assert.Equal("node-2", clip1.Id);
        Assert.Single(clip1.Inputs);
        Assert.Equal("text", clip1.Inputs[0].Name);
        Assert.Equal("forest", clip1.Inputs[0].Value);

        Assert.Empty(nodes[2].Inputs);
        Assert.Empty(nodes[3].Inputs);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"nodes":"not-an-array"}""")]
    public void Parse_NonObjectOrMissingOrInvalidNodes_ReturnsEmpty(string json)
    {
        using var doc = JsonDocument.Parse(json);

        Assert.Empty(CreateParser().Parse("wf", doc.RootElement));
    }

    [Fact]
    public void Parse_InvalidOrUnknownNodeEntries_AreSkipped()
    {
        const string json = """
            {
              "nodes": [
                "not-an-object",
                {"type": "CLIPTextEncode", "widgets_values": ["missing id"]},
                {"id": 1, "widgets_values": ["missing type"]},
                {"id": 2, "type": 123, "widgets_values": ["non-string type"]},
                {"id": "", "type": "CLIPTextEncode", "widgets_values": ["empty id"]},
                {"id": "   ", "type": "CLIPTextEncode", "widgets_values": ["whitespace id"]},
                {"id": 1.5, "type": "CLIPTextEncode", "widgets_values": ["float id"]},
                {"id": true, "type": "CLIPTextEncode", "widgets_values": ["bool id"]},
                {"id": 3, "type": "UnknownNode", "widgets_values": ["unknown"]},
                {"id": 4, "type": "CLIPTextEncode"},
                {"id": 5, "type": "CLIPTextEncode", "widgets_values": "not-array"}
              ]
            }
            """;

        using var doc = JsonDocument.Parse(json);

        Assert.Empty(CreateParser().Parse("wf", doc.RootElement));
    }
}
