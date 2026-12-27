using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.CustomSearch.Search;
using MediaBrowser.Controller.Library;

namespace Jellyfin.Plugin.CustomSearch.Tests;

public class SearchCriteriaTests
{
    [Fact]
    public async Task Search_FiltersByGenreLists()
    {
        var engine = ReadyEngine();
        var actionComedy = Id("action-comedy");
        var comedy = Id("comedy");
        var drama = Id("drama");
        var scienceFiction = Id("science-fiction");

        engine.Index(CreateItem(actionComedy, "Action Comedy", genres: ["Action", "Comedy"]));
        engine.Index(CreateItem(comedy, "Only Comedy", genres: ["Comedy"]));
        engine.Index(CreateItem(drama, "Only Drama", genres: ["Drama"]));
        engine.Index(CreateItem(scienceFiction, "Space Movie", genres: ["Science Fiction"]));

        AssertSameIds(
            [actionComedy],
            await FindIdsAsync(engine, "genre:action"));
        Assert.Equal(
            [actionComedy],
            await FindIdsAsync(engine, "genre:action,comedy"));
        Assert.Equal(
            [actionComedy],
            await FindIdsAsync(engine, "GENRE: comedy , ACTION"));
        AssertSameIds(
            [actionComedy, comedy],
            await FindIdsAsync(engine, "genre:comedy"));
        Assert.Equal(
            [scienceFiction],
            await FindIdsAsync(engine, "genres:\"science fiction\""));
        Assert.Empty(await FindIdsAsync(engine, "genre:horror"));
    }

    [Fact]
    public async Task Search_FiltersByTagsIncludingMultiWordValues()
    {
        var engine = ReadyEngine();
        var allTags = Id("all-tags");
        var mission = Id("mission");
        var secretAgent = Id("secret-agent");
        var paris = Id("paris");
        var amelie = Id("amelie");
        var other = Id("other");

        engine.Index(CreateItem(allTags, "All Tags Movie", tags: ["Mission", "Secret Agent", "Paris"]));
        engine.Index(CreateItem(mission, "Mission Movie", tags: ["Mission"]));
        engine.Index(CreateItem(secretAgent, "Agent Movie", tags: ["Secret Agent"]));
        engine.Index(CreateItem(paris, "Paris Movie", tags: ["Paris"]));
        engine.Index(CreateItem(amelie, "Amelie Movie", tags: ["Amélie"]));
        engine.Index(CreateItem(other, "Other Movie", tags: ["Romance"]));

        Assert.Equal(
            [allTags],
            await FindIdsAsync(engine, "tag:mission,secret agent,paris"));
        AssertSameIds(
            [allTags, mission],
            await FindIdsAsync(engine, "tag:mission"));
        AssertSameIds(
            [allTags, secretAgent],
            await FindIdsAsync(engine, "tag:\"secret agent\""));
        Assert.Equal(
            [amelie],
            await FindIdsAsync(engine, "tags:amelie"));
        Assert.Empty(await FindIdsAsync(engine, "tag:unknown"));
    }

    [Fact]
    public async Task Search_FiltersByYearDecadeRangeAndExactYear()
    {
        var engine = ReadyEngine();
        var year1964 = Id("y1964");
        var year1965 = Id("y1965");
        var year1969 = Id("y1969");
        var year1970 = Id("y1970");
        var year1990 = Id("y1990");
        var year1999 = Id("y1999");
        var year2000 = Id("y2000");
        var noYear = Id("no-year");

        engine.Index(CreateItem(year1964, "Movie 1964", year: 1964));
        engine.Index(CreateItem(year1965, "Movie 1965", year: 1965));
        engine.Index(CreateItem(year1969, "Movie 1969", year: 1969));
        engine.Index(CreateItem(year1970, "Movie 1970", year: 1970));
        engine.Index(CreateItem(year1990, "Movie 1990", year: 1990));
        engine.Index(CreateItem(year1999, "Movie 1999", year: 1999));
        engine.Index(CreateItem(year2000, "Movie 2000", year: 2000));
        engine.Index(CreateItem(noYear, "Movie Without Year"));

        AssertSameIds(
            [year1965, year1969],
            await FindIdsAsync(engine, "year:1965-1969"));
        AssertSameIds(
            [year1990, year1999],
            await FindIdsAsync(engine, "year:90s"));
        Assert.Equal(
            [year1965],
            await FindIdsAsync(engine, "year:1965"));
        AssertSameIds(
            [year1990, year1999],
            await FindIdsAsync(engine, "year:1990s"));
        AssertSameIds(
            [year2000],
            await FindIdsAsync(engine, "year:2000-2005"));
        AssertSameIds(
            [year1965, year1969],
            await FindIdsAsync(engine, "year:1969-1965"));
        Assert.Empty(await FindIdsAsync(engine, "year:not-a-year"));
        Assert.Empty(await FindIdsAsync(engine, "year:"));
    }

    [Fact]
    public async Task Search_CombinesCriteriaAndValuesWithAnd()
    {
        var engine = ReadyEngine();
        var match = Id("match");
        var secondMatch = Id("second-match");
        var wrongGenre = Id("wrong-genre");
        var wrongTag = Id("wrong-tag");
        var wrongYear = Id("wrong-year");

        engine.Index(CreateItem(
            match,
            "Match",
            genres: ["Action", "Comedy"],
            tags: ["Mission", "Secret Agent", "Paris"],
            year: 1995));
        engine.Index(CreateItem(
            secondMatch,
            "Second Match",
            genres: ["Action", "Comedy"],
            tags: ["Mission", "Secret Agent", "Paris"],
            year: 1990));
        engine.Index(CreateItem(
            wrongGenre,
            "Wrong Genre",
            genres: ["Action"],
            tags: ["Mission", "Secret Agent", "Paris"],
            year: 1995));
        engine.Index(CreateItem(
            wrongTag,
            "Wrong Tag",
            genres: ["Action", "Comedy"],
            tags: ["Mission", "Paris"],
            year: 1995));
        engine.Index(CreateItem(
            wrongYear,
            "Wrong Year",
            genres: ["Action", "Comedy"],
            tags: ["Mission", "Secret Agent", "Paris"],
            year: 2001));

        AssertSameIds(
            [match, secondMatch],
            await FindIdsAsync(engine, "genre:action,comedy tag:mission,secret agent,paris year:90s"));
        AssertSameIds(
            [match, secondMatch, wrongTag],
            await FindIdsAsync(engine, "genre:action,comedy year:90s"));
    }

    [Fact]
    public async Task Search_RepeatedCriteriaMustAllMatch()
    {
        var engine = ReadyEngine();
        var both = Id("both");
        var actionOnly = Id("action-only");

        engine.Index(CreateItem(both, "Both", genres: ["Action", "Comedy"]));
        engine.Index(CreateItem(actionOnly, "Action Only", genres: ["Action"]));

        Assert.Equal(
            [both],
            await FindIdsAsync(engine, "genre:action genre:comedy"));
    }

    [Fact]
    public async Task Search_CombinesTitleWordsWithCriteria()
    {
        var engine = ReadyEngine();
        var darkAction = Id("dark-action");
        var darkDrama = Id("dark-drama");

        engine.Index(CreateItem(darkAction, "The Dark Knight", genres: ["Action"], year: 2008));
        engine.Index(CreateItem(darkDrama, "The Dark Knight Returns", genres: ["Drama"], year: 2008));

        Assert.Equal(
            [darkAction],
            await FindIdsAsync(engine, "knight dark genre:action year:2000-2010"));
        Assert.Empty(await FindIdsAsync(engine, "knight genre:horror"));
    }

    [Fact]
    public async Task Provider_SupportsCriteriaOnlySearch()
    {
        var engine = ReadyEngine();
        var itemId = Id("action");
        engine.Index(CreateItem(itemId, "Action Movie", genres: ["Action"], year: 1995));
        var provider = new CustomSearchProvider(engine);
        var query = new SearchProviderQuery { SearchTerm = "genre:action year:90s" };

        Assert.True(provider.CanSearch(query));

        ISearchProvider baseProvider = provider;
        var results = await baseProvider.SearchAsync(query, CancellationToken.None);

        Assert.Single(results);
        Assert.Equal(itemId, results[0].ItemId);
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
        IReadOnlyList<string>? tags = null,
        int? year = null)
    {
        return new SearchIndexItem
        {
            ItemId = itemId,
            Name = name,
            ItemType = BaseItemKind.Movie,
            MediaType = MediaType.Video,
            Genres = genres ?? [],
            Tags = tags ?? [],
            ProductionYear = year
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
