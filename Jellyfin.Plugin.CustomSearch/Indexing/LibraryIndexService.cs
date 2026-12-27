using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Channels;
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
public sealed class LibraryIndexService : IHostedService, IDisposable
{
    private const int MaxInitialBuildAttempts = 3;

    private readonly ILibraryManager _libraryManager;
    private readonly ISearchEngine _engine;
    private readonly ILogger<LibraryIndexService> _logger;
    private readonly Channel<ItemChange> _changeChannel = Channel.CreateUnbounded<ItemChange>(
        new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = false,
            AllowSynchronousContinuations = false
        });

    private readonly SemaphoreSlim _buildGate = new(1, 1);
    private CancellationTokenSource? _stoppingCts;
    private Task? _buildTask;
    private Task? _changeTask;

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
        _changeChannel.Writer.TryComplete();

        await WaitForTaskAsync(_buildTask, "Initial search index build", cancellationToken).ConfigureAwait(false);
        await WaitForTaskAsync(_changeTask, "Search index update worker", cancellationToken).ConfigureAwait(false);

        stoppingCts.Dispose();
        _stoppingCts = null;
        _buildTask = null;
        _changeTask = null;
    }

    /// <summary>
    /// Rebuilds the complete search index and swaps it in atomically.
    /// </summary>
    /// <param name="progress">Optional progress reporter.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the rebuild finishes.</returns>
    public async Task RebuildAsync(
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        await _buildGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            progress?.Report(0);
            await Task.Yield();

            var stopwatch = Stopwatch.StartNew();
            var build = BuildIndexSnapshot(progress, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();

            _engine.ReplaceAll(build.Items);
            _engine.MarkReady();
            progress?.Report(1);
            stopwatch.Stop();

            LogBuildComplete("Search index rebuild", build, stopwatch.Elapsed);
        }
        finally
        {
            _buildGate.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _stoppingCts?.Dispose();
        _stoppingCts = null;
        _buildGate.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task BuildInitialIndexAsync(CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= MaxInitialBuildAttempts; attempt++)
        {
            try
            {
                await Task.Yield();
                cancellationToken.ThrowIfCancellationRequested();

                var stopwatch = Stopwatch.StartNew();
                IndexBuildResult build;

                await _buildGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    build = BuildIndexSnapshot(progress: null, cancellationToken);
                    cancellationToken.ThrowIfCancellationRequested();
                    _engine.ReplaceAll(build.Items);
                    _engine.MarkReady();
                }
                finally
                {
                    _buildGate.Release();
                }

                stopwatch.Stop();
                _changeTask = Task.Run(
                    () => ProcessChangesAsync(cancellationToken),
                    CancellationToken.None);
                LogBuildComplete("Initial search index build", build, stopwatch.Elapsed);
                return;
            }
            catch (OperationCanceledException)
            {
                // Cancellation during shutdown leaves the engine not ready.
                return;
            }
            catch (Exception ex) when (attempt < MaxInitialBuildAttempts)
            {
                _logger.LogWarning(
                    ex,
                    "Initial search index build attempt {Attempt} of {MaxAttempts} failed; retrying",
                    attempt,
                    MaxInitialBuildAttempts);

                try
                {
                    await Task.Delay(
                        TimeSpan.FromSeconds(attempt * 5),
                        cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(
                    ex,
                    "Initial search index build failed after {MaxAttempts} attempts; search will stay disabled until a rebuild succeeds",
                    MaxInitialBuildAttempts);
                return;
            }
        }
    }

    private async Task ProcessChangesAsync(CancellationToken cancellationToken)
    {
        var reader = _changeChannel.Reader;
        try
        {
            while (await reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var batch = new Dictionary<Guid, ItemChange>();
                while (reader.TryRead(out var change))
                {
                    batch[change.ItemId] = change;
                }

                if (batch.Count == 0)
                {
                    continue;
                }

                await ApplyChangesAsync(batch.Values, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Shutdown was requested.
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Search index update worker stopped unexpectedly");
        }
    }

    private async Task ApplyChangesAsync(
        IEnumerable<ItemChange> changes,
        CancellationToken cancellationToken)
    {
        await _buildGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            foreach (var change in changes)
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    if (change.Remove || change.Item is null)
                    {
                        _engine.Remove(change.ItemId);
                        continue;
                    }

                    var searchItem = CreateSearchItem(change.Item);
                    if (searchItem is null)
                    {
                        _engine.Remove(change.ItemId);
                    }
                    else
                    {
                        _engine.Index(searchItem);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogWarning(
                        ex,
                        "Failed to update search index for item {ItemId}",
                        change.ItemId);
                }
            }
        }
        finally
        {
            _buildGate.Release();
        }
    }

    private IndexBuildResult BuildIndexSnapshot(
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var items = _libraryManager.GetItemList(new InternalItemsQuery
        {
            IncludeItemsByName = true,
            IsVirtualItem = false
        });

        _logger.LogInformation(
            "Building search index from {ItemCount} library items",
            items.Count);

        var searchItems = new List<SearchIndexItem>(items.Count);
        var genres = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var tags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var peopleCount = 0;
        var musicArtistCount = 0;

        for (var index = 0; index < items.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var item = items[index];
            var searchItem = CreateSearchItem(item);
            if (searchItem is not null)
            {
                searchItems.Add(searchItem);

                foreach (var genre in searchItem.Genres)
                {
                    genres.Add(genre);
                }

                foreach (var tag in searchItem.Tags)
                {
                    tags.Add(tag);
                }

                if (searchItem.ItemType == BaseItemKind.Person)
                {
                    peopleCount++;
                }
                else if (searchItem.ItemType == BaseItemKind.MusicArtist)
                {
                    musicArtistCount++;
                }
            }

            if (progress is not null && (index % 100 == 0 || index == items.Count - 1))
            {
                progress.Report(items.Count == 0 ? 1 : (double)(index + 1) / items.Count);
            }
        }

        return new IndexBuildResult(
            searchItems,
            peopleCount,
            musicArtistCount,
            genres.Count,
            tags.Count);
    }

    private async Task WaitForTaskAsync(
        Task? task,
        string description,
        CancellationToken cancellationToken)
    {
        if (task is null)
        {
            return;
        }

        try
        {
            await task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Shutdown was requested or the task was cancelled.
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "{TaskDescription} failed", description);
        }
    }

    private void LogBuildComplete(string description, IndexBuildResult build, TimeSpan elapsed)
    {
        _logger.LogInformation(
            "{Description} complete: {IndexedCount} items indexed ({PeopleCount} people, {MusicArtistCount} music artists, {GenreCount} genres, {TagCount} tags) in {ElapsedMs} ms",
            description,
            build.Items.Count,
            build.PeopleCount,
            build.MusicArtistCount,
            build.GenreCount,
            build.TagCount,
            Math.Round(elapsed.TotalMilliseconds));
    }

    private void OnItemAdded(object? sender, ItemChangeEventArgs args)
    {
        EnqueueItemChange(args, remove: false);
    }

    private void OnItemUpdated(object? sender, ItemChangeEventArgs args)
    {
        EnqueueItemChange(args, remove: false);
    }

    private void OnItemRemoved(object? sender, ItemChangeEventArgs args)
    {
        EnqueueItemChange(args, remove: true);
    }

    private void EnqueueItemChange(ItemChangeEventArgs args, bool remove)
    {
        var item = args.Item;
        if (item is null)
        {
            return;
        }

        var change = new ItemChange(item.Id, remove ? null : item, remove);
        _changeChannel.Writer.TryWrite(change);
    }

    private SearchIndexItem? CreateSearchItem(BaseItem item)
    {
        var itemType = item.GetBaseItemKind();
        if (item.Id == Guid.Empty
            || item.IsVirtualItem
            || string.IsNullOrWhiteSpace(item.Name)
            || itemType == BaseItemKind.Episode)
        {
            return null;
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

        return new SearchIndexItem
        {
            ItemId = item.Id,
            Name = item.Name,
            ItemType = itemType,
            MediaType = item.MediaType,
            AncestorIds = ancestorIds,
            Genres = item.Genres.ToArray(),
            Tags = item.Tags.ToArray(),
            ProductionYear = item.ProductionYear
        };
    }

    private readonly record struct ItemChange(Guid ItemId, BaseItem? Item, bool Remove);

    private sealed class IndexBuildResult
    {
        public IndexBuildResult(
            List<SearchIndexItem> items,
            int peopleCount,
            int musicArtistCount,
            int genreCount,
            int tagCount)
        {
            Items = items;
            PeopleCount = peopleCount;
            MusicArtistCount = musicArtistCount;
            GenreCount = genreCount;
            TagCount = tagCount;
        }

        public List<SearchIndexItem> Items { get; }

        public int PeopleCount { get; }

        public int MusicArtistCount { get; }

        public int GenreCount { get; }

        public int TagCount { get; }
    }
}
