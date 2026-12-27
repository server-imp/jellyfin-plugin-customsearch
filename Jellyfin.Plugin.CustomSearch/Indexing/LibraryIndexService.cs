using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.CustomSearch.Search;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.CustomSearch.Indexing;

/// <summary>
/// Builds the search index in the background and keeps it in sync with library events.
/// </summary>
public sealed class LibraryIndexService : IHostedService
{
    private readonly ILibraryManager _libraryManager;
    private readonly ISearchEngine _engine;
    private readonly ILogger<LibraryIndexService> _logger;
    private readonly object _gate = new();
    private readonly HashSet<Guid> _touchedDuringBuild = [];
    private CancellationTokenSource? _stoppingCts;
    private Task? _buildTask;
    private bool _initialBuildCompleted;

    /// <summary>
    /// Initializes a new instance of the <see cref="LibraryIndexService"/> class.
    /// </summary>
    /// <param name="libraryManager">The library manager.</param>
    /// <param name="engine">The search engine.</param>
    /// <param name="logger">The logger.</param>
    public LibraryIndexService(
        ILibraryManager libraryManager,
        ISearchEngine engine,
        ILogger<LibraryIndexService> logger)
    {
        _libraryManager = libraryManager;
        _engine = engine;
        _logger = logger;
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _stoppingCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        _libraryManager.ItemAdded += OnItemAdded;
        _libraryManager.ItemUpdated += OnItemUpdated;
        _libraryManager.ItemRemoved += OnItemRemoved;

        _buildTask = Task.Run(
            () => BuildInitialIndexAsync(_stoppingCts.Token),
            CancellationToken.None);

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _libraryManager.ItemAdded -= OnItemAdded;
        _libraryManager.ItemUpdated -= OnItemUpdated;
        _libraryManager.ItemRemoved -= OnItemRemoved;

        var stoppingCts = _stoppingCts;
        if (stoppingCts is null)
        {
            return;
        }

        await stoppingCts.CancelAsync().ConfigureAwait(false);

        if (_buildTask is not null)
        {
            try
            {
                await _buildTask.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Shutdown was requested; the background build has stopped.
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Initial search index build failed");
            }
        }

        stoppingCts.Dispose();
        _stoppingCts = null;
    }

    private async Task BuildInitialIndexAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();

            var items = _libraryManager.GetItemList(new InternalItemsQuery
            {
                IncludeItemsByName = true,
                IsVirtualItem = false
            });

            _logger.LogInformation(
                "Building initial search index from {ItemCount} library items",
                items.Count);

            var indexedCount = 0;
            var peopleCount = 0;
            var musicArtistCount = 0;

            foreach (var item in items)
            {
                cancellationToken.ThrowIfCancellationRequested();

                lock (_gate)
                {
                    if (!_initialBuildCompleted && _touchedDuringBuild.Contains(item.Id))
                    {
                        continue;
                    }

                    if (TryIndexItem(item))
                    {
                        indexedCount++;
                        if (item.GetBaseItemKind() == BaseItemKind.Person)
                        {
                            peopleCount++;
                        }
                        else if (item.GetBaseItemKind() == BaseItemKind.MusicArtist)
                        {
                            musicArtistCount++;
                        }
                    }
                }
            }

            lock (_gate)
            {
                _initialBuildCompleted = true;
                _touchedDuringBuild.Clear();
                _engine.MarkReady();
            }

            _logger.LogInformation(
                "Initial search index build complete: {IndexedCount} items indexed ({PeopleCount} people, {MusicArtistCount} music artists)",
                indexedCount,
                peopleCount,
                musicArtistCount);
        }
        catch (OperationCanceledException)
        {
            // Cancellation during shutdown leaves the engine not ready.
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Initial search index build failed");
        }
    }

    private void OnItemAdded(object? sender, ItemChangeEventArgs args)
    {
        HandleItemChanged(args, remove: false);
    }

    private void OnItemUpdated(object? sender, ItemChangeEventArgs args)
    {
        HandleItemChanged(args, remove: false);
    }

    private void OnItemRemoved(object? sender, ItemChangeEventArgs args)
    {
        HandleItemChanged(args, remove: true);
    }

    private void HandleItemChanged(ItemChangeEventArgs args, bool remove)
    {
        var item = args.Item;
        if (item is null)
        {
            return;
        }

        try
        {
            lock (_gate)
            {
                if (!_initialBuildCompleted)
                {
                    _touchedDuringBuild.Add(item.Id);
                }

                if (remove)
                {
                    _engine.Remove(item.Id);
                }
                else
                {
                    TryIndexItem(item);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to update search index for item {ItemId}", item.Id);
        }
    }

    private bool TryIndexItem(BaseItem item)
    {
        if (item.Id == Guid.Empty || item.IsVirtualItem || string.IsNullOrWhiteSpace(item.Name))
        {
            _engine.Remove(item.Id);
            return false;
        }

        var ancestorIds = new HashSet<Guid>();
        foreach (var ancestorId in item.GetAncestorIds())
        {
            ancestorIds.Add(ancestorId);
        }

        foreach (var collectionFolder in _libraryManager.GetCollectionFolders(item))
        {
            ancestorIds.Add(collectionFolder.Id);
        }

        if (item.ParentId != Guid.Empty)
        {
            ancestorIds.Add(item.ParentId);
        }

        _engine.Index(new SearchIndexItem
        {
            ItemId = item.Id,
            Name = item.Name,
            ItemType = item.GetBaseItemKind(),
            MediaType = item.MediaType,
            AncestorIds = ancestorIds,
            Genres = item.Genres.ToArray(),
            Tags = item.Tags.ToArray(),
            ProductionYear = item.ProductionYear
        });

        return true;
    }
}
