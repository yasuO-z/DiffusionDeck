namespace DiffusionDeck.ComfyUI
{
    public class Node
    {
        public int RefId { get; set; }
        public string Id { get; set; } = string.Empty;

        public string Name { get; set; } = string.Empty;

        public string Label => Name.Replace("_", "__");

        public List<Input> Inputs { get; set; } = [];
        public object? ImageRef { get; set; }

        public override int GetHashCode()
        {
            var hash = Id.GetHashCode();

            if (Name != null)
            {
                hash = (hash * 397) ^ Name.GetHashCode();
            }

            if (Inputs != null)
            {
                foreach (var input in Inputs)
                {
                    hash = (hash * 397) ^ input.Name.GetHashCode();
                }
            }

            return hash;
        }
    }
}
