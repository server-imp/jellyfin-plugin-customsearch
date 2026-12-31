using System;
using System.Collections.Generic;
using Jellyfin.Data.Enums;

namespace Jellyfin.Plugin.CustomSearch.Search;

/// <summary>
/// An item stored in the search index.
/// </summary>
public sealed class SearchIndexItem
{
    /// <summary>
    /// Gets the item identifier.
    /// </summary>
    public required Guid ItemId { get; init; }

    /// <summary>
    /// Gets the display name.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// Gets the Jellyfin item type.
    /// </summary>
    public required BaseItemKind ItemType { get; init; }

    /// <summary>
    /// Gets the Jellyfin media type.
    /// </summary>
    public required MediaType MediaType { get; init; }

    /// <summary>
    /// Gets the IDs of all ancestors, including collection folders.
    /// </summary>
    public IReadOnlySet<Guid> AncestorIds { get; init; } = new HashSet<Guid>();

    /// <summary>
    /// Gets the item's genres.
    /// </summary>
    public IReadOnlyList<string> Genres { get; init; } = [];

    /// <summary>
    /// Gets the item's tags.
    /// </summary>
    public IReadOnlyList<string> Tags { get; init; } = [];

    /// <summary>
    /// Gets the item's production year, if known.
    /// </summary>
    public int? ProductionYear { get; init; }

    /// <summary>
    /// Gets the item's original title, if known.
    /// </summary>
    public string? OriginalTitle { get; init; }

    /// <summary>
    /// Gets the item's sort name, if known.
    /// </summary>
    public string? SortName { get; init; }

    /// <summary>
    /// Gets the item's studios.
    /// </summary>
    public IReadOnlyList<string> Studios { get; init; } = [];

    /// <summary>
    /// Gets the item's actors.
    /// </summary>
    public IReadOnlyList<string> Actors { get; init; } = [];

    /// <summary>
    /// Gets the item's guest stars.
    /// </summary>
    public IReadOnlyList<string> GuestStars { get; init; } = [];

    /// <summary>
    /// Gets the item's directors.
    /// </summary>
    public IReadOnlyList<string> Directors { get; init; } = [];

    /// <summary>
    /// Gets the item's writers.
    /// </summary>
    public IReadOnlyList<string> Writers { get; init; } = [];

    /// <summary>
    /// Gets the item's producers.
    /// </summary>
    public IReadOnlyList<string> Producers { get; init; } = [];

    /// <summary>
    /// Gets the item's composers.
    /// </summary>
    public IReadOnlyList<string> Composers { get; init; } = [];

    /// <summary>
    /// Gets the item's official or parental rating, if known.
    /// </summary>
    public string? OfficialRating { get; init; }

    /// <summary>
    /// Gets the item's runtime in minutes, if known.
    /// </summary>
    public int? RuntimeMinutes { get; init; }

    /// <summary>
    /// Gets the item's album names.
    /// </summary>
    public IReadOnlyList<string> Albums { get; init; } = [];

    /// <summary>
    /// Gets the item's artists.
    /// </summary>
    public IReadOnlyList<string> Artists { get; init; } = [];

    /// <summary>
    /// Gets the item's track names.
    /// </summary>
    public IReadOnlyList<string> Tracks { get; init; } = [];

    /// <summary>
    /// Gets the item's community rating, if known.
    /// </summary>
    public float? CommunityRating { get; init; }

    /// <summary>
    /// Gets the item's critic rating, if known.
    /// </summary>
    public float? CriticRating { get; init; }

    /// <summary>
    /// Gets the item's production countries or locations.
    /// </summary>
    public IReadOnlyList<string> ProductionLocations { get; init; } = [];

    /// <summary>
    /// Gets the item's original language, if known.
    /// </summary>
    public string? OriginalLanguage { get; init; }

    /// <summary>
    /// Gets the languages of the item's audio streams.
    /// </summary>
    public IReadOnlyList<string> AudioLanguages { get; init; } = [];

    /// <summary>
    /// Gets the languages of the item's subtitle streams.
    /// </summary>
    public IReadOnlyList<string> SubtitleLanguages { get; init; } = [];

    /// <summary>
    /// Gets the names of the collections or box sets containing the item.
    /// </summary>
    public IReadOnlyList<string> Collections { get; init; } = [];

    /// <summary>
    /// Gets the item's external provider identifiers keyed by provider name.
    /// </summary>
    public IReadOnlyDictionary<string, string> ProviderIds { get; init; } = new Dictionary<string, string>();
}
