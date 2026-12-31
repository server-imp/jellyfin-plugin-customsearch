using System.Collections.Generic;

namespace Jellyfin.Plugin.CustomSearch.Search;

/// <summary>
/// A group of criteria in which any one criterion may match.
/// </summary>
/// <param name="Criteria">The alternative criteria.</param>
internal sealed record SearchCriterionGroup(IReadOnlyList<SearchCriterion> Criteria);
