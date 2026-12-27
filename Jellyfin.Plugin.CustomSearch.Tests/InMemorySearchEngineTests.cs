using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.CustomSearch.Search;
using MediaBrowser.Controller.Library;

namespace Jellyfin.Plugin.CustomSearch.Tests;

public class InMemorySearchEngineTests
{
    [Fact]
    public async Task Search_MatchesWordPrefixesInAnyOrder_CaseAndAccentInsensitive()
    {
        var engine = ReadyEngine();
        var darkKnight = Id("dark-knight");
        var amelie = Id("amelie");
        var spiderMan = Id("spider-man");

        engine.Index(CreateItem(darkKnight, "The Dark Knight (2008)"));
        engine.Index(CreateItem(amelie, "Amélie"));
        engine.Index(CreateItem(spiderMan, "Spider-Man: Across the Spider-Verse"));

        Assert.Contains(darkKnight, await FindIdsAsync(engine, "knight dark"));
        Assert.Contains(darkKnight, await FindIdsAsync(engine, "DARK KNIGH"));
        Assert.Contains(darkKnight, await FindIdsAsync(engine, "2008 dark"));
        Assert.Contains(darkKnight, await FindIdsAsync(engine, "the KNIGHT"));
        Assert.Contains(amelie, await FindIdsAsync(engine, "amelie"));
        Assert.Contains(amelie, await FindIdsAsync(engine, "AMÉLIE"));
        Assert.Contains(amelie, await FindIdsAsync(engine, "amé"));
        Assert.Contains(spiderMan, await FindIdsAsync(engine, "man spider"));

        Assert.Empty(await FindIdsAsync(engine, "night"));
        Assert.Empty(await FindIdsAsync(engine, "dark missing"));
        Assert.Empty(await FindIdsAsync(engine, "dark knighx"));
        Assert.Empty(await FindIdsAsync(engine, "   "));
    }

    [Fact]
    public async Task Search_RanksExactThenPrefixThenGeneralMatches()
    {
        var engine = ReadyEngine();
        var exact = Id("exact");
        var prefix = Id("prefix");
        var general = Id("general");

        engine.Index(CreateItem(general, "The Dark Knight"));
        engine.Index(CreateItem(prefix, "Dark Knight Rises"));
        engine.Index(CreateItem(exact, "Dark Knight"));

        var hits = await engine.SearchAsync(Query("dark knight"), CancellationToken.None);

        Assert.Equal([exact, prefix, general], hits.Select(hit => hit.ItemId));
        Assert.True(hits[0].Score > hits[1].Score);
        Assert.True(hits[1].Score > hits[2].Score);
    }

    [Fact]
    public async Task Search_FiltersByTypeAndMediaType()
    {
        var engine = ReadyEngine();
        var movie = Id("movie");
        var series = Id("series");
        var audio = Id("audio");

        engine.Index(CreateItem(movie, "Dark Knight Movie", BaseItemKind.Movie, MediaType.Video));
        engine.Index(CreateItem(series, "Dark Knight Series", BaseItemKind.Series, MediaType.Video));
        engine.Index(CreateItem(audio, "Dark Knight Audio", BaseItemKind.Audio, MediaType.Audio));

        Assert.Equal(
            [movie],
            await FindIdsAsync(engine, Query("dark knight", include: [BaseItemKind.Movie])));
        AssertSameIds(
            [series, audio],
            await FindIdsAsync(engine, Query("dark knight", exclude: [BaseItemKind.Movie])));
        Assert.Equal(
            [series],
            await FindIdsAsync(engine, Query(
                "dark knight",
                include: [BaseItemKind.Series],
                exclude: [BaseItemKind.Series])));
        Assert.Equal(
            [audio],
            await FindIdsAsync(engine, Query("dark knight", media: [MediaType.Audio])));
        Assert.Empty(await FindIdsAsync(engine, Query(
            "dark knight",
            include: [BaseItemKind.Movie],
            media: [MediaType.Audio])));
        Assert.Equal(
            [series],
            await FindIdsAsync(engine, Query(
                "dark knight",
                include: [BaseItemKind.Series],
                media: [MediaType.Video])));
    }

    [Fact]
    public async Task Search_NeverReturnsEpisodes()
    {
        var engine = ReadyEngine();
        var movie = Id("movie");
        var episode = Id("episode");

        engine.Index(CreateItem(movie, "Dark Knight Movie", BaseItemKind.Movie, MediaType.Video));
        engine.Index(CreateItem(episode, "Dark Knight Episode", BaseItemKind.Episode, MediaType.Video));

        Assert.Equal(
            [movie],
            await FindIdsAsync(engine, "dark knight"));
        Assert.Empty(await FindIdsAsync(engine, Query(
            "dark knight",
            include: [BaseItemKind.Episode])));
    }

    [Fact]
    public async Task Search_FiltersByParentSubtree()
    {
        var engine = ReadyEngine();
        var libraryA = Id("library-a");
        var season = Id("season");
        var libraryB = Id("library-b");
        var movie = Id("movie");
        var series = Id("series");
        var otherMovie = Id("other-movie");
        var person = Id("person");

        engine.Index(CreateItem(movie, "Dark Knight Movie", ancestors: [libraryA]));
        engine.Index(CreateItem(series, "Dark Knight Series", BaseItemKind.Series, ancestors: [season, libraryA]));
        engine.Index(CreateItem(otherMovie, "Dark Knight Other", ancestors: [libraryB]));
        engine.Index(CreateItem(person, "Dark Knight Person", BaseItemKind.Person, MediaType.Unknown));

        AssertSameIds(
            [movie, series],
            await FindIdsAsync(engine, Query("dark knight", parent: libraryA)));
        Assert.Equal(
            [series],
            await FindIdsAsync(engine, Query("dark knight", parent: season)));
        Assert.Equal(
            [otherMovie],
            await FindIdsAsync(engine, Query("dark knight", parent: libraryB)));
        Assert.Equal(
            4,
            (await FindIdsAsync(engine, Query("dark knight", parent: Guid.Empty))).Count);
    }

    [Fact]
    public async Task Search_ReturnsNothingBeforeEngineIsReady()
    {
        var engine = new InMemorySearchEngine();
        engine.Index(CreateItem(Id("dark-knight"), "The Dark Knight"));

        Assert.False(engine.IsReady);
        Assert.Empty(await engine.SearchAsync(Query("dark knight"), CancellationToken.None));

        engine.MarkReady();

        Assert.True(engine.IsReady);
        Assert.Single(await engine.SearchAsync(Query("dark knight"), CancellationToken.None));
    }

    [Fact]
    public async Task Search_HonoursCancellation()
    {
        var engine = ReadyEngine();
        engine.Index(CreateItem(Id("dark-knight"), "The Dark Knight"));
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => engine.SearchAsync(Query("dark knight"), cts.Token));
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
        params Guid[] ancestors)
    {
        return new SearchIndexItem
        {
            ItemId = itemId,
            Name = name,
            ItemType = itemType,
            MediaType = mediaType,
            AncestorIds = new HashSet<Guid>(ancestors)
        };
    }

    private static SearchProviderQuery Query(
        string term,
        BaseItemKind[]? include = null,
        BaseItemKind[]? exclude = null,
        MediaType[]? media = null,
        Guid? parent = null)
    {
        return new SearchProviderQuery
        {
            SearchTerm = term,
            IncludeItemTypes = include ?? [],
            ExcludeItemTypes = exclude ?? [],
            MediaTypes = media ?? [],
            ParentId = parent
        };
    }

    private static async Task<IReadOnlyList<Guid>> FindIdsAsync(
        InMemorySearchEngine engine,
        string term)
    {
        return await FindIdsAsync(engine, Query(term));
    }

    private static async Task<IReadOnlyList<Guid>> FindIdsAsync(
        InMemorySearchEngine engine,
        SearchProviderQuery query)
    {
        var hits = await engine.SearchAsync(query, CancellationToken.None);
        return hits.Select(hit => hit.ItemId).ToArray();
    }

    private static void AssertSameIds(IEnumerable<Guid> expected, IEnumerable<Guid> actual)
    {
        Assert.Equal(expected.Order(), actual.Order());
    }
}
