using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.CustomSearch.Api;
using Jellyfin.Plugin.CustomSearch.Configuration;
using Jellyfin.Plugin.CustomSearch.Indexing;
using Jellyfin.Plugin.CustomSearch.Search;
using MediaBrowser.Common.Api;
using MediaBrowser.Controller.Collections;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Persistence;
using MediaBrowser.Model.Configuration;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Logging.Abstractions;

namespace Jellyfin.Plugin.CustomSearch.Tests;

public class SearchReliabilityTests
{
    [Fact]
    public void Parser_RejectsMalformedAndOversizedQueries()
    {
        Assert.False(SearchQueryParser.Parse(new string('a', 1025)).IsValid);
        Assert.False(SearchQueryParser.Parse(string.Join(' ', Enumerable.Repeat("word", 17))).IsValid);
        Assert.False(SearchQueryParser.Parse(string.Join(' ', Enumerable.Repeat("year:2000", 17))).IsValid);
        Assert.False(SearchQueryParser.Parse("genre:" + string.Join(',', Enumerable.Repeat("action", 33))).IsValid);
        Assert.False(SearchQueryParser.Parse("\"unclosed").IsValid);
        Assert.False(SearchQueryParser.Parse("-\"unclosed").IsValid);
        Assert.False(SearchQueryParser.Parse("any:(genre:horror").IsValid);
        Assert.False(SearchQueryParser.Parse("any:()").IsValid);
        Assert.False(SearchQueryParser.Parse("any:(any:(genre:horror genre:thriller))").IsValid);
        Assert.False(SearchQueryParser.Parse("any:(genre:horror dark)").IsValid);
        Assert.False(SearchQueryParser.Parse("sort:bogus").IsValid);
        Assert.False(SearchQueryParser.Parse("imdb:").IsValid);
        Assert.False(SearchQueryParser.Parse("providerid:badformat").IsValid);
        Assert.False(SearchQueryParser.Parse("year:99").IsValid);
        Assert.False(SearchQueryParser.Parse("rating:11").IsValid);
        Assert.False(SearchQueryParser.Parse("runtime:abc").IsValid);

        var parsed = SearchQueryParser.Parse("dark tt0133093");
        Assert.True(parsed.IsValid);
        Assert.Equal(["dark"], parsed.TitleWords);
        Assert.Single(parsed.Criteria);
        Assert.Equal(SearchCriterionKind.ProviderId, parsed.Criteria[0].Kind);
        Assert.Equal(["imdb:tt0133093"], parsed.Criteria[0].Values);
    }

    [Fact]
    public async Task Search_ConcurrentWithUpdatesAndReplaceAll_RemainsConsistent()
    {
        var engine = ReadyEngine();
        var items = Enumerable.Range(0, 60)
            .Select(index => CreateItem(
                Id($"concurrent-{index:D2}"),
                $"Concurrent Movie {index:D2}",
                genres: ["Action"],
                year: 2000 + (index % 20)))
            .ToList();
        var knownIds = items.Select(item => item.ItemId).ToHashSet();
        engine.ReplaceAll(items);

        var searchTasks = Enumerable.Range(0, 4)
            .Select(worker => Task.Run(async () =>
            {
                for (var iteration = 0; iteration < 80; iteration++)
                {
                    var hits = await engine.SearchAsync(
                        new SearchProviderQuery
                        {
                            SearchTerm = iteration % 2 == 0 ? "genre:action sort:year" : "movie year:>=2000",
                            Limit = 20
                        },
                        CancellationToken.None);
                    Assert.InRange(hits.Count, 1, 20);
                    Assert.All(hits, hit => Assert.Contains(hit.ItemId, knownIds));
                }
            }))
            .ToArray();
        var updateTask = Task.Run(() =>
        {
            for (var iteration = 0; iteration < 80; iteration++)
            {
                var itemId = items[iteration % items.Count].ItemId;
                engine.Index(CreateItem(
                    itemId,
                    $"Updated Movie {iteration:D3}",
                    genres: ["Action", "Comedy"],
                    year: 2020));
                if (iteration % 5 == 0)
                {
                    engine.Index(items[iteration % items.Count]);
                }
            }
        });
        var replaceTask = Task.Run(() =>
        {
            for (var iteration = 0; iteration < 5; iteration++)
            {
                engine.ReplaceAll(items);
            }
        });

        await Task.WhenAll(searchTasks.Append(updateTask).Append(replaceTask));

        var finalItems = await engine.SearchAsync(
            new SearchProviderQuery { SearchTerm = "genre:action", Limit = 100 },
            CancellationToken.None);
        Assert.Equal(items.Count, finalItems.Count);
        Assert.All(finalItems, hit => Assert.Contains(hit.ItemId, knownIds));
    }

    [Fact]
    public async Task Rebuild_CancellationDuringBuild_DoesNotPublishIndex()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var libraryManager = CreateLibraryManager(() =>
        {
            started.TrySetResult();
            release.Task.GetAwaiter().GetResult();
            return [];
        });
        var engine = new InMemorySearchEngine();
        using var service = CreateService(libraryManager, engine);
        using var cts = new CancellationTokenSource();

        var rebuildTask = service.RebuildAsync(progress: null, cts.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await cts.CancelAsync();
        release.TrySetResult();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => rebuildTask);
        Assert.False(engine.IsReady);
        Assert.False(service.IsBuilding);
        Assert.Null(service.LastBuildError);
        await service.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task StopAsync_CancelsInitialBuildAndDoesNotMarkReady()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var libraryManager = CreateLibraryManager(() =>
        {
            started.TrySetResult();
            release.Task.GetAwaiter().GetResult();
            return [];
        });
        var engine = new InMemorySearchEngine();
        using var service = CreateService(libraryManager, engine);

        await service.StartAsync(CancellationToken.None);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var stopTask = service.StopAsync(CancellationToken.None);
        await Task.Delay(20);
        release.TrySetResult();
        await stopTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(engine.IsReady);
        Assert.False(service.IsBuilding);
    }

    [Fact]
    public async Task Rebuild_FailureRecordsAndClearsLastBuildError()
    {
        var shouldFail = true;
        var libraryManager = CreateLibraryManager(() =>
        {
            if (shouldFail)
            {
                throw new InvalidOperationException("library unavailable");
            }

            return [];
        });
        var engine = new InMemorySearchEngine();
        using var service = CreateService(libraryManager, engine);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.RebuildAsync(progress: null, CancellationToken.None));
        Assert.Contains("library unavailable", exception.Message, StringComparison.Ordinal);
        Assert.Contains("InvalidOperationException", service.LastBuildError, StringComparison.Ordinal);
        Assert.False(service.IsBuilding);

        shouldFail = false;
        await service.RebuildAsync(progress: null, CancellationToken.None);

        Assert.Null(service.LastBuildError);
        Assert.True(engine.IsReady);
        await service.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task ConfigurationChange_QueuesRebuildOnlyWhenEpisodesSettingChanges()
    {
        var libraryManager = CreateLibraryManager(() => []);
        var engine = new InMemorySearchEngine();
        using var service = CreateService(libraryManager, engine);

        await service.RebuildAsync(progress: null, CancellationToken.None);
        var initialBuildTime = service.LastBuildTime;
        Assert.NotNull(initialBuildTime);

        Assert.False(service.NotifyConfigurationChanged(new PluginConfiguration
        {
            EnableSearchProvider = false,
            IncludeEpisodes = false
        }));
        Assert.True(service.NotifyConfigurationChanged(new PluginConfiguration
        {
            IncludeEpisodes = true
        }));

        await WaitUntilAsync(
            () => service.LastBuildTime > initialBuildTime && !service.IsBuilding,
            TimeSpan.FromSeconds(5));
        Assert.False(service.NotifyConfigurationChanged(new PluginConfiguration
        {
            IncludeEpisodes = true
        }));

        await service.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Rebuild_IndexesExtendedLibraryItemMetadataAndCollectionMembership()
    {
        var movie = new Movie
        {
            Id = Id("library-movie"),
            Name = "The Dark Knight",
            ForcedSortName = "The Dark Knight",
            Genres = ["Action"],
            Tags = [],
            Studios = [],
            ProductionLocations = ["United States"],
            OriginalLanguage = "eng",
            ProviderIds = new Dictionary<string, string> { ["Imdb"] = "tt0468569" }
        };
        var boxSet = new BoxSet
        {
            Id = Id("library-boxset"),
            Name = "Dark Knight Collection",
            ForcedSortName = "Dark Knight Collection"
        };
        var libraryManager = CreateLibraryManager(() => [movie, boxSet]);
        BaseItem.LibraryManager = libraryManager;
        BaseItem.ConfigurationManager = DispatchProxy.Create<IServerConfigurationManager, FakeServerConfigurationManager>();
        var delegateLibraryManager = (DelegateLibraryManager)(object)libraryManager;
        delegateLibraryManager.ItemsById[movie.Id] = movie;
        delegateLibraryManager.ItemsById[boxSet.Id] = boxSet;
        delegateLibraryManager.PeopleByItem[movie.Id] =
        [
            new PersonInfo { Name = "Christian Bale", Type = PersonKind.Actor },
            new PersonInfo { Name = "Guest Star", Type = PersonKind.GuestStar }
        ];
        var linkedChildrenService = DispatchProxy.Create<ILinkedChildrenService, FakeLinkedChildrenService>();
        var fakeLinkedChildren = (FakeLinkedChildrenService)(object)linkedChildrenService;
        fakeLinkedChildren.LinkedChildrenByParent[boxSet.Id] = [movie.Id];
        fakeLinkedChildren.ManualParentsByChild[movie.Id] = [boxSet.Id];
        var collectionManager = DispatchProxy.Create<ICollectionManager, FakeCollectionManager>();
        var engine = new InMemorySearchEngine();
        using var service = new LibraryIndexService(
            libraryManager,
            engine,
            linkedChildrenService,
            collectionManager,
            NullLogger<LibraryIndexService>.Instance);

        await service.RebuildAsync(progress: null, CancellationToken.None);

        Assert.Equal([movie.Id], await FindIdsAsync(engine, "imdb:tt0468569"));
        Assert.Equal([movie.Id], await FindIdsAsync(engine, "country:us"));
        Assert.Equal([movie.Id], await FindIdsAsync(engine, "language:eng"));
        Assert.Equal([movie.Id], await FindIdsAsync(engine, "person:bale"));
        Assert.Equal([movie.Id], await FindIdsAsync(engine, "gueststar:guest"));
        AssertSameSet(
            [movie.Id, boxSet.Id],
            await FindIdsAsync(engine, "collection:\"dark knight collection\""));
        await service.StopAsync(CancellationToken.None);
        BaseItem.LibraryManager = null!;
        BaseItem.ConfigurationManager = null!;
    }

    [Fact]
    public void Controller_RequiresElevationForMaintenanceEndpoints()
    {
        var authorize = typeof(CustomSearchController).GetCustomAttribute<AuthorizeAttribute>();
        Assert.NotNull(authorize);
        Assert.Equal(Policies.RequiresElevation, authorize.Policy);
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
        int? year = null)
    {
        return new SearchIndexItem
        {
            ItemId = itemId,
            Name = name,
            ItemType = BaseItemKind.Movie,
            MediaType = MediaType.Video,
            Genres = genres ?? [],
            ProductionYear = year
        };
    }

    private static ILibraryManager CreateLibraryManager(Func<IReadOnlyList<BaseItem>> handler)
    {
        var libraryManager = DispatchProxy.Create<ILibraryManager, DelegateLibraryManager>();
        ((DelegateLibraryManager)(object)libraryManager).GetItemListHandler = handler;
        return libraryManager;
    }

    private static LibraryIndexService CreateService(ILibraryManager libraryManager, ISearchEngine engine)
    {
        var linkedChildrenService = DispatchProxy.Create<ILinkedChildrenService, FakeLinkedChildrenService>();
        var collectionManager = DispatchProxy.Create<ICollectionManager, FakeCollectionManager>();
        return new LibraryIndexService(
            libraryManager,
            engine,
            linkedChildrenService,
            collectionManager,
            NullLogger<LibraryIndexService>.Instance);
    }

    private static async Task<IReadOnlyList<Guid>> FindIdsAsync(InMemorySearchEngine engine, string term)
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

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (!condition())
        {
            if (DateTime.UtcNow >= deadline)
            {
                throw new TimeoutException("Timed out waiting for condition.");
            }

            await Task.Delay(20);
        }
    }

    private class DelegateLibraryManager : DispatchProxy
    {
        public Func<IReadOnlyList<BaseItem>>? GetItemListHandler { get; set; }

        public Dictionary<Guid, BaseItem> ItemsById { get; } = [];

        public Dictionary<Guid, IReadOnlyList<PersonInfo>> PeopleByItem { get; } = [];

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod is null)
            {
                return null;
            }

            if (targetMethod.Name == nameof(ILibraryManager.GetItemList))
            {
                return GetItemListHandler?.Invoke() ?? [];
            }

            if (targetMethod.Name == nameof(ILibraryManager.GetPeopleByItems))
            {
                return PeopleByItem;
            }

            if (targetMethod.Name == nameof(ILibraryManager.GetCollectionFolders))
            {
                return new List<Folder>();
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

    private class FakeLinkedChildrenService : DispatchProxy
    {
        public Dictionary<Guid, IReadOnlyList<Guid>> LinkedChildrenByParent { get; } = [];

        public Dictionary<Guid, IReadOnlyList<Guid>> ManualParentsByChild { get; } = [];

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod is null)
            {
                return null;
            }

            if (targetMethod.Name == nameof(ILinkedChildrenService.GetLinkedChildrenIds)
                && args is { Length: >= 1 }
                && args[0] is Guid parentId)
            {
                return LinkedChildrenByParent.GetValueOrDefault(parentId) ?? [];
            }

            if (targetMethod.Name == nameof(ILinkedChildrenService.GetManualLinkedParentIds)
                && args is { Length: >= 1 }
                && args[0] is Guid childId)
            {
                return ManualParentsByChild.GetValueOrDefault(childId) ?? [];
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

    private class FakeServerConfigurationManager : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod is null)
            {
                return null;
            }

            if (targetMethod.Name == "get_Configuration")
            {
                return new ServerConfiguration();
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

    private class FakeCollectionManager : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod is null)
            {
                return null;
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
