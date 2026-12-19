namespace DiffusionDeck.ComfyUI;

public class Input
{
    public string Name { get; set; }
    public object Value { get; set; }

    public Input(string name, object value)
    {
        Name = name;
        Value = value;
    }
}