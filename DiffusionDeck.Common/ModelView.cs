namespace DiffusionDeck.Common;

public class ModelView
{
    public string? Name { get; set; }
    public string Path { get; set; } = string.Empty;
    public string? Hash { get; set; }
    public string? Hashv2 { get; set; }
    public string? SHA256 { get; set; }
    public int ImageCount { get; set; }
}
