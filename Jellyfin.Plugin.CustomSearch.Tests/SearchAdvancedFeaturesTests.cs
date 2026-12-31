using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.CustomSearch.Search;
using MediaBrowser.Controller.Library;

namespace Jellyfin.Plugin.CustomSearch.Tests;

public class SearchAdvancedFeaturesTests
{
    [Fact]
    public async Task Search_SupportsSortModes()
    {
        var engine = ReadyEngine();
        var alpha = Id("sort-alpha");
        var beta = Id("sort-beta");
        var gamma = Id("sort-gamma");
        var zulu = Id("sort-zulu");

        engine.Index(CreateItem(alpha, "Alpha", genres: ["Action"], year: 2000, rating: 5f, runtime: 100));
        engine.Index(CreateItem(beta, "Beta", genres: ["Action"], year: 2010, rating: 8f, runtime: 150));
        engine.Index(CreateItem(gamma, "Gamma", genres: ["Action"], year: 1990, rating: 7f, runtime: 90));
        engine.Index(CreateItem(zulu, "Zulu", genres: ["Action"]));

        Assert.Equal(
            [beta, alpha, gamma, zulu],
            await FindIdsAsync(engine, "genre:action sort:year"));
        Assert.Equal(
            [gamma, alpha, beta, zulu],
            await FindIdsAsync(engine, "genre:action sort:year-asc"));
        Assert.Equal(
            [beta, gamma, alpha, zulu],
            await FindIdsAsync(engine, "genre:action sort:rating"));
        Assert.Equal(
            [alpha, gamma, beta, zulu],
            await FindIdsAsync(engine, "genre:action sort:rating-asc"));
        Assert.Equal(
            [alpha, beta, gamma, zulu],
            await FindIdsAsync(engine, "genre:action sort:title"));
        Assert.Equal(
            [zulu, gamma, beta, alpha],
            await FindIdsAsync(engine, "genre:action sort:title-desc"));
        Assert.Equal(
            [gamma, alpha, beta, zulu],
            await FindIdsAsync(engine, "genre:action sort:runtime"));
        Assert.Equal(
            [beta, alpha, gamma, zulu],
            await FindIdsAsync(engine, "genre:action sort:runtime-desc"));

        var limited = await engine.SearchAsync(
            new SearchProviderQuery
            {
                SearchTerm = "genre:action sort:year",
                Limit = 2
            },
            CancellationToken.None);
        Assert.Equal([beta, alpha], limited.Select(hit => hit.ItemId));
        Assert.True(limited[0].Score > limited[1].Score);
        Assert.Empty(await FindIdsAsync(engine, "genre:action sort:bogus"));
    }

    [Fact]
    public async Task Search_SupportsAdditionalMetadataCriteria()
    {
        var engine = ReadyEngine();
        var movie = Id("metadata-movie");
        var shortMovie = Id("metadata-short");
        var album = Id("metadata-album");
        var track = Id("metadata-track");

        engine.Index(CreateItem(
            movie,
            "Space Adventure",
            writers: ["Jane Doe"],
            producers: ["John Smith"],
            composers: ["Hans Zimmer"],
            officialRating: "PG-13",
            runtime: 120));
        engine.Index(CreateItem(
            shortMovie,
            "Short Comedy",
            writers: ["Other Writer"],
            producers: ["Other Producer"],
            composers: ["Other Composer"],
            officialRating: "R",
            runtime: 90));
        engine.Index(CreateItem(
            album,
            "Dark Side",
            itemType: BaseItemKind.MusicAlbum,
            mediaType: MediaType.Audio,
            albums: ["Dark Side"],
            artists: ["Pink Floyd"]));
        engine.Index(CreateItem(
            track,
            "Money",
            itemType: BaseItemKind.Audio,
            mediaType: MediaType.Audio,
            albums: ["Dark Side"],
            artists: ["Pink Floyd"],
            tracks: ["Money"]));

        Assert.Equal([movie], await FindIdsAsync(engine, "writer:\"jane doe\""));
        Assert.Equal([movie], await FindIdsAsync(engine, "writer:jane"));
        Assert.Equal([movie], await FindIdsAsync(engine, "producer:smith"));
        Assert.Equal([movie], await FindIdsAsync(engine, "composer:zimmer"));
        Assert.Equal([movie], await FindIdsAsync(engine, "officialrating:pg-13"));
        Assert.Equal([movie], await FindIdsAsync(engine, "officialrating:pg13"));
        Assert.Equal([movie], await FindIdsAsync(engine, "mpaa:pg-13"));
        Assert.Equal([shortMovie], await FindIdsAsync(engine, "runtime:<100"));
        AssertSameIds([movie, shortMovie], await FindIdsAsync(engine, "runtime:90-120"));
        Assert.Equal([movie], await FindIdsAsync(engine, "runtime:>=120"));
        AssertSameIds([movie, shortMovie], await FindIdsAsync(engine, "runtime:90,120"));
        Assert.Equal([movie], await FindIdsAsync(engine, "runtime:120"));
        AssertSameIds([album, track], await FindIdsAsync(engine, "album:\"dark side\""));
        AssertSameIds([album, track], await FindIdsAsync(engine, "artist:floyd"));
        AssertSameIds([album, track], await FindIdsAsync(engine, "artist:\"pink floyd\""));
        Assert.Equal([track], await FindIdsAsync(engine, "track:money"));
        Assert.Equal([movie], await FindIdsAsync(engine, "title:space"));
        Assert.Equal([movie], await FindIdsAsync(engine, "title:\"space adventure\""));
        Assert.Empty(await FindIdsAsync(engine, "title:jane"));
        AssertSameIds([shortMovie, album, track], await FindIdsAsync(engine, "-officialrating:pg-13"));
        AssertSameIds([movie, album, track], await FindIdsAsync(engine, "-runtime:<100"));
        AssertSameIds([movie, shortMovie], await FindIdsAsync(engine, "-album:\"dark side\""));
        Assert.Empty(await FindIdsAsync(engine, "runtime:not-a-runtime"));
    }

    [Fact]
    public async Task Search_SupportsAnyGroups()
    {
        var engine = ReadyEngine();
        var horror90s = Id("group-horror");
        var thriller2000s = Id("group-thriller");
        var comedy90s = Id("group-comedy");
        var action = Id("group-action");

        engine.Index(CreateItem(horror90s, "Horror Movie", genres: ["Horror"], year: 1995));
        engine.Index(CreateItem(thriller2000s, "Thriller Movie", genres: ["Thriller"], year: 2005));
        engine.Index(CreateItem(comedy90s, "Comedy Movie", genres: ["Comedy"], year: 1995));
        engine.Index(CreateItem(action, "Action Movie", genres: ["Action"], year: 1995));

        AssertSameIds(
            [horror90s, thriller2000s],
            await FindIdsAsync(engine, "any:(genre:horror genre:thriller)"));
        AssertSameIds(
            [horror90s, thriller2000s],
            await FindIdsAsync(engine, "any:(genre:horror year:2000s)"));
        Assert.Equal(
            [horror90s],
            await FindIdsAsync(engine, "any:(genre:horror genre:thriller) year:90s"));
        AssertSameIds(
            [horror90s, comedy90s, action],
            await FindIdsAsync(engine, "any:(genre:horror genre:comedy genre:action) year:90s"));
        AssertSameIds(
            [horror90s, thriller2000s, action],
            await FindIdsAsync(engine, "any:(genre:horror -genre:comedy)"));
        Assert.Empty(await FindIdsAsync(engine, "any:(genre:unknown genre:missing)"));
        Assert.Empty(await FindIdsAsync(engine, "any:()"));
        Assert.Empty(await FindIdsAsync(engine, "any:(genre:horror"));
        Assert.Empty(await FindIdsAsync(engine, "any:(any:(genre:horror genre:thriller))"));
        Assert.Empty(await FindIdsAsync(engine, "any:(genre:horror dark)"));
    }

    [Fact]
    public async Task Search_MatchesPositiveQuotedPhrasesAndOriginalTitles()
    {
        var engine = ReadyEngine();
        var exact = Id("phrase-exact");
        var originalExact = Id("phrase-original");
        var prefix = Id("phrase-prefix");
        var reversed = Id("phrase-reversed");

        engine.Index(CreateItem(exact, "Dark Knight"));
        engine.Index(CreateItem(originalExact, "Foreign Film", originalTitle: "Dark Knight"));
        engine.Index(CreateItem(prefix, "Dark Knight Rises"));
        engine.Index(CreateItem(reversed, "Knight Dark"));

        var phraseHits = await engine.SearchAsync(
            new SearchProviderQuery { SearchTerm = "\"dark knight\"" },
            CancellationToken.None);
        Assert.Equal(
            [exact, originalExact, prefix],
            phraseHits.Select(hit => hit.ItemId));
        Assert.True(phraseHits[0].Score > phraseHits[1].Score);
        Assert.True(phraseHits[1].Score > phraseHits[2].Score);

        AssertSameIds(
            [exact, originalExact, prefix, reversed],
            await FindIdsAsync(engine, "dark knight"));
        Assert.Empty(await FindIdsAsync(engine, "\"dark knight\" \"missing phrase\""));
        Assert.Empty(await FindIdsAsync(engine, "\"unclosed phrase"));
    }

    [Fact]
    public async Task Search_HonoursTimeoutBudget()
    {
        var engine = ReadyEngine();
        engine.Index(CreateItem(Id("timeout"), "Dark Knight"));
        engine.SearchTimeout = TimeSpan.Zero;

        await Assert.ThrowsAsync<TimeoutException>(
            async () => await engine.SearchAsync(
                new SearchProviderQuery { SearchTerm = "dark" },
                CancellationToken.None));
    }

    [Fact]
    public async Task Index_UpdateRemovesAdditionalMetadataPostings()
    {
        var engine = ReadyEngine();
        var itemId = Id("additional-update");

        engine.Index(CreateItem(
            itemId,
            "Original Movie",
            writers: ["Old Writer"],
            officialRating: "R",
            runtime: 90,
            albums: ["Old Album"]));

        Assert.Equal([itemId], await FindIdsAsync(engine, "writer:\"old writer\""));
        Assert.Equal([itemId], await FindIdsAsync(engine, "officialrating:r"));
        Assert.Equal([itemId], await FindIdsAsync(engine, "runtime:90"));
        Assert.Equal([itemId], await FindIdsAsync(engine, "album:\"old album\""));

        engine.Index(CreateItem(
            itemId,
            "Updated Movie",
            writers: ["New Writer"],
            officialRating: "PG",
            runtime: 120,
            albums: ["New Album"]));

        Assert.Empty(await FindIdsAsync(engine, "writer:\"old writer\""));
        Assert.Empty(await FindIdsAsync(engine, "officialrating:r"));
        Assert.Empty(await FindIdsAsync(engine, "runtime:90"));
        Assert.Empty(await FindIdsAsync(engine, "album:\"old album\""));
        Assert.Equal([itemId], await FindIdsAsync(engine, "writer:\"new writer\""));
        Assert.Equal([itemId], await FindIdsAsync(engine, "officialrating:pg"));
        Assert.Equal([itemId], await FindIdsAsync(engine, "runtime:120"));
        Assert.Equal([itemId], await FindIdsAsync(engine, "album:\"new album\""));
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
        int? year = null,
        float? rating = null,
        int? runtime = null,
        string? originalTitle = null,
        IReadOnlyList<string>? writers = null,
        IReadOnlyList<string>? producers = null,
        IReadOnlyList<string>? composers = null,
        string? officialRating = null,
        IReadOnlyList<string>? albums = null,
        IReadOnlyList<string>? artists = null,
        IReadOnlyList<string>? tracks = null,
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
            ProductionYear = year,
            OriginalTitle = originalTitle,
            Writers = writers ?? [],
            Producers = producers ?? [],
            Composers = composers ?? [],
            OfficialRating = officialRating,
            RuntimeMinutes = runtime,
            Albums = albums ?? [],
            Artists = artists ?? [],
            Tracks = tracks ?? [],
            CommunityRating = rating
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

    private static void AssertSameIds(IEnumerable<Guid> expected, IEnumerable<Guid> actual)
    {
        Assert.Equal(expected.Order(), actual.Order());
    }
}
