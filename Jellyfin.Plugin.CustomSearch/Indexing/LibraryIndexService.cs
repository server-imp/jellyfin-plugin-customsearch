using System;
using System.Collections.Concurrent;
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
    private const int MaxChangeBatchSize = 1024;
    private const int PeopleQueryChunkSize = 500;

    private readonly ILibraryManager _libraryManager;
    private readonly ISearchEngine _engine;
    private readonly ILogger<LibraryIndexService> _logger;
    private readonly ConcurrentDictionary<Guid, ItemChange> _pendingChanges = new();
    private readonly Channel<bool> _changeSignal = Channel.CreateBounded<bool>(
        new BoundedChannelOptions(1)
        {
            SingleReader = true,
            SingleWriter = false,
            AllowSynchronousContinuations = false,
            FullMode = BoundedChannelFullMode.DropWrite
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
        _changeSignal.Writer.TryComplete();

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
        var reader = _changeSignal.Reader;
        try
        {
            while (await reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
            {
                while (reader.TryRead(out _))
                {
                    // Drain pending signals; the dictionary is the source of truth.
                }

                var batch = new Dictionary<Guid, ItemChange>();
                foreach (var itemId in _pendingChanges.Keys)
                {
                    if (batch.Count >= MaxChangeBatchSize)
                    {
                        break;
                    }

                    if (_pendingChanges.TryRemove(itemId, out var change))
                    {
                        batch[itemId] = change;
                    }
                }

                if (batch.Count > 0)
                {
                    await ApplyChangesAsync(batch.Values, cancellationToken).ConfigureAwait(false);
                }

                if (!_pendingChanges.IsEmpty)
                {
                    _changeSignal.Writer.TryWrite(true);
                }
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

                    var itemType = change.Item.GetBaseItemKind();
                    if (!IsIndexableItem(change.Item, itemType))
                    {
                        _engine.Remove(change.ItemId);
                        continue;
                    }

                    var people = _libraryManager.GetPeople(change.Item);
                    var searchItem = CreateSearchItem(
                        change.Item,
                        itemType,
                        people ?? []);
                    _engine.Index(searchItem);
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

        var indexableItems = new List<IndexableItem>(items.Count);
        foreach (var item in items)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var itemType = item.GetBaseItemKind();
            if (IsIndexableItem(item, itemType))
            {
                indexableItems.Add(new IndexableItem(item, itemType));
            }
        }

        var peopleByItem = LoadPeopleByItems(indexableItems, cancellationToken);
        var searchItems = new List<SearchIndexItem>(indexableItems.Count);
        var peopleCount = 0;
        var musicArtistCount = 0;

        for (var index = 0; index < indexableItems.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var indexed = indexableItems[index];
            peopleByItem.TryGetValue(indexed.Item.Id, out var people);
            searchItems.Add(CreateSearchItem(indexed.Item, indexed.ItemType, people ?? []));

            if (indexed.ItemType == BaseItemKind.Person)
            {
                peopleCount++;
            }
            else if (indexed.ItemType == BaseItemKind.MusicArtist)
            {
                musicArtistCount++;
            }

            if (progress is not null && (index % 100 == 0 || index == indexableItems.Count - 1))
            {
                progress.Report(
                    indexableItems.Count == 0
                        ? 1
                        : (double)(index + 1) / indexableItems.Count);
            }
        }

        if (progress is not null && indexableItems.Count == 0)
        {
            progress.Report(1);
        }

        return new IndexBuildResult(searchItems, peopleCount, musicArtistCount);
    }

    private Dictionary<Guid, IReadOnlyList<PersonInfo>> LoadPeopleByItems(
        IReadOnlyList<IndexableItem> items,
        CancellationToken cancellationToken)
    {
        var result = new Dictionary<Guid, IReadOnlyList<PersonInfo>>();

        for (var offset = 0; offset < items.Count; offset += PeopleQueryChunkSize)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var count = Math.Min(PeopleQueryChunkSize, items.Count - offset);
            var itemIds = new List<Guid>(count);
            for (var index = 0; index < count; index++)
            {
                itemIds.Add(items[offset + index].Item.Id);
            }

            var peopleByItem = _libraryManager.GetPeopleByItems(itemIds);
            foreach (var pair in peopleByItem)
            {
                result[pair.Key] = pair.Value;
            }
        }

        return result;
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
        var stats = _engine.GetStatistics();
        _logger.LogInformation(
            "{Description} complete: {IndexedCount} items indexed ({PeopleCount} people, {MusicArtistCount} music artists). Index statistics: {WordPrefixCount} word prefixes, {GenreCount} genres, {TagCount} tags, {ActorCount} actors, {DirectorCount} directors, {StudioCount} studios, {TypeCount} item types, {YearCount} years, {PostingEntryCount} posting entries. Duration: {ElapsedMs} ms",
            description,
            build.Items.Count,
            build.PeopleCount,
            build.MusicArtistCount,
            stats.WordPrefixCount,
            stats.GenreCount,
            stats.TagCount,
            stats.ActorCount,
            stats.DirectorCount,
            stats.StudioCount,
            stats.TypeCount,
            stats.YearCount,
            stats.PostingEntryCount,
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
        _pendingChanges[item.Id] = change;
        _changeSignal.Writer.TryWrite(true);
    }

    private bool IsIndexableItem(BaseItem item, BaseItemKind itemType)
    {
        return item.Id != Guid.Empty
            && !item.IsVirtualItem
            && !string.IsNullOrWhiteSpace(item.Name)
            && itemType != BaseItemKind.Episode;
    }

    private SearchIndexItem CreateSearchItem(
        BaseItem item,
        BaseItemKind itemType,
        IReadOnlyList<PersonInfo> people)
    {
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

        var actors = new List<string>();
        var directors = new List<string>();
        foreach (var person in people)
        {
            if (string.IsNullOrWhiteSpace(person.Name))
            {
                continue;
            }

            if (person.Type is PersonKind.Actor or PersonKind.GuestStar)
            {
                actors.Add(person.Name);
            }
            else if (person.Type == PersonKind.Director)
            {
                directors.Add(person.Name);
            }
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
            ProductionYear = item.ProductionYear,
            OriginalTitle = item.OriginalTitle,
            SortName = item.SortName,
            Studios = item.Studios.ToArray(),
            Actors = actors.ToArray(),
            Directors = directors.ToArray(),
            CommunityRating = item.CommunityRating,
            CriticRating = item.CriticRating
        };
    }

    private readonly record struct ItemChange(Guid ItemId, BaseItem? Item, bool Remove);

    private readonly record struct IndexableItem(BaseItem Item, BaseItemKind ItemType);

    private sealed class IndexBuildResult
    {
        public IndexBuildResult(
            List<SearchIndexItem> items,
            int peopleCount,
            int musicArtistCount)
        {
            Items = items;
            PeopleCount = peopleCount;
            MusicArtistCount = musicArtistCount;
        }

        public List<SearchIndexItem> Items { get; }

        public int PeopleCount { get; }

        public int MusicArtistCount { get; }
    }
}
