using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Library;

namespace Jellyfin.Plugin.CustomSearch.Search;

/// <summary>
/// Search engine abstraction used by the search provider and library indexer.
/// </summary>
public interface ISearchEngine
{
    /// <summary>
    /// Gets a value indicating whether the initial index build has completed.
    /// </summary>
    bool IsReady { get; }

    /// <summary>
    /// Adds or replaces an item in the index.
    /// </summary>
    /// <param name="item">The item to index.</param>
    void Index(SearchIndexItem item);

    /// <summary>
    /// Removes an item from the index.
    /// </summary>
    /// <param name="itemId">The item identifier.</param>
    void Remove(Guid itemId);

    /// <summary>
    /// Atomically replaces the entire index contents.
    /// </summary>
    /// <param name="items">The new index contents.</param>
    void ReplaceAll(IReadOnlyCollection<SearchIndexItem> items);

    /// <summary>
    /// Marks the engine ready to serve searches.
    /// </summary>
    void MarkReady();

    /// <summary>
    /// Gets diagnostic statistics for the current index.
    /// </summary>
    /// <returns>The index statistics.</returns>
    SearchIndexStatistics GetStatistics();

    /// <summary>
    /// Searches the index for items matching the query and its filters.
    /// </summary>
    /// <param name="query">The search query.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Ranked search hits.</returns>
    Task<IReadOnlyList<SearchHit>> SearchAsync(
        SearchProviderQuery query,
        CancellationToken cancellationToken);

    /// <summary>
    /// Finds items in the index similar to the specified source item.
    /// </summary>
    /// <param name="sourceItemId">The source item identifier.</param>
    /// <param name="limit">The maximum number of similar items to return.</param>
    /// <param name="excludedItemIds">Item identifiers that must not be returned.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Ranked similar item hits; higher scores are more similar.</returns>
    Task<IReadOnlyList<SearchHit>> FindSimilarAsync(
        Guid sourceItemId,
        int limit,
        IReadOnlyCollection<Guid>? excludedItemIds,
        CancellationToken cancellationToken);
}
