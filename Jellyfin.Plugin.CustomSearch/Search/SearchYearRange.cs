namespace Jellyfin.Plugin.CustomSearch.Search;

/// <summary>
/// An inclusive production year range. A null bound is open-ended.
/// </summary>
/// <param name="MinYear">The inclusive minimum year, or null for no lower bound.</param>
/// <param name="MaxYear">The inclusive maximum year, or null for no upper bound.</param>
internal sealed record SearchYearRange(int? MinYear, int? MaxYear);
