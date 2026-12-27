using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.CustomSearch.Search;
using MediaBrowser.Controller.Library;

namespace Jellyfin.Plugin.CustomSearch.Tests;

public class SearchIndexScalingTests
{
    [Fact]
    public async Task Index_UpdateRemovesOldPostings()
    {
        var engine = ReadyEngine();
        var itemId = Id("item");

        engine.Index(CreateItem(
            itemId,
            "Old Dark",
            genres: ["Action"],
            tags: ["Mission"],
            year: 1995));

        Assert.Single(await FindIdsAsync(engine, "old"));
        Assert.Single(await FindIdsAsync(engine, "genre:action tag:mission year:90s"));

        engine.Index(CreateItem(
            itemId,
            "New Light",
            genres: ["Drama"],
            tags: ["Paris"],
            year: 2005));

        Assert.Empty(await FindIdsAsync(engine, "old"));
        Assert.Empty(await FindIdsAsync(engine, "dark"));
        Assert.Empty(await FindIdsAsync(engine, "genre:action"));
        Assert.Empty(await FindIdsAsync(engine, "tag:mission"));
        Assert.Empty(await FindIdsAsync(engine, "year:90s"));
        Assert.Equal([itemId], await FindIdsAsync(engine, "new"));
        Assert.Equal([itemId], await FindIdsAsync(engine, "genre:drama tag:paris year:2005"));
    }

    [Fact]
    public async Task Remove_And_ReplaceAll_CleanUpOldEntries()
    {
        var engine = ReadyEngine();
        var removed = Id("removed");
        var kept = Id("kept");
        var replacement = Id("replacement");

        engine.Index(CreateItem(removed, "Removed Action", genres: ["Action"], tags: ["Mission"], year: 1995));
        engine.Index(CreateItem(kept, "Kept Action", genres: ["Action"], tags: ["Other"], year: 1996));

        engine.Remove(removed);

        Assert.Equal([kept], await FindIdsAsync(engine, "genre:action"));
        Assert.Empty(await FindIdsAsync(engine, "removed"));
        Assert.Empty(await FindIdsAsync(engine, "tag:mission"));

        engine.ReplaceAll(
        [
            CreateItem(replacement, "Replacement Movie", genres: ["Comedy"], tags: ["Paris"], year: 2001)
        ]);

        Assert.True(engine.IsReady);
        Assert.Empty(await FindIdsAsync(engine, "kept"));
        Assert.Empty(await FindIdsAsync(engine, "genre:action"));
        Assert.Equal([replacement], await FindIdsAsync(engine, "replacement"));
        Assert.Equal([replacement], await FindIdsAsync(engine, "genre:comedy tag:paris year:2000-2010"));
    }

    [Fact]
    public async Task Search_LargeIndex_FindsIntersectionCandidates()
    {
        const int itemCount = 10000;
        var engine = ReadyEngine();
        var items = new List<SearchIndexItem>(itemCount);
        var expected = new List<Guid>();

        for (var index = 0; index < itemCount; index++)
        {
            var itemId = IdFor(index);
            var year = 1990 + (index % 30);
            var genres = index % 2 == 0 ? new[] { "Action" } : new[] { "Drama" };
            var tags = index % 100 == 0 ? new[] { "Mission" } : new[] { "Other" };

            items.Add(CreateItem(
                itemId,
                $"Movie Number {index}",
                genres: genres,
                tags: tags,
                year: year));

            if (index % 2 == 0 && index % 100 == 0 && year is >= 1990 and <= 1999)
            {
                expected.Add(itemId);
            }
        }

        engine.ReplaceAll(items);

        var actual = await FindIdsAsync(
            engine,
            "genre:action tag:mission year:90s",
            limit: itemCount);

        Assert.NotEmpty(expected);
        AssertSameIds(expected, actual);
    }

    [Fact]
    public async Task Search_RejectsOversizedQuery()
    {
        var engine = ReadyEngine();
        var itemId = Id("oversized");
        var words = Enumerable.Range(0, 17).Select(index => $"word{index}").ToArray();

        engine.Index(CreateItem(itemId, string.Join(' ', words)));

        Assert.Equal(
            [itemId],
            await FindIdsAsync(engine, string.Join(' ', words.Take(16))));
        Assert.Empty(await FindIdsAsync(engine, string.Join(' ', words)));
        Assert.Empty(await FindIdsAsync(engine, new string('a', 1025)));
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

    private static Guid IdFor(int value)
    {
        var bytes = new byte[16];
        BitConverter.TryWriteBytes(bytes, value);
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
