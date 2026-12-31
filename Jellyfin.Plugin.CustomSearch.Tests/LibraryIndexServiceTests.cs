using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.CustomSearch.Configuration;
using Jellyfin.Plugin.CustomSearch.Indexing;
using Jellyfin.Plugin.CustomSearch.Search;
using MediaBrowser.Controller.Collections;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Persistence;
using Microsoft.Extensions.Logging.Abstractions;

namespace Jellyfin.Plugin.CustomSearch.Tests;

public class LibraryIndexServiceTests
{
    [Fact]
    public async Task Rebuild_StartsChangeWorkerAndMarksIndexReady()
    {
        var libraryManager = DispatchProxy.Create<ILibraryManager, FakeLibraryManager>();
        ((FakeLibraryManager)(object)libraryManager).Items = [];
        var linkedChildrenService = DispatchProxy.Create<ILinkedChildrenService, FakeLinkedChildrenService>();
        var collectionManager = DispatchProxy.Create<ICollectionManager, FakeCollectionManager>();
        var engine = new InMemorySearchEngine();
        using var service = new LibraryIndexService(
            libraryManager,
            engine,
            linkedChildrenService,
            collectionManager,
            NullLogger<LibraryIndexService>.Instance);

        await service.RebuildAsync(progress: null, CancellationToken.None);

        Assert.True(engine.IsReady);
        Assert.True(service.IsChangeWorkerRunning);
        Assert.NotNull(service.LastBuildTime);
        Assert.NotNull(service.LastBuildDuration);

        await service.StopAsync(CancellationToken.None);
    }

    [Fact]
    public void Configuration_HasRealDefaults()
    {
        var configuration = new PluginConfiguration();

        Assert.True(configuration.EnableSearchProvider);
        Assert.False(configuration.IncludeEpisodes);
    }

    private class FakeLinkedChildrenService : DispatchProxy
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

    private class FakeLibraryManager : DispatchProxy
    {
        public List<BaseItem> Items { get; set; } = [];

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod is null)
            {
                return null;
            }

            if (targetMethod.Name == nameof(ILibraryManager.GetItemList))
            {
                return Items;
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
