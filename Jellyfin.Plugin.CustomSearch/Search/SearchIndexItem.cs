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
}
