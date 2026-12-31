using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.CustomSearch.Search;
using MediaBrowser.Controller.Library;

namespace Jellyfin.Plugin.CustomSearch.Tests;

public class SearchExtendedMetadataTests
{
    [Fact]
    public async Task Search_SupportsProviderIdsAndAutoDetectsImdbIds()
    {
        var engine = ReadyEngine();
        var matrix = Id("provider-matrix");
        var other = Id("provider-other");

        engine.Index(CreateItem(
            matrix,
            "The Matrix",
            providerIds: new Dictionary<string, string>
            {
                ["Imdb"] = "tt0133093",
                ["Tmdb"] = "603",
                ["Tvdb"] = "12345"
            }));
        engine.Index(CreateItem(
            other,
            "Other Movie",
            providerIds: new Dictionary<string, string>
            {
                ["Imdb"] = "tt9999999"
            }));

        Assert.Equal([matrix], await FindIdsAsync(engine, "imdb:tt0133093"));
        Assert.Equal([matrix], await FindIdsAsync(engine, "imdbid:TT0133093"));
        Assert.Equal([matrix], await FindIdsAsync(engine, "tmdb:603"));
        Assert.Equal([matrix], await FindIdsAsync(engine, "tvdb:12345"));
        Assert.Equal([matrix], await FindIdsAsync(engine, "providerid:imdb=tt0133093"));
        Assert.Equal([matrix], await FindIdsAsync(engine, "tt0133093"));
        Assert.Equal([matrix], await FindIdsAsync(engine, "matrix tt0133093"));
        Assert.Equal([matrix], await FindIdsAsync(engine, "imdb:tt1111111,tt0133093"));
        Assert.Equal([other], await FindIdsAsync(engine, "imdb:tt9999999"));
        Assert.Equal([other], await FindIdsAsync(engine, "-imdb:tt0133093"));
        Assert.Empty(await FindIdsAsync(engine, "imdb:"));
        Assert.Empty(await FindIdsAsync(engine, "providerid:badformat"));
        Assert.Empty(await FindIdsAsync(engine, "tt123456"));
    }

    [Fact]
    public async Task Search_SupportsExtendedMetadataCriteria()
    {
        var engine = ReadyEngine();
        var matrix = Id("extended-matrix");
        var other = Id("extended-other");

        engine.Index(CreateItem(
            matrix,
            "The Matrix",
            actors: ["Keanu Reeves"],
            guestStars: ["Guest Star"],
            directors: ["Lana Wachowski"],
            productionLocations: ["United States"],
            originalLanguage: "eng",
            audioLanguages: ["eng", "spa"],
            subtitleLanguages: ["fre"],
            collections: ["The Matrix Collection"]));
        engine.Index(CreateItem(
            other,
            "Other Movie",
            actors: ["Other Actor"],
            productionLocations: ["France"],
            originalLanguage: "fre",
            audioLanguages: ["fre"],
            collections: ["Other Collection"]));

        Assert.Equal([matrix], await FindIdsAsync(engine, "country:us"));
        Assert.Equal([matrix], await FindIdsAsync(engine, "country:\"united states\""));
        Assert.Equal([other], await FindIdsAsync(engine, "country:france"));
        AssertSameSet([matrix, other], await FindIdsAsync(engine, "country:us,france"));

        Assert.Equal([matrix], await FindIdsAsync(engine, "language:english"));
        Assert.Equal([matrix], await FindIdsAsync(engine, "language:spanish"));
        AssertSameSet([matrix, other], await FindIdsAsync(engine, "language:french"));
        Assert.Empty(await FindIdsAsync(engine, "language:japanese"));
        AssertSameSet([matrix, other], await FindIdsAsync(engine, "language:eng,fre"));

        Assert.Equal([matrix], await FindIdsAsync(engine, "audiolanguage:eng"));
        Assert.Equal([other], await FindIdsAsync(engine, "audiolanguage:fre"));
        Assert.Equal([matrix], await FindIdsAsync(engine, "sublanguage:fre"));
        Assert.Empty(await FindIdsAsync(engine, "sublanguage:eng"));

        Assert.Equal([matrix], await FindIdsAsync(engine, "person:reeves"));
        Assert.Equal([matrix], await FindIdsAsync(engine, "person:\"lana wachowski\""));
        Assert.Equal([matrix], await FindIdsAsync(engine, "person:\"guest star\""));
        Assert.Equal([other], await FindIdsAsync(engine, "person:other"));
        Assert.Equal([matrix], await FindIdsAsync(engine, "gueststar:guest"));
        Assert.Empty(await FindIdsAsync(engine, "gueststar:reeves"));
        Assert.Empty(await FindIdsAsync(engine, "actor:guest"));

        Assert.Equal([matrix], await FindIdsAsync(engine, "collection:\"matrix collection\""));
        Assert.Equal([matrix], await FindIdsAsync(engine, "collection:matrix"));
        Assert.Equal([matrix], await FindIdsAsync(engine, "boxset:matrix"));
        Assert.Equal([other], await FindIdsAsync(engine, "collections:other"));

        Assert.Equal([other], await FindIdsAsync(engine, "-country:us"));
        Assert.Equal([other], await FindIdsAsync(engine, "-language:eng"));
        Assert.Equal([other], await FindIdsAsync(engine, "-person:reeves"));
        Assert.Equal([other], await FindIdsAsync(engine, "-gueststar:guest"));
        Assert.Equal([other], await FindIdsAsync(engine, "-collection:matrix"));
    }

    [Fact]
    public async Task Index_UpdateRemovesExtendedMetadataPostings()
    {
        var engine = ReadyEngine();
        var itemId = Id("extended-update");

        engine.Index(CreateItem(
            itemId,
            "Original Movie",
            guestStars: ["Old Guest"],
            productionLocations: ["United States"],
            audioLanguages: ["eng"],
            subtitleLanguages: ["fre"],
            collections: ["Old Collection"],
            providerIds: new Dictionary<string, string> { ["Imdb"] = "tt0133093" }));

        Assert.Equal([itemId], await FindIdsAsync(engine, "gueststar:old"));
        Assert.Equal([itemId], await FindIdsAsync(engine, "country:us"));
        Assert.Equal([itemId], await FindIdsAsync(engine, "audiolanguage:eng"));
        Assert.Equal([itemId], await FindIdsAsync(engine, "sublanguage:fre"));
        Assert.Equal([itemId], await FindIdsAsync(engine, "collection:\"old collection\""));
        Assert.Equal([itemId], await FindIdsAsync(engine, "imdb:tt0133093"));

        engine.Index(CreateItem(
            itemId,
            "Updated Movie",
            guestStars: ["New Guest"],
            productionLocations: ["France"],
            audioLanguages: ["spa"],
            subtitleLanguages: ["ger"],
            collections: ["New Collection"],
            providerIds: new Dictionary<string, string> { ["Imdb"] = "tt9999999" }));

        Assert.Empty(await FindIdsAsync(engine, "gueststar:old"));
        Assert.Empty(await FindIdsAsync(engine, "country:us"));
        Assert.Empty(await FindIdsAsync(engine, "audiolanguage:eng"));
        Assert.Empty(await FindIdsAsync(engine, "sublanguage:fre"));
        Assert.Empty(await FindIdsAsync(engine, "collection:\"old collection\""));
        Assert.Empty(await FindIdsAsync(engine, "imdb:tt0133093"));
        Assert.Equal([itemId], await FindIdsAsync(engine, "gueststar:new"));
        Assert.Equal([itemId], await FindIdsAsync(engine, "country:france"));
        Assert.Equal([itemId], await FindIdsAsync(engine, "audiolanguage:spanish"));
        Assert.Equal([itemId], await FindIdsAsync(engine, "sublanguage:german"));
        Assert.Equal([itemId], await FindIdsAsync(engine, "collection:\"new collection\""));
        Assert.Equal([itemId], await FindIdsAsync(engine, "imdb:tt9999999"));
    }

    [Fact]
    public void Statistics_IncludeExtendedMetadataCounts()
    {
        var engine = ReadyEngine();
        engine.Index(CreateItem(
            Id("extended-stats"),
            "Stats Movie",
            genres: ["Action"],
            actors: ["Keanu Reeves"],
            guestStars: ["Guest Star"],
            directors: ["Lana Wachowski"],
            writers: ["Jane Doe"],
            producers: ["John Smith"],
            composers: ["Hans Zimmer"],
            studios: ["Warner Bros"],
            officialRating: "PG-13",
            runtime: 120,
            productionLocations: ["United States"],
            originalLanguage: "eng",
            audioLanguages: ["spa"],
            subtitleLanguages: ["fre"],
            collections: ["Stats Collection"],
            albums: ["Stats Album"],
            artists: ["Stats Artist"],
            tracks: ["Stats Track"],
            providerIds: new Dictionary<string, string>
            {
                ["Imdb"] = "tt0133093",
                ["Tmdb"] = "603"
            }));

        var stats = engine.GetStatistics();

        Assert.Equal(1, stats.ItemCount);
        Assert.Equal(1, stats.GenreCount);
        Assert.True(stats.ActorCount >= 1);
        Assert.True(stats.GuestStarCount >= 1);
        Assert.True(stats.DirectorCount >= 1);
        Assert.True(stats.WriterCount >= 1);
        Assert.True(stats.ProducerCount >= 1);
        Assert.True(stats.ComposerCount >= 1);
        Assert.True(stats.StudioCount >= 1);
        Assert.True(stats.PersonCount >= 5);
        Assert.Equal(1, stats.RuntimeCount);
        Assert.Equal(1, stats.OfficialRatingCount);
        Assert.Equal(1, stats.CountryCount);
        Assert.True(stats.LanguageCount >= 3);
        Assert.Equal(1, stats.AlbumCount);
        Assert.Equal(1, stats.ArtistCount);
        Assert.Equal(1, stats.TrackCount);
        Assert.Equal(1, stats.CollectionCount);
        Assert.Equal(2, stats.ProviderIdCount);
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
        IReadOnlyList<string>? genres = null,
        IReadOnlyList<string>? actors = null,
        IReadOnlyList<string>? guestStars = null,
        IReadOnlyList<string>? directors = null,
        IReadOnlyList<string>? writers = null,
        IReadOnlyList<string>? producers = null,
        IReadOnlyList<string>? composers = null,
        IReadOnlyList<string>? studios = null,
        string? officialRating = null,
        int? runtime = null,
        IReadOnlyList<string>? productionLocations = null,
        string? originalLanguage = null,
        IReadOnlyList<string>? audioLanguages = null,
        IReadOnlyList<string>? subtitleLanguages = null,
        IReadOnlyList<string>? collections = null,
        IReadOnlyList<string>? albums = null,
        IReadOnlyList<string>? artists = null,
        IReadOnlyList<string>? tracks = null,
        IReadOnlyDictionary<string, string>? providerIds = null,
        BaseItemKind itemType = BaseItemKind.Movie,
        MediaType mediaType = MediaType.Video)
    {
        return new SearchIndexItem
        {
            ItemId = itemId,
            Name = name,
            ItemType = itemType,
            MediaType = mediaType,
            Genres = genres ?? [],
            Actors = actors ?? [],
            GuestStars = guestStars ?? [],
            Directors = directors ?? [],
            Writers = writers ?? [],
            Producers = producers ?? [],
            Composers = composers ?? [],
            Studios = studios ?? [],
            OfficialRating = officialRating,
            RuntimeMinutes = runtime,
            ProductionLocations = productionLocations ?? [],
            OriginalLanguage = originalLanguage,
            AudioLanguages = audioLanguages ?? [],
            SubtitleLanguages = subtitleLanguages ?? [],
            Collections = collections ?? [],
            Albums = albums ?? [],
            Artists = artists ?? [],
            Tracks = tracks ?? [],
            ProviderIds = providerIds ?? new Dictionary<string, string>()
        };
    }

    private static async Task<IReadOnlyList<Guid>> FindIdsAsync(
        InMemorySearchEngine engine,
        string term)
    {
        var hits = await engine.SearchAsync(
            new SearchProviderQuery { SearchTerm = term },
            CancellationToken.None);
        return hits.Select(hit => hit.ItemId).ToArray();
    }

    private static void AssertSameSet(IEnumerable<Guid> expected, IEnumerable<Guid> actual)
    {
        Assert.Equal(expected.Order(), actual.Order());
    }
}
