using System.Collections.Generic;

namespace Jellyfin.Plugin.CustomSearch.Search;

/// <summary>
/// A structured criterion extracted from a search term.
/// </summary>
/// <param name="Kind">The criterion kind.</param>
/// <param name="Values">The normalized values; positive text criteria require all values, negated criteria exclude any value.</param>
/// <param name="YearRanges">The production year ranges for year criteria.</param>
/// <param name="RatingRanges">The rating ranges for rating criteria.</param>
/// <param name="RuntimeRanges">The runtime ranges for runtime criteria.</param>
/// <param name="IsNegated">Whether the criterion is negated.</param>
internal sealed record SearchCriterion(
    SearchCriterionKind Kind,
    IReadOnlyList<string> Values,
    IReadOnlyList<SearchYearRange> YearRanges,
    IReadOnlyList<SearchRatingRange> RatingRanges,
    IReadOnlyList<SearchRuntimeRange> RuntimeRanges,
    bool IsNegated);
