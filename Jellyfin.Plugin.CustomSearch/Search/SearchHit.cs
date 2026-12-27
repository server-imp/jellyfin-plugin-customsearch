using System;

namespace Jellyfin.Plugin.CustomSearch.Search;

/// <summary>
/// A ranked search result produced by a search engine.
/// </summary>
/// <param name="ItemId">The matching item identifier.</param>
/// <param name="Score">The relevance score; higher values are better.</param>
public readonly record struct SearchHit(Guid ItemId, float Score);
