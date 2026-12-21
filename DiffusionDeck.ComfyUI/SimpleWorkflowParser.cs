using System.Text.Json;

namespace DiffusionDeck.ComfyUI;

public class SimpleWorkflowParser : IWorkflowParser
{
    public IReadOnlyCollection<Node> Parse(string workflowId, JsonElement rootElement)
    {
        var nodes = new List<Node>();

        foreach (var element in rootElement.EnumerateObject())
        {
            if (element.Value.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var node = new Node
            {
                Id = element.Name
            };

            foreach (var props in element.Value.EnumerateObject())
            {
                if (props.NameEquals("inputs"u8) && props.Value.ValueKind == JsonValueKind.Object)
                {
                    var inputs = new List<Input>();
                    node.Inputs = inputs;

                    foreach (var prop2 in props.Value.EnumerateObject())
                    {
                        switch (prop2.Value.ValueKind)
                        {
                            case JsonValueKind.Undefined:
                            case JsonValueKind.Object:
                            case JsonValueKind.Array:
                            case JsonValueKind.Null:
                                break;
                            case JsonValueKind.String:
                                if (prop2.Value.GetString() is { } strValue)
                                {
                                    inputs.Add(new Input(prop2.Name, strValue));
                                }
                                break;
                            case JsonValueKind.Number:
                                inputs.Add(new Input(prop2.Name, prop2.Value.GetDouble()));
                                break;
                            case JsonValueKind.True:
                                inputs.Add(new Input(prop2.Name, true));
                                break;
                            case JsonValueKind.False:
                                inputs.Add(new Input(prop2.Name, false));
                                break;
                            default:
                                throw new ArgumentOutOfRangeException();
                        }
                    }
                }
                else if (props.NameEquals("class_type"u8))
                {
                    node.Name = props.Value.GetString() ?? string.Empty;
                }
            }
            nodes.Add(node);
        }

        return nodes;
    }
}