namespace DiffusionDeck.ComfyUI
{
    public class Node
    {
        private string _name = string.Empty;
        public int RefId { get; set; }
        public string Id { get; set; } = string.Empty;

        public string Name
        {
            get => _name;
            set => _name = value;
        }

        public string Label => _name.Replace("_", "__");

        public List<Input> Inputs { get; set; } = new();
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
