namespace Jellyfin.Plugin.CustomSearch.Search;

/// <summary>
/// The ordering used for search results.
/// </summary>
internal enum SearchSortField
{
    /// <summary>
    /// Rank by relevance, or by rating for criteria-only searches.
    /// </summary>
    Relevance,

    /// <summary>
    /// Return matching results in random order.
    /// </summary>
    Random,

    /// <summary>
    /// Order by production year.
    /// </summary>
    Year,

    /// <summary>
    /// Order by external user rating.
    /// </summary>
    Rating,

    /// <summary>
    /// Order by display title.
    /// </summary>
    Title,

    /// <summary>
    /// Order by runtime.
    /// </summary>
    Runtime
}
