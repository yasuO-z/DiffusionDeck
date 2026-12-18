using SQLite;

namespace DiffusionDeck.Database.Models;

public class NodeProperty
{
    public int NodeId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
}