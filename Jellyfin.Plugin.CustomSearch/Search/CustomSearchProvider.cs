using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Configuration;

namespace Jellyfin.Plugin.CustomSearch.Search;

/// <summary>
/// Jellyfin external search provider backed by the custom search engine.
/// </summary>
public sealed class CustomSearchProvider : IExternalSearchProvider
{
    private readonly ISearchEngine _engine;

    /// <summary>
    /// Initializes a new instance of the <see cref="CustomSearchProvider"/> class.
    /// </summary>
    /// <param name="engine">The search engine.</param>
    public CustomSearchProvider(ISearchEngine engine)
    {
        _engine = engine;
    }

    /// <inheritdoc />
    public string Name => "CustomSearch";

    /// <inheritdoc />
    public MetadataPluginType Type => MetadataPluginType.SearchProvider;

    /// <inheritdoc />
    public int Priority => 0;

    /// <inheritdoc />
    public bool CanSearch(SearchProviderQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        var enabled = Plugin.Instance?.Configuration?.EnableSearchProvider ?? true;
        return enabled && _engine.IsReady && !string.IsNullOrWhiteSpace(query.SearchTerm);
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<SearchResult> SearchAsync(
        SearchProviderQuery query,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var hits = await _engine.SearchAsync(query, cancellationToken).ConfigureAwait(false);
        foreach (var hit in hits)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return new SearchResult(hit.ItemId, hit.Score);
        }
    }

    async Task<IReadOnlyList<SearchResult>> ISearchProvider.SearchAsync(
        SearchProviderQuery query,
        CancellationToken cancellationToken)
    {
        var results = new List<SearchResult>();
        await foreach (var result in SearchAsync(query, cancellationToken).ConfigureAwait(false))
        {
            results.Add(result);
        }

        return results;
    }
}
