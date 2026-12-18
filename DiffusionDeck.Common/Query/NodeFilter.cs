namespace DiffusionDeck.Common.Query;

public class NodeFilter
{
    public bool IsActive { get; set; }
    public NodeOperation Operation { get; set; }
    public string Node { get; set; } = string.Empty;
    public string Property { get; set; } = string.Empty;
    public NodeComparison Comparison { get; set; }
    public string Value { get; set; } = string.Empty;

}