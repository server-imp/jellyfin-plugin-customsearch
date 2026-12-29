namespace Jellyfin.Plugin.CustomSearch.Search;

/// <summary>
/// A rating range with inclusive or exclusive bounds. A null bound is open-ended.
/// </summary>
/// <param name="MinValue">The minimum rating, or null for no lower bound.</param>
/// <param name="MinExclusive">Whether the minimum rating is excluded.</param>
/// <param name="MaxValue">The maximum rating, or null for no upper bound.</param>
/// <param name="MaxExclusive">Whether the maximum rating is excluded.</param>
internal sealed record SearchRatingRange(float? MinValue, bool MinExclusive, float? MaxValue, bool MaxExclusive);
