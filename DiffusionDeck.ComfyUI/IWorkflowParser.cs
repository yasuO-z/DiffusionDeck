using System.Text.Json;

namespace DiffusionDeck.ComfyUI;

public interface IWorkflowParser
{
    public IReadOnlyCollection<Node> Parse(string workflowId, JsonElement rootElement);
}