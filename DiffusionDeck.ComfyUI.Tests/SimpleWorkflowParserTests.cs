using System.Text.Json;

namespace DiffusionDeck.ComfyUI.Tests;

public class SimpleWorkflowParserTests
{
    private readonly SimpleWorkflowParser _parser = new();

    [Fact]
    public void Parse_ValidMultiNodeWorkflow_ExtractsPrimitiveInputsAndIgnoresComplexValues()
    {
        const string json = """
            {
              "3": {
                "class_type": "KSampler",
                "inputs": {
                  "seed": 42,
                  "steps": 20,
                  "cfg": 7.5,
                  "sampler_name": "euler",
                  "denoise": true,
                  "preview": false,
                  "model": ["4", 0],
                  "meta": {"nested": 1},
                  "optional": null
                }
              },
              "6": {
                "class_type": "CLIPTextEncode",
                "inputs": {
                  "text": "a serene mountain lake"
                }
              }
            }
            """;

        using var doc = JsonDocument.Parse(json);
        var nodes = _parser.Parse("wf-1", doc.RootElement).ToList();

        Assert.Equal(2, nodes.Count);

        var ksampler = nodes[0];
        Assert.Equal("3", ksampler.Id);
        Assert.Equal("KSampler", ksampler.Name);
        Assert.Equal(6, ksampler.Inputs.Count);
        Assert.Equal(42.0, ksampler.Inputs.Single(i => i.Name == "seed").Value);
        Assert.Equal(20.0, ksampler.Inputs.Single(i => i.Name == "steps").Value);
        Assert.Equal(7.5, ksampler.Inputs.Single(i => i.Name == "cfg").Value);
        Assert.Equal("euler", ksampler.Inputs.Single(i => i.Name == "sampler_name").Value);
        Assert.Equal(true, ksampler.Inputs.Single(i => i.Name == "denoise").Value);
        Assert.Equal(false, ksampler.Inputs.Single(i => i.Name == "preview").Value);

        var clip = nodes[1];
        Assert.Equal("6", clip.Id);
        Assert.Equal("CLIPTextEncode", clip.Name);
        Assert.Single(clip.Inputs);
        Assert.Equal("a serene mountain lake", clip.Inputs[0].Value);
    }

    [Fact]
    public void Parse_EmptyObject_ReturnsEmptyCollection()
    {
        using var doc = JsonDocument.Parse("{}");

        Assert.Empty(_parser.Parse("wf", doc.RootElement));
    }

    [Fact]
    public void Parse_NonObjectTopLevelEntries_AreSkipped()
    {
        const string json = """
            {
              "meta": "string",
              "count": 123,
              "list": [1, 2],
              "flag": true,
              "nil": null,
              "1": { "class_type": "ValidNode", "inputs": {} }
            }
            """;

        using var doc = JsonDocument.Parse(json);
        var nodes = _parser.Parse("wf", doc.RootElement).ToList();

        Assert.Single(nodes);
        Assert.Equal("1", nodes[0].Id);
        Assert.Equal("ValidNode", nodes[0].Name);
    }

    [Fact]
    public void Parse_MissingOrNonObjectInputsAndMissingOrNullClassType_HandledCleanly()
    {
        const string json = """
            {
              "1": { "class_type": "NoInputs" },
              "2": { "class_type": "ArrayInputs", "inputs": [1, 2] },
              "3": { "inputs": { "a": "b" } },
              "4": { "class_type": null, "inputs": { "x": 1 } }
            }
            """;

        using var doc = JsonDocument.Parse(json);
        var nodes = _parser.Parse("wf", doc.RootElement).ToList();

        Assert.Equal(4, nodes.Count);
        Assert.Empty(nodes[0].Inputs);
        Assert.Empty(nodes[1].Inputs);
        Assert.Equal(string.Empty, nodes[2].Name);
        Assert.Single(nodes[2].Inputs);
        Assert.Equal(string.Empty, nodes[3].Name);
        Assert.Single(nodes[3].Inputs);
    }

    [Fact]
    public void Parse_NonObjectRoot_ThrowsInvalidOperationException()
    {
        using var doc = JsonDocument.Parse("[1, 2, 3]");

        Assert.Throws<InvalidOperationException>(() => _parser.Parse("wf", doc.RootElement));
    }
}
