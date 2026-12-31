using System.Collections.Generic;

namespace Jellyfin.Plugin.CustomSearch.Search;

/// <summary>
/// A search term split into title words, phrases, structured criteria, and excluded title terms.
/// </summary>
internal sealed class ParsedSearchQuery
{
    /// <summary>
    /// Gets the normalized title search words.
    /// </summary>
    public IReadOnlyList<string> TitleWords { get; init; } = [];

    /// <summary>
    /// Gets quoted title phrases whose words must appear consecutively in a title field.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<string>> TitlePhrases { get; init; } = [];

    /// <summary>
    /// Gets the structured criteria.
    /// </summary>
    public IReadOnlyList<SearchCriterion> Criteria { get; init; } = [];

    /// <summary>
    /// Gets groups of alternative criteria.
    /// </summary>
    public IReadOnlyList<SearchCriterionGroup> AnyGroups { get; init; } = [];

    /// <summary>
    /// Gets normalized free-text phrases excluded from results.
    /// </summary>
    public IReadOnlyList<string> ExcludedTitleTerms { get; init; } = [];

    /// <summary>
    /// Gets the result ordering field.
    /// </summary>
    public SearchSortField SortField { get; init; } = SearchSortField.Relevance;

    /// <summary>
    /// Gets a value indicating whether an explicit sort is descending.
    /// </summary>
    public bool SortDescending { get; init; }

    /// <summary>
    /// Gets a value indicating whether all criteria were parsed successfully.
    /// </summary>
    public bool IsValid { get; init; } = true;
}
