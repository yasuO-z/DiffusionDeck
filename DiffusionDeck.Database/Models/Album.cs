using SQLite;

namespace DiffusionDeck.Database.Models;

public class Album
{
    [PrimaryKey, AutoIncrement]
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public int Order { get; set; }
    public DateTime LastUpdated { get; set; }

}