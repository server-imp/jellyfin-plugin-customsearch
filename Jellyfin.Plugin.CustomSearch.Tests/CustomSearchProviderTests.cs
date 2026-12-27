using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.CustomSearch.Search;
using MediaBrowser.Controller.Library;

namespace Jellyfin.Plugin.CustomSearch.Tests;

public class CustomSearchProviderTests
{
    [Fact]
    public async Task Provider_NotReady_CannotSearchAndReturnsNoResults()
    {
        var engine = new InMemorySearchEngine();
        var itemId = Guid.NewGuid();
        engine.Index(new SearchIndexItem
        {
            ItemId = itemId,
            Name = "The Dark Knight",
            ItemType = BaseItemKind.Movie,
            MediaType = MediaType.Video
        });

        var provider = new CustomSearchProvider(engine);
        var query = new SearchProviderQuery { SearchTerm = "knight dark" };

        Assert.False(provider.CanSearch(query));
        Assert.Empty(await engine.SearchAsync(query, CancellationToken.None));

        ISearchProvider baseProvider = provider;
        Assert.Empty(await baseProvider.SearchAsync(query, CancellationToken.None));

        var streamed = new List<SearchResult>();
        await foreach (var result in provider.SearchAsync(query, CancellationToken.None))
        {
            streamed.Add(result);
        }

        Assert.Empty(streamed);
    }

    [Fact]
    public async Task Provider_WhenReady_StreamsAndReturnsRankedResults()
    {
        var engine = new InMemorySearchEngine();
        var itemId = Guid.NewGuid();
        engine.Index(new SearchIndexItem
        {
            ItemId = itemId,
            Name = "The Dark Knight",
            ItemType = BaseItemKind.Movie,
            MediaType = MediaType.Video
        });
        engine.MarkReady();

        var provider = new CustomSearchProvider(engine);
        var query = new SearchProviderQuery { SearchTerm = "knight dark" };

        Assert.True(provider.CanSearch(query));
        Assert.Equal("CustomSearch", provider.Name);
        Assert.Equal(0, provider.Priority);

        var streamed = new List<SearchResult>();
        await foreach (var result in provider.SearchAsync(query, CancellationToken.None))
        {
            streamed.Add(result);
        }

        Assert.Single(streamed);
        Assert.Equal(itemId, streamed[0].ItemId);

        ISearchProvider baseProvider = provider;
        var results = await baseProvider.SearchAsync(query, CancellationToken.None);
        Assert.Single(results);
        Assert.Equal(itemId, results[0].ItemId);
        Assert.Equal(streamed[0].Score, results[0].Score);

        Assert.False(provider.CanSearch(new SearchProviderQuery { SearchTerm = "   " }));
    }
}
