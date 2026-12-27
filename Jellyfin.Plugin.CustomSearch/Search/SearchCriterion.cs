using System.Collections.Generic;

namespace Jellyfin.Plugin.CustomSearch.Search;

/// <summary>
/// A structured criterion extracted from a search term.
/// </summary>
/// <param name="Kind">The criterion kind.</param>
/// <param name="Values">The normalized values; all values must match.</param>
/// <param name="MinYear">The inclusive minimum year for year criteria.</param>
/// <param name="MaxYear">The inclusive maximum year for year criteria.</param>
internal sealed record SearchCriterion(
    SearchCriterionKind Kind,
    IReadOnlyList<string> Values,
    int MinYear,
    int MaxYear);
