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
    /// Matches an inclusive production year range.
    /// </summary>
    Year
}
