namespace DiffusionDeck.ComfyUI.Tests;

public class NodeAndInputTests
{
    [Fact]
    public void Input_ConstructorAndSetters_StoreVariousValueTypes()
    {
        var strInput = new Input("text", "hello");
        Assert.Equal("text", strInput.Name);
        Assert.Equal("hello", strInput.Value);

        var intInput = new Input("steps", 20);
        Assert.Equal(20, intInput.Value);

        var doubleInput = new Input("cfg", 7.5);
        Assert.Equal(7.5, doubleInput.Value);

        var boolInput = new Input("enabled", true);
        Assert.Equal(true, boolInput.Value);

        strInput.Name = "prompt";
        strInput.Value = "world";
        Assert.Equal("prompt", strInput.Name);
        Assert.Equal("world", strInput.Value);
    }

    [Fact]
    public void Node_Defaults_AreInitialized()
    {
        var node = new Node();

        Assert.Equal(0, node.RefId);
        Assert.Equal(string.Empty, node.Id);
        Assert.Equal(string.Empty, node.Name);
        Assert.Equal(string.Empty, node.Label);
        Assert.Empty(node.Inputs);
        Assert.Null(node.ImageRef);
    }

    [Theory]
    [InlineData("CLIP_Text_Encode", "CLIP__Text__Encode")]
    [InlineData("KSampler", "KSampler")]
    [InlineData("", "")]
    [InlineData("_a_b_", "__a__b__")]
    public void Node_Label_EscapesUnderscores(string name, string expected)
    {
        var node = new Node { Name = name };

        Assert.Equal(expected, node.Label);
    }

    [Fact]
    public void Node_GetHashCode_IsDeterministicAndSensitiveToIdNameAndInputNames()
    {
        var a = new Node { Id = "1", Name = "KSampler", Inputs = [new Input("steps", 20), new Input("cfg", 7.0)] };
        var b = new Node { Id = "1", Name = "KSampler", Inputs = [new Input("steps", 30), new Input("cfg", 9.0)] };
        var diffId = new Node { Id = "2", Name = "KSampler", Inputs = [new Input("steps", 20), new Input("cfg", 7.0)] };
        var diffName = new Node { Id = "1", Name = "VAEDecode", Inputs = [new Input("steps", 20), new Input("cfg", 7.0)] };
        var diffInput = new Node { Id = "1", Name = "KSampler", Inputs = [new Input("seed", 20), new Input("cfg", 7.0)] };

        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.NotEqual(a.GetHashCode(), diffId.GetHashCode());
        Assert.NotEqual(a.GetHashCode(), diffName.GetHashCode());
        Assert.NotEqual(a.GetHashCode(), diffInput.GetHashCode());
    }

    [Fact]
    public void Node_GetHashCode_HandlesNullNameAndNullInputs()
    {
        var node = new Node { Id = "1", Name = null!, Inputs = null! };

        Assert.Equal("1".GetHashCode(), node.GetHashCode());
    }
}
