using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.CustomSearch.Search;
using MediaBrowser.Controller.Library;

namespace Jellyfin.Plugin.CustomSearch.Tests;

public class SearchSeenTests
{
    private static readonly Guid UserId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    [Fact]
    public async Task Search_FiltersBySeenAndUnseen()
    {
        var seenItem = Id("seen");
        var unseenItem = Id("unseen");
        var resolver = new FakePlayedStateResolver(new Dictionary<Guid, bool>
        {
            [seenItem] = true,
            [unseenItem] = false
        });
        var engine = ReadyEngine(resolver);
        engine.Index(CreateItem(seenItem, "Seen Movie", genres: ["Action"]));
        engine.Index(CreateItem(unseenItem, "Unseen Movie", genres: ["Action"]));

        Assert.Equal([seenItem], await FindIdsAsync(engine, "seen:true", UserId));
        Assert.Equal([unseenItem], await FindIdsAsync(engine, "seen:false", UserId));
        Assert.Equal([seenItem], await FindIdsAsync(engine, "seen:yes", UserId));
        Assert.Equal([unseenItem], await FindIdsAsync(engine, "seen:no", UserId));
        Assert.Equal([unseenItem], await FindIdsAsync(engine, "unseen:true", UserId));
        Assert.Equal([seenItem], await FindIdsAsync(engine, "watched:true", UserId));
        Assert.Equal([unseenItem], await FindIdsAsync(engine, "played:0", UserId));
        Assert.Equal([seenItem], await FindIdsAsync(engine, "genre:action seen:true", UserId));
        Assert.Equal([unseenItem], await FindIdsAsync(engine, "-seen:true", UserId));
        Assert.Equal([seenItem], await FindIdsAsync(engine, "-seen:false", UserId));
        Assert.Equal([seenItem, unseenItem], await FindIdsAsync(engine, "seen:true,false", UserId));
        Assert.Equal([seenItem], await FindIdsAsync(engine, "any:(seen:true genre:horror)", UserId));
    }

    [Fact]
    public async Task Search_TreatsMissingUserDataAsUnseen()
    {
        var itemId = Id("no-user-data");
        var resolver = new FakePlayedStateResolver(new Dictionary<Guid, bool>());
        var engine = ReadyEngine(resolver);
        engine.Index(CreateItem(itemId, "New Movie"));

        Assert.Equal([itemId], await FindIdsAsync(engine, "seen:false", UserId));
        Assert.Empty(await FindIdsAsync(engine, "seen:true", UserId));
    }

    [Fact]
    public async Task Search_SeenRequiresResolvableUser()
    {
        var itemId = Id("no-user");
        var resolver = new FakePlayedStateResolver(new Dictionary<Guid, bool> { [itemId] = true });
        var engine = ReadyEngine(resolver);
        engine.Index(CreateItem(itemId, "Movie"));

        Assert.Empty(await FindIdsAsync(engine, "seen:true", userId: null));
        Assert.Empty(await FindIdsAsync(engine, "seen:true", Guid.Empty));

        resolver.ReturnNull = true;
        Assert.Empty(await FindIdsAsync(engine, "seen:true", UserId));
        Assert.Empty(await FindIdsAsync(engine, "-seen:true", UserId));
    }

    [Fact]
    public void Parser_RejectsInvalidSeenValues()
    {
        Assert.False(SearchQueryParser.Parse("seen:maybe").IsValid);
        Assert.False(SearchQueryParser.Parse("seen:").IsValid);

        var parsed = SearchQueryParser.Parse("watched:unseen");
        Assert.True(parsed.IsValid);
        Assert.Single(parsed.Criteria);
        Assert.Equal(SearchCriterionKind.Seen, parsed.Criteria[0].Kind);
        Assert.Equal(["false"], parsed.Criteria[0].Values);
    }

    private static InMemorySearchEngine ReadyEngine(IUserPlayedStateResolver resolver)
    {
        var engine = new InMemorySearchEngine(resolver);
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
        IReadOnlyList<string>? genres = null)
    {
        return new SearchIndexItem
        {
            ItemId = itemId,
            Name = name,
            ItemType = BaseItemKind.Movie,
            MediaType = MediaType.Video,
            Genres = genres ?? []
        };
    }

    private static async Task<IReadOnlyList<Guid>> FindIdsAsync(
        InMemorySearchEngine engine,
        string term,
        Guid? userId)
    {
        var hits = await engine.SearchAsync(
            new SearchProviderQuery
            {
                SearchTerm = term,
                UserId = userId
            },
            CancellationToken.None);
        return hits.Select(hit => hit.ItemId).ToArray();
    }

    private sealed class FakePlayedStateResolver : IUserPlayedStateResolver
    {
        private readonly IReadOnlyDictionary<Guid, bool> _states;

        public FakePlayedStateResolver(IReadOnlyDictionary<Guid, bool> states)
        {
            _states = states;
        }

        public bool ReturnNull { get; set; }

        public IReadOnlyDictionary<Guid, bool>? GetPlayedStates(
            Guid userId,
            IReadOnlyCollection<Guid> itemIds,
            CancellationToken cancellationToken)
        {
            return ReturnNull ? null : _states;
        }
    }
}
