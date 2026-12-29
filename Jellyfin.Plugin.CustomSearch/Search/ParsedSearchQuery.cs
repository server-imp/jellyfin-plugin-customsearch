using System.Collections.Generic;

namespace Jellyfin.Plugin.CustomSearch.Search;

/// <summary>
/// A search term split into title words, structured criteria, and excluded title terms.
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
    /// Gets normalized free-text phrases excluded from results.
    /// </summary>
    public IReadOnlyList<string> ExcludedTitleTerms { get; init; } = [];

    /// <summary>
    /// Gets a value indicating whether results should be returned in random order.
    /// </summary>
    public bool SortRandom { get; init; }

    /// <summary>
    /// Gets a value indicating whether all criteria were parsed successfully.
    /// </summary>
    public bool IsValid { get; init; } = true;
}
