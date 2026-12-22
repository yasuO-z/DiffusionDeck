using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace DiffusionDeck.Common.Query;

public class Filter
{

    public bool UsePrompt { get; set; }
    public string Prompt { get; set; } = string.Empty;
    public bool UsePromptEx { get; set; }
    public string PromptEx { get; set; } = string.Empty;
    public bool UseNegativePrompt { get; set; }
    public string NegativePrompt { get; set; } = string.Empty;
    public bool UseNegativePromptEx { get; set; }
    public string NegativePromptEx { get; set; } = string.Empty;
    public bool UseSteps { get; set; }
    public string Steps { get; set; } = string.Empty;
    public bool UseSampler { get; set; }
    public string Sampler { get; set; } = string.Empty;
    public bool UseSeed { get; set; }
    public string? SeedStart { get; set; }
    public string? SeedEnd { get; set; }
    public bool UseCFGScale { get; set; }
    public string CFGScale { get; set; } = string.Empty;
    public bool UseSize { get; set; }
    public string SizeOp { get; set; } = string.Empty;
    public string? Width { get; set; }
    public string? Height { get; set; }
    public bool UseModelHash { get; set; }
    public string ModelHash { get; set; } = string.Empty;
    public bool UseModelName { get; set; }
    public string ModelName { get; set; } = string.Empty;

    public bool UseFavorite { get; set; }
    public bool Favorite { get; set; }
    public bool UseRating { get; set; }
    public string RatingOp { get; set; } = string.Empty;
    public int? Rating { get; set; }
    public bool Unrated { get; set; }
    public bool UseTypes { get; set; }
    public List<ImageType>? Types { get; set; }
    public bool UseNSFW { get; set; }
    public bool NSFW { get; set; }
    public bool UseForDeletion { get; set; }
    public bool ForDeletion { get; set; }

    public bool UseBatchSize { get; set; }
    public int BatchSize { get; set; }

    public bool UseBatchPos { get; set; }
    public int BatchPos { get; set; }

    public bool UseAestheticScore { get; set; }
    public bool NoAestheticScore { get; set; }
    public string AestheticScoreOp { get; set; } = string.Empty;
    public double? AestheticScore { get; set; }

    public bool UsePath { get; set; }
    public string Path { get; set; } = string.Empty;

    public bool UseCreationDate { get; set; }
    public DateTime? Start { get; set; }
    public DateTime? End { get; set; }

    public bool UseHyperNet { get; set; }
    public string HyperNet { get; set; } = string.Empty;

    public bool UseHyperNetStr { get; set; }
    public string HyperNetStrOp { get; set; } = string.Empty;
    public double HyperNetStr { get; set; }

    public bool UseNoMetadata { get; set; }
    public bool NoMetadata { get; set; }

    [JsonIgnore]
    public bool IsEmpty => !(UsePrompt ||
                            UsePromptEx ||
                            UseNegativePrompt ||
                            UseNegativePromptEx ||
                            UseSteps ||
                            UseSampler ||
                            UseSeed ||
                            UseCFGScale ||
                            UseSize ||
                            UseModelHash ||
                            UseModelName ||
                            UseFavorite ||
                            UseRating ||
                            Unrated ||
                            UseTypes ||
                            UseNSFW ||
                            UseForDeletion ||
                            UseBatchSize ||
                            UseBatchPos ||
                            NoAestheticScore ||
                            UseAestheticScore ||
                            UsePath ||
                            UseCreationDate ||
                            UseHyperNet ||
                            UseHyperNetStr ||
                            UseNoMetadata ||
                            UseAlbum ||
                            UseFolder ||
                            UseInAlbum ||
                            UseUnavailable ||
                            NodeFilters?.Any(d => d.IsActive && (!string.IsNullOrWhiteSpace(d.Node) || !string.IsNullOrWhiteSpace(d.Property) || !string.IsNullOrWhiteSpace(d.Value))) is true ||
                            AlbumIds?.Count > 0
                            );

    public bool UseFolder => !string.IsNullOrEmpty(Folder);
    public string? Folder { get; set; }
    public bool UseAlbum => !string.IsNullOrEmpty(Album);
    public string? Album { get; set; }
    public bool UseInAlbum { get; set; }
    public bool InAlbum { get; set; }
    public bool UseUnavailable { get; set; }
    public bool Unavailable { get; set; }

    public IEnumerable<NodeFilter>? NodeFilters { get; set; }
    public IReadOnlyCollection<int>? AlbumIds { get; set; }
}