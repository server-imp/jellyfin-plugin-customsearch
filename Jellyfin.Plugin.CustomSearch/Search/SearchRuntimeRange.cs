namespace Jellyfin.Plugin.CustomSearch.Search;

/// <summary>
/// An inclusive runtime range in minutes. A null bound is open-ended.
/// </summary>
/// <param name="MinMinutes">The inclusive minimum runtime in minutes, or null for no lower bound.</param>
/// <param name="MaxMinutes">The inclusive maximum runtime in minutes, or null for no upper bound.</param>
internal sealed record SearchRuntimeRange(int? MinMinutes, int? MaxMinutes);
