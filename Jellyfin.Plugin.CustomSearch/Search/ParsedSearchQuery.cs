using System.Collections.Generic;

namespace Jellyfin.Plugin.CustomSearch.Search;

/// <summary>
/// A search term split into title words and structured criteria.
/// </summary>
internal sealed class ParsedSearchQuery
{
    /// <summary>
    /// Gets the normalized title search words.
    /// </summary>
    public IReadOnlyList<string> TitleWords { get; init; } = [];

    /// <summary>
    /// Gets the structured criteria.
    /// </summary>
    public IReadOnlyList<SearchCriterion> Criteria { get; init; } = [];

    /// <summary>
    /// Gets a value indicating whether all criteria were parsed successfully.
    /// </summary>
    public bool IsValid { get; init; } = true;
}
