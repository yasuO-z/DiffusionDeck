using System.Text.Json;

namespace DiffusionDeck.ComfyUI;

public class NodePropertyCache : INodePropertyCache
{
    private Dictionary<string, List<string>> _cache = new();

    public void Load(string path)
    {
        var json = File.ReadAllText(path);
        _cache = JsonSerializer.Deserialize<Dictionary<string, List<string>>>(json) ?? new();
    }

    public Dictionary<string, List<string>> GetPropertiesLookup()
    {
        return _cache;
    }
}