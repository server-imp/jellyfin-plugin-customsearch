using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.CustomSearch.Search;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;

namespace Jellyfin.Plugin.CustomSearch.Tests;

public class SearchSimilarityTests
{
    [Fact]
    public async Task FindSimilar_RanksSharedMetadataAndHonoursTypeAndExclusions()
    {
        var sourceId = Id("source");
        var closeId = Id("close");
        var genreOnlyId = Id("genre-only");
        var seriesId = Id("series");
        var otherId = Id("other");
        var engine = ReadyEngine();
        engine.Index(CreateItem(
            sourceId,
            "Source Movie",
            genres: ["Action", "Thriller"],
            tags: ["heist"],
            directors: ["Christopher Nolan"],
            actors: ["Christian Bale"],
            year: 2008));
        engine.Index(CreateItem(
            closeId,
            "Close Movie",
            genres: ["Action", "Thriller"],
            tags: ["heist"],
            directors: ["Christopher Nolan"],
            actors: ["Christian Bale"],
            year: 2010));
        engine.Index(CreateItem(
            genreOnlyId,
            "Genre Only Movie",
            genres: ["Action"],
            year: 2008));
        engine.Index(CreateItem(
            seriesId,
            "Similar Series",
            itemType: BaseItemKind.Series,
            genres: ["Action", "Thriller"],
            directors: ["Christopher Nolan"],
            actors: ["Christian Bale"]));
        engine.Index(CreateItem(
            otherId,
            "Unrelated Movie",
            genres: ["Comedy"]));

        var results = await engine.FindSimilarAsync(
            sourceId,
            limit: 10,
            excludedItemIds: null,
            CancellationToken.None);

        Assert.Equal([closeId, genreOnlyId], results.Select(hit => hit.ItemId));
        Assert.True(results[0].Score > results[1].Score);

        var limited = await engine.FindSimilarAsync(
            sourceId,
            limit: 1,
            excludedItemIds: [closeId],
            CancellationToken.None);
        Assert.Equal([genreOnlyId], limited.Select(hit => hit.ItemId));
    }

    [Fact]
    public async Task FindSimilar_WeightsTagsEqualToGenres()
    {
        var sourceId = Id("weight-source");
        var tagOnlyId = Id("weight-tag");
        var genreOnlyId = Id("weight-genre");
        var engine = ReadyEngine();
        engine.Index(CreateItem(sourceId, "Source", genres: ["Action"], tags: ["heist"]));
        engine.Index(CreateItem(tagOnlyId, "Tag Match", genres: ["Comedy"], tags: ["heist"]));
        engine.Index(CreateItem(genreOnlyId, "Genre Match", genres: ["Action"]));

        var results = await engine.FindSimilarAsync(
            sourceId,
            limit: 10,
            excludedItemIds: null,
            CancellationToken.None);

        Assert.Equal(2, results.Count);
        Assert.Equal(4f, results[0].Score);
        Assert.Equal(results[0].Score, results[1].Score);
    }

    [Fact]
    public async Task FindSimilar_ExcludesSourceAndSupportsMusicMetadata()
    {
        var artistId = Id("artist");
        var albumA = Id("album-a");
        var albumB = Id("album-b");
        var engine = ReadyEngine();
        engine.Index(CreateItem(
            artistId,
            "Artist",
            itemType: BaseItemKind.MusicArtist,
            mediaType: MediaType.Audio,
            artists: ["The Band"]));
        engine.Index(CreateItem(
            albumA,
            "Album One",
            itemType: BaseItemKind.MusicAlbum,
            mediaType: MediaType.Audio,
            artists: ["The Band"],
            year: 2001));
        engine.Index(CreateItem(
            albumB,
            "Album Two",
            itemType: BaseItemKind.MusicAlbum,
            mediaType: MediaType.Audio,
            artists: ["The Band"],
            year: 2002));

        var results = await engine.FindSimilarAsync(
            albumA,
            limit: 10,
            excludedItemIds: null,
            CancellationToken.None);

        Assert.Equal([albumB], results.Select(hit => hit.ItemId));

        var albumOnly = await engine.FindSimilarAsync(
            albumA,
            limit: 10,
            excludedItemIds: [albumB],
            CancellationToken.None);
        Assert.Empty(albumOnly);
    }

    [Fact]
    public async Task FindSimilar_ReturnsNothingBeforeReadyAndHonoursCancellation()
    {
        var sourceId = Id("source");
        var candidateId = Id("candidate");
        var notReady = new InMemorySearchEngine();
        notReady.Index(CreateItem(sourceId, "Source", genres: ["Action"]));
        notReady.Index(CreateItem(candidateId, "Candidate", genres: ["Action"]));

        Assert.Empty(await notReady.FindSimilarAsync(
            sourceId,
            limit: 10,
            excludedItemIds: null,
            CancellationToken.None));

        var engine = ReadyEngine();
        engine.Index(CreateItem(sourceId, "Source", genres: ["Action"]));
        engine.Index(CreateItem(candidateId, "Candidate", genres: ["Action"]));
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => engine.FindSimilarAsync(sourceId, 10, null, cts.Token));
    }

    [Fact]
    public async Task Provider_ReturnsResolvedItemsAndHonoursLimitAndExclusions()
    {
        var sourceId = Id("provider-source");
        var firstId = Id("provider-first");
        var secondId = Id("provider-second");
        var engine = ReadyEngine();
        engine.Index(CreateItem(sourceId, "Source", genres: ["Action"], actors: ["Jane Doe"]));
        engine.Index(CreateItem(firstId, "First", genres: ["Action"], actors: ["Jane Doe"]));
        engine.Index(CreateItem(secondId, "Second", genres: ["Action"]));

        var source = new Movie { Id = sourceId, Name = "Source" };
        var first = new Movie { Id = firstId, Name = "First" };
        var second = new Movie { Id = secondId, Name = "Second" };
        var libraryManager = DispatchProxy.Create<ILibraryManager, FakeLibraryManager>();
        var fakeLibraryManager = (FakeLibraryManager)(object)libraryManager;
        fakeLibraryManager.ItemsById[sourceId] = source;
        fakeLibraryManager.ItemsById[firstId] = first;
        fakeLibraryManager.ItemsById[secondId] = second;
        var provider = new CustomSimilarItemsProvider(engine, libraryManager);

        Assert.Equal("CustomSearch", provider.Name);
        Assert.Equal(MediaBrowser.Model.Configuration.MetadataPluginType.LocalSimilarityProvider, provider.Type);
        Assert.Null(provider.CacheDuration);
        Assert.True(provider.Supports(typeof(Movie)));
        Assert.True(provider.Supports(typeof(Series)));
        Assert.False(provider.Supports(typeof(string)));

        var results = await provider.GetSimilarItemsAsync(
            source,
            new SimilarItemsQuery { Limit = 10 },
            CancellationToken.None);
        Assert.Equal([firstId, secondId], results.Select(item => item.Id));

        var limited = await provider.GetSimilarItemsAsync(
            source,
            new SimilarItemsQuery { Limit = 1, ExcludeItemIds = [firstId] },
            CancellationToken.None);
        Assert.Equal([secondId], limited.Select(item => item.Id));
    }

    [Fact]
    public async Task Provider_NotReadyOrDisabledReturnsEmpty()
    {
        var sourceId = Id("provider-not-ready");
        var candidateId = Id("provider-candidate");
        var engine = new InMemorySearchEngine();
        engine.Index(CreateItem(sourceId, "Source", genres: ["Action"]));
        engine.Index(CreateItem(candidateId, "Candidate", genres: ["Action"]));
        var source = new Movie { Id = sourceId, Name = "Source" };
        var libraryManager = DispatchProxy.Create<ILibraryManager, FakeLibraryManager>();
        var provider = new CustomSimilarItemsProvider(engine, libraryManager);

        var results = await provider.GetSimilarItemsAsync(
            source,
            new SimilarItemsQuery(),
            CancellationToken.None);

        Assert.Empty(results);
        Assert.Empty(await provider.GetSimilarItemsAsync(
            source,
            new SimilarItemsQuery { Limit = 0 },
            CancellationToken.None));
    }

    private static InMemorySearchEngine ReadyEngine()
    {
        var engine = new InMemorySearchEngine();
        engine.MarkReady();
        return engine;
    }

    private static Guid Id(string value)
    {
        var bytes = new byte[16];
        var text = System.Text.Encoding.UTF8.GetBytes(value);
        Array.Copy(text, bytes, Math.Min(text.Length, bytes.Length));
        return new Guid(bytes);
    }

    private static SearchIndexItem CreateItem(
        Guid itemId,
        string name,
        BaseItemKind itemType = BaseItemKind.Movie,
        MediaType mediaType = MediaType.Video,
        IReadOnlyList<string>? genres = null,
        IReadOnlyList<string>? tags = null,
        IReadOnlyList<string>? actors = null,
        IReadOnlyList<string>? directors = null,
        IReadOnlyList<string>? artists = null,
        int? year = null)
    {
        return new SearchIndexItem
        {
            ItemId = itemId,
            Name = name,
            ItemType = itemType,
            MediaType = mediaType,
            Genres = genres ?? [],
            Tags = tags ?? [],
            Actors = actors ?? [],
            Directors = directors ?? [],
            Artists = artists ?? [],
            ProductionYear = year
        };
    }

    private class FakeLibraryManager : DispatchProxy
    {
        public Dictionary<Guid, BaseItem> ItemsById { get; } = [];

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod is null)
            {
                return null;
            }

            if (targetMethod.Name == nameof(ILibraryManager.GetItemById)
                && args is { Length: 1 }
                && args[0] is Guid itemId)
            {
                return ItemsById.GetValueOrDefault(itemId);
            }

            if (targetMethod.ReturnType == typeof(void))
            {
                return null;
            }

            return targetMethod.ReturnType.IsValueType
                ? Activator.CreateInstance(targetMethod.ReturnType)
                : null;
        }
    }
}
