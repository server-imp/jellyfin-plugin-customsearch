using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.CustomSearch.Configuration;
using Jellyfin.Plugin.CustomSearch.Search;
using MediaBrowser.Controller.Collections;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Audio;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Persistence;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Plugins;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.CustomSearch.Indexing;

/// <summary>
/// Builds the search index in the background and keeps it in sync with library events.
/// </summary>
public sealed class LibraryIndexService : IHostedService, IDisposable
{
    private const int MaxInitialBuildAttempts = 3;
    private const int MaxPendingChanges = 50000;
    private const int MaxChangeBatchSize = 1024;
    private const int PeopleQueryChunkSize = 500;

    private readonly ILibraryManager _libraryManager;
    private readonly ISearchEngine _engine;
    private readonly ILogger<LibraryIndexService> _logger;
    private readonly ILinkedChildrenService _linkedChildrenService;
    private readonly ICollectionManager _collectionManager;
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
    private readonly object _changeWorkerSync = new();
    private CancellationTokenSource? _stoppingCts;
    private Task? _buildTask;
    private Task? _changeTask;
    private int _pendingChangesOverflow;
    private int _configurationRebuildRequested;
    private int _isBuilding;
    private bool _configuredIncludeEpisodes;
    private bool _indexedIncludeEpisodes;
    private volatile string? _lastBuildError;

    /// <summary>
    /// Initializes a new instance of the <see cref="LibraryIndexService"/> class.
    /// </summary>
    /// <param name="libraryManager">The library manager.</param>
    /// <param name="engine">The search engine.</param>
    /// <param name="linkedChildrenService">The linked children service.</param>
    /// <param name="collectionManager">The collection manager.</param>
    /// <param name="logger">The logger.</param>
    public LibraryIndexService(
        ILibraryManager libraryManager,
        ISearchEngine engine,
        ILinkedChildrenService linkedChildrenService,
        ICollectionManager collectionManager,
        ILogger<LibraryIndexService> logger)
    {
        _libraryManager = libraryManager;
        _engine = engine;
        _linkedChildrenService = linkedChildrenService;
        _collectionManager = collectionManager;
        _logger = logger;
    }

    /// <summary>
    /// Gets the time of the last completed index build, if any.
    /// </summary>
    public DateTimeOffset? LastBuildTime { get; private set; }

    /// <summary>
    /// Gets the duration of the last completed index build, if any.
    /// </summary>
    public TimeSpan? LastBuildDuration { get; private set; }

    /// <summary>
    /// Gets a value indicating whether an index build is currently running.
    /// </summary>
    public bool IsBuilding => Volatile.Read(ref _isBuilding) != 0;

    /// <summary>
    /// Gets the last index build error message, if the latest build attempt failed.
    /// </summary>
    public string? LastBuildError => _lastBuildError;

    /// <summary>
    /// Gets a value indicating whether the library change worker is running.
    /// </summary>
    public bool IsChangeWorkerRunning
    {
        get
        {
            lock (_changeWorkerSync)
            {
                return _changeTask is { IsCompleted: false };
            }
        }
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _stoppingCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        _libraryManager.ItemAdded += OnItemAdded;
        _libraryManager.ItemUpdated += OnItemUpdated;
        _libraryManager.ItemRemoved += OnItemRemoved;
        _collectionManager.ItemsAddedToCollection += OnCollectionItemsChanged;
        _collectionManager.ItemsRemovedFromCollection += OnCollectionItemsChanged;
        if (Plugin.Instance is not null)
        {
            Plugin.Instance.ConfigurationChanged += OnPluginConfigurationChanged;
        }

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
        _collectionManager.ItemsAddedToCollection -= OnCollectionItemsChanged;
        _collectionManager.ItemsRemovedFromCollection -= OnCollectionItemsChanged;
        if (Plugin.Instance is not null)
        {
            Plugin.Instance.ConfigurationChanged -= OnPluginConfigurationChanged;
        }

        var stoppingCts = _stoppingCts;
        if (stoppingCts is not null)
        {
            await stoppingCts.CancelAsync().ConfigureAwait(false);
        }

        _changeSignal.Writer.TryComplete();

        await WaitForTaskAsync(_buildTask, "Initial search index build", cancellationToken).ConfigureAwait(false);
        await WaitForTaskAsync(_changeTask, "Search index update worker", cancellationToken).ConfigureAwait(false);

        stoppingCts?.Dispose();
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
        Interlocked.Increment(ref _isBuilding);
        try
        {
            progress?.Report(0);
            await Task.Yield();

            var stopwatch = Stopwatch.StartNew();
            var build = BuildIndexSnapshot(progress, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();

            _engine.ReplaceAll(build.Items);
            _engine.MarkReady();
            _indexedIncludeEpisodes = build.IncludeEpisodes;
            _lastBuildError = null;
            EnsureChangeWorkerStarted(_stoppingCts?.Token ?? CancellationToken.None);
            progress?.Report(1);
            stopwatch.Stop();

            LogBuildComplete("Search index rebuild", build, stopwatch.Elapsed);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _lastBuildError = ex.GetType().Name + ": " + ex.Message;
            throw;
        }
        finally
        {
            Interlocked.Decrement(ref _isBuilding);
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

    /// <summary>
    /// Queues an index rebuild when the episode indexing setting differs from the indexed state.
    /// </summary>
    /// <param name="configuration">The updated plugin configuration.</param>
    /// <returns>True when a rebuild was queued.</returns>
    internal bool NotifyConfigurationChanged(PluginConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (configuration.IncludeEpisodes == _indexedIncludeEpisodes)
        {
            return false;
        }

        _configuredIncludeEpisodes = configuration.IncludeEpisodes;
        Interlocked.Exchange(ref _configurationRebuildRequested, 1);
        var token = _stoppingCts?.Token ?? CancellationToken.None;
        if (token.IsCancellationRequested)
        {
            return false;
        }

        EnsureChangeWorkerStarted(token);
        _changeSignal.Writer.TryWrite(true);
        return true;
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
                Interlocked.Increment(ref _isBuilding);
                try
                {
                    build = BuildIndexSnapshot(progress: null, cancellationToken);
                    cancellationToken.ThrowIfCancellationRequested();
                    _engine.ReplaceAll(build.Items);
                    _engine.MarkReady();
                    _indexedIncludeEpisodes = build.IncludeEpisodes;
                    _lastBuildError = null;
                }
                finally
                {
                    Interlocked.Decrement(ref _isBuilding);
                    _buildGate.Release();
                }

                stopwatch.Stop();
                EnsureChangeWorkerStarted(cancellationToken);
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
                _lastBuildError = ex.GetType().Name + ": " + ex.Message;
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
                _lastBuildError = ex.GetType().Name + ": " + ex.Message;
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

                var rebuildRequested = Interlocked.Exchange(ref _configurationRebuildRequested, 0) == 1;
                if (Interlocked.Exchange(ref _pendingChangesOverflow, 0) == 1)
                {
                    rebuildRequested = true;
                }

                if (rebuildRequested)
                {
                    try
                    {
                        await RebuildAsync(progress: null, cancellationToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        Interlocked.Exchange(ref _pendingChangesOverflow, 1);
                        _logger.LogError(
                            ex,
                            "Scheduled search index rebuild failed; scheduling another rebuild attempt");
                    }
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

        var includeEpisodes = Plugin.Instance?.Configuration?.IncludeEpisodes ?? _configuredIncludeEpisodes;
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
            if (IsIndexableItem(item, itemType, includeEpisodes))
            {
                indexableItems.Add(new IndexableItem(item, itemType));
            }
        }

        var collectionNamesByItemId = BuildCollectionNameMap(items);
        var peopleByItem = LoadPeopleByItems(indexableItems, cancellationToken);
        var searchItems = new List<SearchIndexItem>(indexableItems.Count);
        var peopleCount = 0;
        var musicArtistCount = 0;

        for (var index = 0; index < indexableItems.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var indexed = indexableItems[index];
            peopleByItem.TryGetValue(indexed.Item.Id, out var people);
            var collectionNames = collectionNamesByItemId.TryGetValue(indexed.Item.Id, out var names)
                ? names
                : [];
            searchItems.Add(CreateSearchItem(indexed.Item, indexed.ItemType, people ?? [], collectionNames));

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

        return new IndexBuildResult(searchItems, peopleCount, musicArtistCount, includeEpisodes);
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
        LastBuildTime = DateTimeOffset.UtcNow;
        LastBuildDuration = elapsed;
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

    private void EnsureChangeWorkerStarted(CancellationToken cancellationToken)
    {
        lock (_changeWorkerSync)
        {
            if (_changeTask is not null)
            {
                return;
            }

            _changeTask = Task.Run(
                () => ProcessChangesAsync(cancellationToken),
                CancellationToken.None);
        }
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

    private void OnCollectionItemsChanged(object? sender, CollectionModifiedEventArgs args)
    {
        if (args?.ItemsChanged is null)
        {
            return;
        }

        foreach (var item in args.ItemsChanged)
        {
            if (item is not null && item.Id != Guid.Empty)
            {
                EnqueueChange(new ItemChange(item.Id, item, Remove: false));
            }
        }
    }

    private void OnPluginConfigurationChanged(object? sender, BasePluginConfiguration configuration)
    {
        if (configuration is PluginConfiguration pluginConfiguration)
        {
            NotifyConfigurationChanged(pluginConfiguration);
        }
    }

    private void EnqueueItemChange(ItemChangeEventArgs args, bool remove)
    {
        var item = args.Item;
        if (item is null)
        {
            return;
        }

        EnqueueChange(new ItemChange(item.Id, remove ? null : item, remove));
    }

    private void EnqueueChange(ItemChange change)
    {
        if (_pendingChanges.Count >= MaxPendingChanges && !_pendingChanges.ContainsKey(change.ItemId))
        {
            _pendingChanges.Clear();
            Interlocked.Exchange(ref _pendingChangesOverflow, 1);
            _logger.LogWarning(
                "Pending search index changes reached {MaxPendingChanges}; scheduling a full index rebuild",
                MaxPendingChanges);
        }

        _pendingChanges[change.ItemId] = change;
        _changeSignal.Writer.TryWrite(true);
    }

    private bool IsIndexableItem(BaseItem item, BaseItemKind itemType, bool? includeEpisodes = null)
    {
        var includeEpisodeItems = includeEpisodes
            ?? Plugin.Instance?.Configuration?.IncludeEpisodes
            ?? _configuredIncludeEpisodes;
        return item.Id != Guid.Empty
            && !item.IsVirtualItem
            && !string.IsNullOrWhiteSpace(item.Name)
            && (includeEpisodeItems || itemType != BaseItemKind.Episode);
    }

    private Dictionary<Guid, IReadOnlyList<string>> BuildCollectionNameMap(IReadOnlyList<BaseItem> items)
    {
        var namesByItemId = new Dictionary<Guid, List<string>>();
        foreach (var item in items)
        {
            if (item.GetBaseItemKind() != BaseItemKind.BoxSet
                || item.Id == Guid.Empty
                || string.IsNullOrWhiteSpace(item.Name))
            {
                continue;
            }

            AddCollectionName(namesByItemId, item.Id, item.Name);
            var childIds = _linkedChildrenService.GetLinkedChildrenIds(item.Id, childType: null);
            if (childIds is null)
            {
                continue;
            }

            foreach (var childId in childIds)
            {
                if (childId != Guid.Empty)
                {
                    AddCollectionName(namesByItemId, childId, item.Name);
                }
            }
        }

        var result = new Dictionary<Guid, IReadOnlyList<string>>(namesByItemId.Count);
        foreach (var pair in namesByItemId)
        {
            result[pair.Key] = pair.Value.Distinct(StringComparer.Ordinal).ToArray();
        }

        return result;
    }

    private static void AddCollectionName(
        Dictionary<Guid, List<string>> namesByItemId,
        Guid itemId,
        string collectionName)
    {
        if (!namesByItemId.TryGetValue(itemId, out var names))
        {
            names = [];
            namesByItemId[itemId] = names;
        }

        names.Add(collectionName);
    }

    private IReadOnlyList<string> GetCollectionNamesForItem(BaseItem item)
    {
        var names = new List<string>();
        if (item.GetBaseItemKind() == BaseItemKind.BoxSet && !string.IsNullOrWhiteSpace(item.Name))
        {
            names.Add(item.Name);
        }

        var parentIds = _linkedChildrenService.GetManualLinkedParentIds(item.Id, BaseItemKind.BoxSet);
        if (parentIds is not null)
        {
            foreach (var parentId in parentIds)
            {
                if (parentId == Guid.Empty)
                {
                    continue;
                }

                var parent = _libraryManager.GetItemById(parentId);
                if (parent is not null && !string.IsNullOrWhiteSpace(parent.Name))
                {
                    names.Add(parent.Name);
                }
            }
        }

        return names.Distinct(StringComparer.Ordinal).ToArray();
    }

    private (string[] Audio, string[] Subtitle) GetMediaLanguages(BaseItem item)
    {
        IReadOnlyList<MediaStream>? streams;
        try
        {
            streams = item.GetMediaStreams();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(
                ex,
                "Unable to read media streams for item {ItemId}",
                item.Id);
            return ([], []);
        }

        var audio = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var subtitle = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (streams is not null)
        {
            foreach (var stream in streams)
            {
                if (string.IsNullOrWhiteSpace(stream.Language))
                {
                    continue;
                }

                if (stream.Type == MediaStreamType.Audio)
                {
                    audio.Add(stream.Language);
                }
                else if (stream.Type == MediaStreamType.Subtitle)
                {
                    subtitle.Add(stream.Language);
                }
            }
        }

        return (audio.ToArray(), subtitle.ToArray());
    }

    private SearchIndexItem CreateSearchItem(
        BaseItem item,
        BaseItemKind itemType,
        IReadOnlyList<PersonInfo> people,
        IReadOnlyList<string>? collectionNames = null)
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
        var guestStars = new List<string>();
        var directors = new List<string>();
        var writers = new List<string>();
        var producers = new List<string>();
        var composers = new List<string>();
        foreach (var person in people)
        {
            if (string.IsNullOrWhiteSpace(person.Name))
            {
                continue;
            }

            if (person.Type == PersonKind.Actor)
            {
                actors.Add(person.Name);
            }
            else if (person.Type == PersonKind.GuestStar)
            {
                guestStars.Add(person.Name);
            }
            else if (person.Type == PersonKind.Director)
            {
                directors.Add(person.Name);
            }
            else if (person.Type == PersonKind.Writer)
            {
                writers.Add(person.Name);
            }
            else if (person.Type == PersonKind.Producer)
            {
                producers.Add(person.Name);
            }
            else if (person.Type == PersonKind.Composer)
            {
                composers.Add(person.Name);
            }
        }

        var albums = new List<string>();
        var artists = new List<string>();
        var tracks = new List<string>();
        if (!string.IsNullOrWhiteSpace(item.Album))
        {
            albums.Add(item.Album);
        }

        if (itemType == BaseItemKind.MusicAlbum)
        {
            albums.Add(item.Name);
        }

        if (itemType == BaseItemKind.MusicArtist)
        {
            artists.Add(item.Name);
        }

        if (item is IHasArtist hasArtist && hasArtist.Artists is not null)
        {
            artists.AddRange(hasArtist.Artists);
        }

        if (item is Audio audioItem && audioItem.AlbumArtists is not null)
        {
            artists.AddRange(audioItem.AlbumArtists);
        }

        if (item is MusicAlbum musicAlbum && musicAlbum.AlbumArtists is not null)
        {
            artists.AddRange(musicAlbum.AlbumArtists);
        }

        if (itemType == BaseItemKind.Audio)
        {
            tracks.Add(item.Name);
        }

        int? runtimeMinutes = null;
        if (item.RunTimeTicks is { } ticks && ticks > 0)
        {
            runtimeMinutes = Math.Max(
                1,
                (int)Math.Round(
                    TimeSpan.FromTicks(ticks).TotalMinutes,
                    MidpointRounding.AwayFromZero));
        }

        var (audioLanguages, subtitleLanguages) = GetMediaLanguages(item);
        var providerIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (item.ProviderIds is not null)
        {
            foreach (var pair in item.ProviderIds)
            {
                if (!string.IsNullOrWhiteSpace(pair.Key) && !string.IsNullOrWhiteSpace(pair.Value))
                {
                    providerIds[pair.Key] = pair.Value;
                }
            }
        }

        var collections = collectionNames ?? GetCollectionNamesForItem(item);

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
            GuestStars = guestStars.ToArray(),
            Directors = directors.ToArray(),
            Writers = writers.ToArray(),
            Producers = producers.ToArray(),
            Composers = composers.ToArray(),
            OfficialRating = item.OfficialRating,
            RuntimeMinutes = runtimeMinutes,
            Albums = albums.ToArray(),
            Artists = artists.ToArray(),
            Tracks = tracks.ToArray(),
            CommunityRating = item.CommunityRating,
            CriticRating = item.CriticRating,
            ProductionLocations = item.ProductionLocations?.ToArray() ?? [],
            OriginalLanguage = item.OriginalLanguage,
            AudioLanguages = audioLanguages,
            SubtitleLanguages = subtitleLanguages,
            Collections = collections.ToArray(),
            ProviderIds = providerIds
        };
    }

    private readonly record struct ItemChange(Guid ItemId, BaseItem? Item, bool Remove);

    private readonly record struct IndexableItem(BaseItem Item, BaseItemKind ItemType);

    private sealed class IndexBuildResult
    {
        public IndexBuildResult(
            List<SearchIndexItem> items,
            int peopleCount,
            int musicArtistCount,
            bool includeEpisodes)
        {
            Items = items;
            PeopleCount = peopleCount;
            MusicArtistCount = musicArtistCount;
            IncludeEpisodes = includeEpisodes;
        }

        public List<SearchIndexItem> Items { get; }

        public int PeopleCount { get; }

        public int MusicArtistCount { get; }

        public bool IncludeEpisodes { get; }
    }
}
