using System.Text.Json;

namespace DiffusionDeck.ComfyUI;

public class AnimatedWebPWorkflowParser : IWorkflowParser
{
    private readonly Dictionary<string, List<string>> _propertiesLookup;

    public AnimatedWebPWorkflowParser(INodePropertyCache nodePropertyCache)
    {
        _propertiesLookup = nodePropertyCache.GetPropertiesLookup();
    }

    public IReadOnlyCollection<Node> Parse(string workflowId, JsonElement rootElement)
    {
        if (rootElement.ValueKind != JsonValueKind.Object ||
            !rootElement.TryGetProperty("nodes", out var nodesProp) ||
            nodesProp.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var result = new List<Node>();

        foreach (var node in nodesProp.EnumerateArray())
        {
            if (node.ValueKind != JsonValueKind.Object ||
                !node.TryGetProperty("id", out var idProp) ||
                !node.TryGetProperty("type", out var typeProp) ||
                typeProp.ValueKind != JsonValueKind.String)
            {
                continue;
            }

            var id = idProp.ValueKind switch
            {
                JsonValueKind.Number when idProp.TryGetInt32(out var intId) => intId.ToString(),
                JsonValueKind.String => idProp.GetString(),
                _ => null
            };
            if (string.IsNullOrWhiteSpace(id))
            {
                continue;
            }

            var name = typeProp.GetString();
            if (name is null || !_propertiesLookup.TryGetValue(name, out var properties))
            {
                continue;
            }

            if (!node.TryGetProperty("widgets_values", out var widgetsProp) ||
                widgetsProp.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            var values = widgetsProp.EnumerateArray()
                .Select(d => d.ValueKind switch
                {
                    JsonValueKind.String => (object?)d.GetString(),
                    JsonValueKind.Number => d.TryGetInt32(out var i) ? (object)i : d.GetDouble(),
                    _ => null
                });

            var inputs = properties.Zip(values)
                .Where(d => d.Second is not null)
                .Select(d => new Input(d.First, d.Second!))
                .ToList();

            var outputNode = new Node
            {
                Id = id,
                Name = name,
                Inputs = inputs,
            };

            result.Add(outputNode);
        }

        return result;
    }
}