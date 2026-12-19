using System.Text.Json;
using System.Text.Json.Serialization;

namespace DiffusionDeck.ComfyUI;

public interface INodePropertyCache
{
    Dictionary<string, List<string>> GetPropertiesLookup();
}

public class ComfyUIParser
{
    private INodePropertyCache _cache;

    public ComfyUIParser(INodePropertyCache cache)
    {
        _cache = cache;
    }

    public IReadOnlyCollection<Node>? Parse(string workflowId, string? workflow)
    {
        if (workflow == null) return null;
        using var root = JsonDocument.Parse(workflow);
        return Parse(workflowId, root.RootElement);
    }

    public IReadOnlyCollection<Node>? Parse(string workflowId, JsonElement rootElement)
    {
        if (rootElement.ValueKind == JsonValueKind.Object)
        {
            if (rootElement.TryGetProperty("prompt", out var tempElement))
            {
                rootElement = tempElement;
            }
            else if (rootElement.TryGetProperty("workflow", out var workflowElement))
            {
                rootElement = workflowElement;
            }
        }

        if (rootElement.ValueKind == JsonValueKind.String)
        {
            var str = rootElement.GetString();
            if (string.IsNullOrWhiteSpace(str)) return null;
            using var tempRoot = JsonDocument.Parse(str);
            return ParseCore(workflowId, tempRoot.RootElement);
        }

        return ParseCore(workflowId, rootElement);
    }

    private IReadOnlyCollection<Node> ParseCore(string workflowId, JsonElement rootElement)
    {
        IWorkflowParser parser;

        if (rootElement.ValueKind == JsonValueKind.Object &&
            rootElement.TryGetProperty("nodes", out var nodesProperty) &&
            nodesProperty.ValueKind == JsonValueKind.Array)
        {
            parser = new AnimatedWebPWorkflowParser(_cache);
        }
        else
        {
            parser = new SimpleWorkflowParser();
        }

        return parser.Parse(workflowId, rootElement);
    }
}