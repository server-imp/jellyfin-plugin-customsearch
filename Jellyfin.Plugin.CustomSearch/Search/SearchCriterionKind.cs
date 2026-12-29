namespace Jellyfin.Plugin.CustomSearch.Search;

/// <summary>
/// The kind of structured search criterion.
/// </summary>
internal enum SearchCriterionKind
{
    /// <summary>
    /// Matches one of the listed genres.
    /// </summary>
    Genre,

    /// <summary>
    /// Matches one of the listed tags.
    /// </summary>
    Tag,

    /// <summary>
    /// Matches items whose production year is within the requested ranges.
    /// </summary>
    Year,

    /// <summary>
    /// Matches one of the listed Jellyfin item types.
    /// </summary>
    Type,

    /// <summary>
    /// Matches items whose user rating is within the requested ranges.
    /// </summary>
    Rating,

    /// <summary>
    /// Matches one of the listed actor names.
    /// </summary>
    Actor,

    /// <summary>
    /// Matches one of the listed director names.
    /// </summary>
    Director,

    /// <summary>
    /// Matches one of the listed studio names.
    /// </summary>
    Studio
}
