using SQLite;

namespace DiffusionDeck.Database.Models;

public class Node
{
    [PrimaryKey, AutoIncrement]
    public int Id { get; set; }
    public int ImageId { get; set; }
    public string NodeId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;    
}