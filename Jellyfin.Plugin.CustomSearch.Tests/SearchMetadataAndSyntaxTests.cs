using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.CustomSearch.Search;
using MediaBrowser.Controller.Library;

namespace Jellyfin.Plugin.CustomSearch.Tests;

public class SearchMetadataAndSyntaxTests
{
    [Fact]
    public async Task Search_SupportsYearComparisonsAndMultipleYears()
    {
        var engine = ReadyEngine();
        var year1964 = Id("1964");
        var year1969 = Id("1969");
        var year1970 = Id("1970");
        var year1999 = Id("1999");
        var year2000 = Id("2000");
        var year2005 = Id("2005");
        var noYear = Id("no-year");

        engine.Index(CreateItem(year1964, "Movie 1964", year: 1964));
        engine.Index(CreateItem(year1969, "Movie 1969", year: 1969));
        engine.Index(CreateItem(year1970, "Movie 1970", year: 1970));
        engine.Index(CreateItem(year1999, "Movie 1999", year: 1999));
        engine.Index(CreateItem(year2000, "Movie 2000", year: 2000));
        engine.Index(CreateItem(year2005, "Movie 2005", year: 2005));
        engine.Index(CreateItem(noYear, "Movie Without Year"));

        AssertSameIds([year1964, year1969], await FindIdsAsync(engine, "year:<1970"));
        AssertSameIds([year1964, year1969], await FindIdsAsync(engine, "year:<=1969"));
        AssertSameIds([year1969, year1970], await FindIdsAsync(engine, "year:1969 - 1970"));
        AssertSameIds([year1970, year1999, year2000, year2005], await FindIdsAsync(engine, "year:>=1970"));
        AssertSameIds([year1964, year1969, year1970, year1999], await FindIdsAsync(engine, "year:<2000"));
        AssertSameIds([year2000, year2005], await FindIdsAsync(engine, "year:>=2000"));
        AssertSameIds([year1999, year2005], await FindIdsAsync(engine, "year:1999,2005"));
        AssertSameIds(
            [year1964, year1969, year1970, year2000, year2005, noYear],
            await FindIdsAsync(engine, "-year:90s"));
    }

    [Fact]
    public async Task Search_FiltersByTypeCriterion()
    {
        var engine = ReadyEngine();
        var movie = Id("type-movie");
        var series = Id("type-series");
        var audio = Id("type-audio");

        engine.Index(CreateItem(movie, "Action Movie", genres: ["Action"]));
        engine.Index(CreateItem(
            series,
            "Action Series",
            itemType: BaseItemKind.Series,
            genres: ["Action"]));
        engine.Index(CreateItem(
            audio,
            "Action Audio",
            itemType: BaseItemKind.Audio,
            mediaType: MediaType.Audio,
            genres: ["Action"]));

        Assert.Equal([movie], await FindIdsAsync(engine, "type:movie"));
        Assert.Equal([movie], await FindIdsAsync(engine, "type:movies"));
        Assert.Equal([series], await FindIdsAsync(engine, "type:series"));
        Assert.Equal([series], await FindIdsAsync(engine, "type:show"));
        AssertSameIds([movie, series], await FindIdsAsync(engine, "type:movie,series"));
        Assert.Equal([movie], await FindIdsAsync(engine, "type:movie genre:action"));
        AssertSameIds([movie, audio], await FindIdsAsync(engine, "-type:series"));
        Assert.Empty(await FindIdsAsync(engine, "type:episode"));
        Assert.Empty(await FindIdsAsync(engine, "type:unknown"));
    }

    [Fact]
    public async Task Search_SupportsFreeTextNegation()
    {
        var engine = ReadyEngine();
        var darkKnight = Id("neg-dark-knight");
        var darkKnightRises = Id("neg-dark-knight-rises");
        var darkComedy = Id("neg-dark-comedy");

        engine.Index(CreateItem(darkKnight, "The Dark Knight", genres: ["Action"]));
        engine.Index(CreateItem(darkKnightRises, "The Dark Knight Rises", genres: ["Action"]));
        engine.Index(CreateItem(darkComedy, "Dark Comedy", genres: ["Comedy"]));

        AssertSameIds(
            [darkKnight, darkComedy],
            await FindIdsAsync(engine, "dark -rises"));
        Assert.Equal(
            [darkComedy],
            await FindIdsAsync(engine, "-\"dark knight\""));
        Assert.Equal(
            [darkKnight],
            await FindIdsAsync(engine, "genre:action -rises"));
        Assert.Equal(
            [darkComedy],
            await FindIdsAsync(engine, "-knight"));
        Assert.Equal(
            [darkKnight],
            await FindIdsAsync(engine, "genre:action -\"knight rises\""));
    }

    [Fact]
    public async Task Search_SupportsGenreTagPrefixesAndAliases()
    {
        var engine = ReadyEngine();
        var sciFi = Id("prefix-scifi");
        var secretAgent = Id("prefix-secret-agent");
        var actionComedy = Id("prefix-action-comedy");

        engine.Index(CreateItem(
            sciFi,
            "Space Movie",
            genres: ["Science Fiction"]));
        engine.Index(CreateItem(
            secretAgent,
            "Agent Movie",
            tags: ["Secret Agent"]));
        engine.Index(CreateItem(
            actionComedy,
            "Funny Action Movie",
            genres: ["Action", "Comedy"],
            tags: ["Spy Thriller"]));

        Assert.Equal([sciFi], await FindIdsAsync(engine, "genre:scifi"));
        Assert.Equal([sciFi], await FindIdsAsync(engine, "genre:sci-fi"));
        Assert.Equal([sciFi], await FindIdsAsync(engine, "genre:sci"));
        Assert.Equal([secretAgent], await FindIdsAsync(engine, "tag:agent"));
        Assert.Equal([secretAgent], await FindIdsAsync(engine, "tag:sec ag"));
        Assert.Equal([actionComedy], await FindIdsAsync(engine, "genre:act,com"));
        AssertSameIds(
            [sciFi, actionComedy],
            await FindIdsAsync(engine, "-tag:agent"));
        AssertSameIds(
            [secretAgent, actionComedy],
            await FindIdsAsync(engine, "-genre:science"));
    }

    [Fact]
    public async Task Search_SupportsNegatedCriteria()
    {
        var engine = ReadyEngine();
        var actionHorror = Id("action-horror");
        var actionComedy = Id("action-comedy");
        var dramaComedy = Id("drama-comedy");

        engine.Index(CreateItem(
            actionHorror,
            "Action Horror",
            genres: ["Action", "Horror"],
            tags: ["Christmas"]));
        engine.Index(CreateItem(
            actionComedy,
            "Action Comedy",
            genres: ["Action", "Comedy"],
            tags: ["Mission"]));
        engine.Index(CreateItem(
            dramaComedy,
            "Drama Comedy",
            genres: ["Drama", "Comedy"],
            tags: ["Mission"]));

        Assert.Equal(
            [actionComedy],
            await FindIdsAsync(engine, "genre:action -genre:horror"));
        Assert.Equal(
            [actionComedy],
            await FindIdsAsync(engine, "-genre:horror,drama"));
        Assert.Equal(
            [actionComedy],
            await FindIdsAsync(engine, "genre:action -tag:christmas"));
        AssertSameIds(
            [actionComedy, dramaComedy],
            await FindIdsAsync(engine, "-genre:horror"));
    }

    [Fact]
    public async Task Search_SupportsQuotedValuesAndTitleWordsAfterCriteria()
    {
        var engine = ReadyEngine();
        var darkKnight = Id("dark-knight");
        var darkKnightRises = Id("dark-knight-rises");
        var darkComedy = Id("dark-comedy");

        engine.Index(CreateItem(
            darkKnight,
            "The Dark Knight",
            genres: ["Action"],
            tags: ["Secret Agent"],
            year: 2008));
        engine.Index(CreateItem(
            darkKnightRises,
            "The Dark Knight Rises",
            genres: ["Action"],
            tags: ["Secret Agent"],
            year: 2012));
        engine.Index(CreateItem(
            darkComedy,
            "Dark Comedy",
            genres: ["Comedy"],
            tags: ["Secret Agent"],
            year: 2008));

        AssertSameIds(
            [darkKnight, darkKnightRises],
            await FindIdsAsync(engine, "genre:action dark knight"));
        AssertSameIds(
            [darkKnight, darkKnightRises],
            await FindIdsAsync(engine, "tag:\"secret agent\" dark knight"));
        AssertSameIds(
            [darkKnight, darkKnightRises],
            await FindIdsAsync(engine, "tag:secret\\ agent dark knight"));
        Assert.Empty(await FindIdsAsync(engine, "genre:action,comedy dark knight"));
    }

    [Fact]
    public async Task Search_MatchesMetadataCriteriaAndPlainText()
    {
        var engine = ReadyEngine();
        var matrix = Id("matrix");
        var inception = Id("inception");
        var oppenheimer = Id("oppenheimer");

        engine.Index(CreateItem(
            matrix,
            "Matrix",
            genres: ["Action"],
            originalTitle: "The Matrix",
            actors: ["Keanu Reeves"],
            directors: ["Lana Wachowski"],
            studios: ["Warner Bros"],
            rating: 8.7f));
        engine.Index(CreateItem(
            inception,
            "Inception",
            genres: ["Action"],
            actors: ["Leonardo DiCaprio"],
            directors: ["Christopher Nolan"],
            studios: ["Legendary"],
            rating: 8.8f));
        engine.Index(CreateItem(
            oppenheimer,
            "Oppenheimer",
            genres: ["Drama"],
            actors: ["Cillian Murphy"],
            directors: ["Christopher Nolan"],
            studios: ["Universal"],
            rating: 8.3f));

        Assert.Equal([matrix], await FindIdsAsync(engine, "the matrix"));
        Assert.Equal([matrix], await FindIdsAsync(engine, "reeves"));
        AssertSameIds([inception, oppenheimer], await FindIdsAsync(engine, "nolan"));
        Assert.Equal([matrix], await FindIdsAsync(engine, "warner"));
        Assert.Equal([matrix], await FindIdsAsync(engine, "actor:\"keanu reeves\""));
        AssertSameIds([inception, oppenheimer], await FindIdsAsync(engine, "director:nolan"));
        Assert.Equal([matrix], await FindIdsAsync(engine, "studio:warner"));
        Assert.Equal([matrix], await FindIdsAsync(engine, "studio:\"warner bros\""));
        Assert.Equal([matrix], await FindIdsAsync(engine, "-genre:drama actor:reeves"));
    }

    [Fact]
    public async Task Search_RanksCriteriaOnlyResultsByCommunityRating()
    {
        var engine = ReadyEngine();
        var high = Id("high");
        var medium = Id("medium");
        var unrated = Id("unrated");

        engine.Index(CreateItem(high, "High Rated", genres: ["Action"], rating: 9.1f));
        engine.Index(CreateItem(medium, "Medium Rated", genres: ["Action"], rating: 7.2f));
        engine.Index(CreateItem(unrated, "Unrated", genres: ["Action"]));

        var hits = await engine.SearchAsync(
            new SearchProviderQuery { SearchTerm = "genre:action" },
            CancellationToken.None);

        Assert.Equal([high, medium, unrated], hits.Select(hit => hit.ItemId));
        Assert.Equal(9.1f, hits[0].Score);
        Assert.Equal(7.2f, hits[1].Score);
        Assert.Equal(0f, hits[2].Score);
    }

    [Fact]
    public async Task Search_RanksCriteriaOnlyResultsByUserRatingWithCriticFallback()
    {
        var engine = ReadyEngine();
        var high = Id("user-high");
        var userRated = Id("user-rated");
        var unrated = Id("no-rating");

        engine.Index(CreateItem(
            high,
            "High Critic Rated",
            genres: ["Action"],
            criticRating: 96f));
        engine.Index(CreateItem(
            userRated,
            "User Rated",
            genres: ["Action"],
            rating: 8.1f,
            criticRating: 25f));
        engine.Index(CreateItem(unrated, "Unrated", genres: ["Action"]));

        var hits = await engine.SearchAsync(
            new SearchProviderQuery { SearchTerm = "genre:action" },
            CancellationToken.None);

        Assert.Equal([high, userRated, unrated], hits.Select(hit => hit.ItemId));
        Assert.Equal(9.6f, hits[0].Score);
        Assert.Equal(8.1f, hits[1].Score);
        Assert.Equal(0f, hits[2].Score);
    }

    [Fact]
    public async Task Search_FiltersByRatingComparisonsRangesAndNegation()
    {
        var engine = ReadyEngine();
        var high = Id("rating-high");
        var medium = Id("rating-medium");
        var low = Id("rating-low");
        var exact = Id("rating-exact");
        var criticHigh = Id("rating-critic-high");
        var unrated = Id("rating-unrated");

        engine.Index(CreateItem(high, "High", genres: ["Action"], rating: 9.1f));
        engine.Index(CreateItem(medium, "Medium", genres: ["Action"], rating: 8f));
        engine.Index(CreateItem(low, "Low", genres: ["Action"], rating: 7.2f));
        engine.Index(CreateItem(exact, "Exact", genres: ["Action"], rating: 5f));
        engine.Index(CreateItem(criticHigh, "Critic High", genres: ["Action"], criticRating: 96f));
        engine.Index(CreateItem(unrated, "Unrated", genres: ["Action"]));

        Assert.Equal([exact], await FindIdsAsync(engine, "rating:5"));
        AssertSameIds(
            [high, medium, criticHigh],
            await FindIdsAsync(engine, "genre:action rating:>=8"));
        AssertSameIds(
            [high, criticHigh],
            await FindIdsAsync(engine, "rating:>8"));
        AssertSameIds(
            [low, exact],
            await FindIdsAsync(engine, "rating:<8"));
        AssertSameIds(
            [medium, low, exact],
            await FindIdsAsync(engine, "rating:<=8"));
        AssertSameIds(
            [medium, low],
            await FindIdsAsync(engine, "rating:7-8"));
        AssertSameIds(
            [low, exact, unrated],
            await FindIdsAsync(engine, "-rating:>=8"));
        AssertSameIds(
            [high, criticHigh, exact],
            await FindIdsAsync(engine, "rating:>=9,5"));
        Assert.Empty(await FindIdsAsync(engine, "rating:not-a-number"));
        Assert.Empty(await FindIdsAsync(engine, "rating:11"));
    }

    [Fact]
    public async Task Search_SortRandomReturnsSameMatchesInRandomOrder()
    {
        var engine = ReadyEngine();
        var expected = new List<Guid>();
        for (var index = 0; index < 12; index++)
        {
            var itemId = Id($"random-{index:D2}");
            expected.Add(itemId);
            engine.Index(CreateItem(
                itemId,
                $"Random Movie {index:D2}",
                genres: ["Action"],
                rating: 5f + (index * 0.1f)));
        }

        var baseline = await FindIdsAsync(engine, "genre:action");
        var observedDifferentOrder = false;

        for (var attempt = 0; attempt < 5; attempt++)
        {
            var hits = await engine.SearchAsync(
                new SearchProviderQuery { SearchTerm = "genre:action sort:random" },
                CancellationToken.None);

            AssertSameIds(baseline, hits.Select(hit => hit.ItemId));
            Assert.True(hits.Zip(hits.Skip(1), (left, right) => left.Score > right.Score).All(value => value));
            if (!hits.Select(hit => hit.ItemId).SequenceEqual(baseline))
            {
                observedDifferentOrder = true;
            }
        }

        Assert.True(observedDifferentOrder);

        var limited = await FindIdsAsync(engine, "genre:action sort:random", limit: 3);
        Assert.Equal(3, limited.Count);
        Assert.Equal(3, limited.Distinct().Count());
        Assert.All(limited, itemId => Assert.Contains(itemId, expected));

        Assert.Empty(await FindIdsAsync(engine, "genre:action sort:bogus"));
        AssertSameIds(
            baseline,
            await FindIdsAsync(engine, "random movie sort:random"));
    }

    [Fact]
    public async Task Index_UpdateRemovesOldMetadataPostings()
    {
        var engine = ReadyEngine();
        var itemId = Id("metadata-item");

        engine.Index(CreateItem(
            itemId,
            "Original Name",
            genres: ["Action"],
            originalTitle: "Old Original",
            actors: ["Old Actor"],
            directors: ["Old Director"],
            studios: ["Old Studio"],
            rating: 5f));

        Assert.Equal([itemId], await FindIdsAsync(engine, "actor:\"old actor\""));

        engine.Index(CreateItem(
            itemId,
            "New Name",
            genres: ["Drama"],
            originalTitle: "New Original",
            actors: ["New Actor"],
            directors: ["New Director"],
            studios: ["New Studio"],
            rating: 8f));

        Assert.Empty(await FindIdsAsync(engine, "old original"));
        Assert.Empty(await FindIdsAsync(engine, "actor:\"old actor\""));
        Assert.Empty(await FindIdsAsync(engine, "director:\"old director\""));
        Assert.Empty(await FindIdsAsync(engine, "studio:\"old studio\""));
        Assert.Equal([itemId], await FindIdsAsync(engine, "new original"));
        Assert.Equal([itemId], await FindIdsAsync(engine, "actor:\"new actor\""));
        Assert.Equal([itemId], await FindIdsAsync(engine, "director:\"new director\""));
        Assert.Equal([itemId], await FindIdsAsync(engine, "studio:\"new studio\""));
    }

    [Fact]
    public void Statistics_ReportIndexAndPostingCounts()
    {
        var engine = ReadyEngine();
        engine.Index(CreateItem(
            Id("stats-1"),
            "First Movie",
            genres: ["Action"],
            tags: ["Mission"],
            actors: ["Keanu Reeves"],
            directors: ["Lana Wachowski"],
            studios: ["Warner Bros"],
            year: 1999));
        engine.Index(CreateItem(
            Id("stats-2"),
            "Second Movie",
            genres: ["Comedy"],
            year: 2000));

        var stats = engine.GetStatistics();

        Assert.Equal(2, stats.ItemCount);
        Assert.True(stats.WordPrefixCount > 0);
        Assert.Equal(2, stats.GenreCount);
        Assert.Equal(1, stats.TagCount);
        Assert.True(stats.ActorCount >= 2);
        Assert.True(stats.DirectorCount >= 2);
        Assert.True(stats.StudioCount >= 2);
        Assert.Equal(2, stats.YearCount);
        Assert.True(stats.PostingEntryCount > 0);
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
        int? year = null,
        string? originalTitle = null,
        IReadOnlyList<string>? actors = null,
        IReadOnlyList<string>? directors = null,
        IReadOnlyList<string>? studios = null,
        float? rating = null,
        float? criticRating = null,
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
            Tags = tags ?? [],
            ProductionYear = year,
            OriginalTitle = originalTitle,
            Actors = actors ?? [],
            Directors = directors ?? [],
            Studios = studios ?? [],
            CommunityRating = rating,
            CriticRating = criticRating
        };
    }

    private static async Task<IReadOnlyList<Guid>> FindIdsAsync(
        InMemorySearchEngine engine,
        string term,
        int? limit = null)
    {
        var hits = await engine.SearchAsync(
            new SearchProviderQuery
            {
                SearchTerm = term,
                Limit = limit
            },
            CancellationToken.None);
        return hits.Select(hit => hit.ItemId).ToArray();
    }

    private static void AssertSameIds(IEnumerable<Guid> expected, IEnumerable<Guid> actual)
    {
        Assert.Equal(expected.Order(), actual.Order());
    }
}
