using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.CustomSearch.Configuration;
using MediaBrowser.Controller.Library;

namespace Jellyfin.Plugin.CustomSearch.Search;

/// <summary>
/// Thread-safe in-memory search engine with inverted indexes, word-prefix matching, and relevance ranking.
/// </summary>
public sealed class InMemorySearchEngine : ISearchEngine, IDisposable
{
    private const int DefaultLimit = 100;
    private const float ExactTitleScore = 1000f;
    private const float ExactOriginalTitleScore = 950f;
    private const float ExactSortNameScore = 900f;
    private const float TitlePrefixScore = 800f;
    private const float OriginalTitlePrefixScore = 760f;
    private const float SortNamePrefixScore = 740f;
    private const float GeneralScoreBase = 500f;
    private const float ExactWordBonus = 25f;
    private const float FirstWordBonus = 25f;
    private const float WordPositionPenalty = 5f;
    private const float OriginalTitleWordBonus = 15f;
    private const float SortNameWordBonus = 10f;
    private const float MetadataWordBonus = 5f;
    private const float SimilarGenreWeight = 4f;
    private const float SimilarTagWeight = 4f;
    private const float SimilarStudioWeight = 2f;
    private const float SimilarDirectorWeight = 5f;
    private const float SimilarActorWeight = 2f;
    private const float SimilarGuestStarWeight = 1.5f;
    private const float SimilarWriterWeight = 2f;
    private const float SimilarProducerWeight = 1f;
    private const float SimilarComposerWeight = 1f;
    private const float SimilarCollectionWeight = 4f;
    private const float SimilarCountryWeight = 1f;
    private const float SimilarLanguageWeight = 0.5f;
    private const float SimilarAlbumWeight = 3f;
    private const float SimilarArtistWeight = 4f;
    private const float SimilarTrackWeight = 2f;
    private const float SimilarMinimumScore = 1.5f;
    private const float SimilarYearBonus = 0.75f;
    private const int SimilarYearDistance = 10;
    private const float SimilarRuntimeBonus = 0.5f;
    private const int SimilarRuntimeDistanceMinutes = 20;

    private readonly ReaderWriterLockSlim _lock = new(LockRecursionPolicy.NoRecursion);
    private readonly IUserPlayedStateResolver? _playedStateResolver;
    private IndexData _data = new();
    private volatile bool _isReady;

    /// <summary>
    /// Initializes a new instance of the <see cref="InMemorySearchEngine"/> class.
    /// </summary>
    public InMemorySearchEngine()
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="InMemorySearchEngine"/> class.
    /// </summary>
    /// <param name="playedStateResolver">The per-user played state resolver.</param>
    internal InMemorySearchEngine(IUserPlayedStateResolver playedStateResolver)
    {
        ArgumentNullException.ThrowIfNull(playedStateResolver);
        _playedStateResolver = playedStateResolver;
    }

    /// <inheritdoc />
    public bool IsReady => _isReady;

    /// <summary>
    /// Gets or sets the maximum time a single search may spend scanning candidates.
    /// </summary>
    public TimeSpan SearchTimeout { get; set; } = TimeSpan.FromSeconds(5);

    /// <inheritdoc />
    public void Index(SearchIndexItem item)
    {
        ArgumentNullException.ThrowIfNull(item);

        try
        {
            _lock.EnterWriteLock();
            AddOrReplace(_data, item);
        }
        finally
        {
            if (_lock.IsWriteLockHeld)
            {
                _lock.ExitWriteLock();
            }
        }
    }

    /// <inheritdoc />
    public void Remove(Guid itemId)
    {
        try
        {
            _lock.EnterWriteLock();
            RemoveInternal(_data, itemId);
        }
        finally
        {
            if (_lock.IsWriteLockHeld)
            {
                _lock.ExitWriteLock();
            }
        }
    }

    /// <inheritdoc />
    public void ReplaceAll(IReadOnlyCollection<SearchIndexItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        var newData = new IndexData();
        foreach (var item in items)
        {
            ArgumentNullException.ThrowIfNull(item);
            AddOrReplace(newData, item);
        }

        try
        {
            _lock.EnterWriteLock();
            _data = newData;
        }
        finally
        {
            if (_lock.IsWriteLockHeld)
            {
                _lock.ExitWriteLock();
            }
        }
    }

    /// <inheritdoc />
    public void MarkReady()
    {
        _isReady = true;
    }

    /// <inheritdoc />
    public SearchIndexStatistics GetStatistics()
    {
        try
        {
            _lock.EnterReadLock();
            var postingEntries = _data.WordPrefixPostings.PostingEntryCount
                + _data.GenrePrefixPostings.PostingEntryCount
                + _data.TagPrefixPostings.PostingEntryCount
                + _data.TitlePrefixPostings.PostingEntryCount
                + _data.AlbumPrefixPostings.PostingEntryCount
                + _data.ArtistPrefixPostings.PostingEntryCount
                + _data.TrackPrefixPostings.PostingEntryCount
                + _data.CollectionPrefixPostings.PostingEntryCount
                + _data.CountryPrefixPostings.PostingEntryCount
                + SumPostingCounts(_data.GenrePostings)
                + SumPostingCounts(_data.TagPostings)
                + SumPostingCounts(_data.OfficialRatingPostings)
                + SumPostingCounts(_data.ActorPostings)
                + SumPostingCounts(_data.GuestStarPostings)
                + SumPostingCounts(_data.DirectorPostings)
                + SumPostingCounts(_data.StudioPostings)
                + SumPostingCounts(_data.WriterPostings)
                + SumPostingCounts(_data.ProducerPostings)
                + SumPostingCounts(_data.ComposerPostings)
                + SumPostingCounts(_data.PersonPostings)
                + SumPostingCounts(_data.TypePostings)
                + SumPostingCounts(_data.YearPostings)
                + SumPostingCounts(_data.RuntimePostings)
                + SumPostingCounts(_data.AudioLanguagePostings)
                + SumPostingCounts(_data.SubtitleLanguagePostings)
                + SumPostingCounts(_data.OriginalLanguagePostings)
                + SumPostingCounts(_data.LanguagePostings)
                + SumPostingCounts(_data.CollectionPostings)
                + SumPostingCounts(_data.CountryPostings)
                + SumPostingCounts(_data.ProviderIdPostings);

            return new SearchIndexStatistics(
                _data.ItemsByGuid.Count,
                _data.WordPrefixPostings.PrefixCount,
                _data.GenrePostings.Count,
                _data.TagPostings.Count,
                _data.ActorPostings.Count,
                _data.GuestStarPostings.Count,
                _data.DirectorPostings.Count,
                _data.WriterPostings.Count,
                _data.ProducerPostings.Count,
                _data.ComposerPostings.Count,
                _data.StudioPostings.Count,
                _data.PersonPostings.Count,
                _data.TypePostings.Count,
                _data.YearPostings.Count,
                _data.RuntimePostings.Count,
                _data.OfficialRatingPostings.Count,
                _data.CountryPostings.Count,
                _data.LanguagePostings.Count,
                _data.AlbumPostings.Count,
                _data.ArtistPostings.Count,
                _data.TrackPostings.Count,
                _data.CollectionPostings.Count,
                _data.ProviderIdPostings.Count,
                postingEntries);
        }
        finally
        {
            if (_lock.IsReadLockHeld)
            {
                _lock.ExitReadLock();
            }
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<SearchHit>> SearchAsync(
        SearchProviderQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();

        if (!_isReady)
        {
            return Task.FromResult<IReadOnlyList<SearchHit>>([]);
        }

        var parsedQuery = SearchQueryParser.Parse(query.SearchTerm);
        if (!parsedQuery.IsValid
            || (parsedQuery.TitleWords.Count == 0
                && parsedQuery.Criteria.Count == 0
                && parsedQuery.AnyGroups.Count == 0
                && parsedQuery.ExcludedTitleTerms.Count == 0
                && parsedQuery.SortField == SearchSortField.Relevance))
        {
            return Task.FromResult<IReadOnlyList<SearchHit>>([]);
        }

        var limit = query.Limit ?? DefaultLimit;
        if (limit <= 0)
        {
            return Task.FromResult<IReadOnlyList<SearchHit>>([]);
        }

        try
        {
            _lock.EnterReadLock();
            var results = SearchCore(query, parsedQuery, limit, cancellationToken);
            return Task.FromResult<IReadOnlyList<SearchHit>>(results);
        }
        finally
        {
            if (_lock.IsReadLockHeld)
            {
                _lock.ExitReadLock();
            }
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<SearchHit>> FindSimilarAsync(
        Guid sourceItemId,
        int limit,
        IReadOnlyCollection<Guid>? excludedItemIds,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!_isReady || sourceItemId == Guid.Empty || limit <= 0)
        {
            return Task.FromResult<IReadOnlyList<SearchHit>>([]);
        }

        try
        {
            _lock.EnterReadLock();
            var results = FindSimilarCore(sourceItemId, limit, excludedItemIds, cancellationToken);
            return Task.FromResult<IReadOnlyList<SearchHit>>(results);
        }
        finally
        {
            if (_lock.IsReadLockHeld)
            {
                _lock.ExitReadLock();
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _lock.Dispose();
        GC.SuppressFinalize(this);
    }

    private static float GetUserRating(SearchIndexItem item)
    {
        return TryGetUserRating(item, out var rating) ? rating : 0f;
    }

    private static bool TryGetUserRating(SearchIndexItem item, out float rating)
    {
        if (item.CommunityRating is { } communityRating
            && float.IsFinite(communityRating)
            && communityRating > 0f)
        {
            rating = Math.Min(communityRating, 10f);
            return true;
        }

        if (item.CriticRating is { } criticRating
            && float.IsFinite(criticRating)
            && criticRating > 0f)
        {
            // Jellyfin stores Rotten Tomatoes critic scores as percentages (0-100),
            // while community ratings use a 0-10 scale.
            var normalized = criticRating > 10f
                ? criticRating / 10f
                : criticRating;
            rating = Math.Min(normalized, 10f);
            return true;
        }

        rating = 0f;
        return false;
    }

    private static bool MatchesYearRange(SearchYearRange range, int year)
    {
        return (!range.MinYear.HasValue || year >= range.MinYear.Value)
            && (!range.MaxYear.HasValue || year <= range.MaxYear.Value);
    }

    private static bool MatchesRatingRange(SearchRatingRange range, float rating)
    {
        if (range.MinValue is { } min
            && (range.MinExclusive ? rating <= min : rating < min))
        {
            return false;
        }

        if (range.MaxValue is { } max
            && (range.MaxExclusive ? rating >= max : rating > max))
        {
            return false;
        }

        return true;
    }

    private static bool MatchesRuntimeRange(SearchRuntimeRange range, int minutes)
    {
        return (!range.MinMinutes.HasValue || minutes >= range.MinMinutes.Value)
            && (!range.MaxMinutes.HasValue || minutes <= range.MaxMinutes.Value);
    }

    private static HashSet<int>? ResolveCriterion(IndexData data, SearchCriterion criterion)
    {
        return criterion.Kind switch
        {
            SearchCriterionKind.Genre => ResolvePrefixPostings(data.GenrePrefixPostings, criterion.Values),
            SearchCriterionKind.Tag => ResolvePrefixPostings(data.TagPrefixPostings, criterion.Values),
            SearchCriterionKind.Actor => ResolveTextPostings(data.ActorPostings, criterion.Values),
            SearchCriterionKind.Director => ResolveTextPostings(data.DirectorPostings, criterion.Values),
            SearchCriterionKind.Studio => ResolveTextPostings(data.StudioPostings, criterion.Values),
            SearchCriterionKind.Writer => ResolveTextPostings(data.WriterPostings, criterion.Values),
            SearchCriterionKind.Producer => ResolveTextPostings(data.ProducerPostings, criterion.Values),
            SearchCriterionKind.Composer => ResolveTextPostings(data.ComposerPostings, criterion.Values),
            SearchCriterionKind.OfficialRating => ResolveUnionPostings(data.OfficialRatingPostings, criterion.Values),
            SearchCriterionKind.Type => ResolveTypePostings(data.TypePostings, criterion.Values),
            SearchCriterionKind.Year => ResolveYearPostings(data, criterion.YearRanges),
            SearchCriterionKind.Runtime => ResolveRuntimePostings(data, criterion.RuntimeRanges),
            SearchCriterionKind.Album => ResolvePrefixPostings(data.AlbumPrefixPostings, criterion.Values),
            SearchCriterionKind.Artist => ResolvePrefixPostings(data.ArtistPrefixPostings, criterion.Values),
            SearchCriterionKind.Track => ResolvePrefixPostings(data.TrackPrefixPostings, criterion.Values),
            SearchCriterionKind.Title => ResolvePrefixPostings(data.TitlePrefixPostings, criterion.Values),
            SearchCriterionKind.Country => ResolveAnyPrefixPostings(data.CountryPrefixPostings, criterion.Values),
            SearchCriterionKind.Language => ResolveUnionPostings(data.LanguagePostings, criterion.Values),
            SearchCriterionKind.AudioLanguage => ResolveUnionPostings(data.AudioLanguagePostings, criterion.Values),
            SearchCriterionKind.SubtitleLanguage => ResolveUnionPostings(data.SubtitleLanguagePostings, criterion.Values),
            SearchCriterionKind.Person => ResolveTextPostings(data.PersonPostings, criterion.Values),
            SearchCriterionKind.GuestStar => ResolveTextPostings(data.GuestStarPostings, criterion.Values),
            SearchCriterionKind.Collection => ResolvePrefixPostings(data.CollectionPrefixPostings, criterion.Values),
            SearchCriterionKind.ProviderId => ResolveUnionPostings(data.ProviderIdPostings, criterion.Values),
            _ => null
        };
    }

    private static HashSet<int>? ResolveUnionPostings(
        Dictionary<string, HashSet<int>> postings,
        IReadOnlyList<string> values)
    {
        HashSet<int>? union = null;
        foreach (var value in values)
        {
            if (!postings.TryGetValue(value, out var found))
            {
                continue;
            }

            if (values.Count == 1)
            {
                return found;
            }

            union ??= new HashSet<int>();
            union.UnionWith(found);
        }

        return union;
    }

    private static HashSet<int>? ResolveTextPostings(
        Dictionary<string, HashSet<int>> postings,
        IReadOnlyList<string> values)
    {
        HashSet<int>? intersection = null;
        foreach (var value in values)
        {
            if (!postings.TryGetValue(value, out var found))
            {
                return null;
            }

            if (intersection is null)
            {
                if (values.Count == 1)
                {
                    return found;
                }

                intersection = new HashSet<int>(found);
            }
            else
            {
                intersection.IntersectWith(found);
                if (intersection.Count == 0)
                {
                    return intersection;
                }
            }
        }

        return intersection;
    }

    private static HashSet<int>? ResolvePrefixPostings(
        PrefixPostingIndex postings,
        IReadOnlyList<string> values)
    {
        HashSet<int>? intersection = null;
        foreach (var value in values)
        {
            var queryWords = value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            HashSet<int>? valuePosting = null;

            foreach (var queryWord in queryWords)
            {
                if (!postings.TryGet(queryWord, out var found))
                {
                    return null;
                }

                if (valuePosting is null)
                {
                    if (queryWords.Length == 1)
                    {
                        valuePosting = found;
                    }
                    else
                    {
                        valuePosting = new HashSet<int>(found);
                    }
                }
                else
                {
                    valuePosting.IntersectWith(found);
                    if (valuePosting.Count == 0)
                    {
                        return valuePosting;
                    }
                }
            }

            if (valuePosting is null)
            {
                return null;
            }

            if (intersection is null)
            {
                if (values.Count == 1)
                {
                    return valuePosting;
                }

                intersection = new HashSet<int>(valuePosting);
            }
            else
            {
                intersection.IntersectWith(valuePosting);
                if (intersection.Count == 0)
                {
                    return intersection;
                }
            }
        }

        return intersection;
    }

    private static HashSet<int>? ResolveAnyPrefixPostings(
        PrefixPostingIndex postings,
        IReadOnlyList<string> values)
    {
        HashSet<int>? union = null;
        foreach (var value in values)
        {
            var queryWords = value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            HashSet<int>? valuePosting = null;
            foreach (var queryWord in queryWords)
            {
                if (!postings.TryGet(queryWord, out var found))
                {
                    valuePosting = null;
                    break;
                }

                if (valuePosting is null)
                {
                    valuePosting = queryWords.Length == 1
                        ? found
                        : new HashSet<int>(found);
                }
                else
                {
                    valuePosting.IntersectWith(found);
                    if (valuePosting.Count == 0)
                    {
                        break;
                    }
                }
            }

            if (valuePosting is not null && valuePosting.Count > 0)
            {
                union ??= [];
                union.UnionWith(valuePosting);
            }
        }

        return union;
    }

    private static HashSet<int>? ResolveTypePostings(
        Dictionary<string, HashSet<int>> postings,
        IReadOnlyList<string> values)
    {
        HashSet<int>? union = null;
        foreach (var value in values)
        {
            if (!postings.TryGetValue(value, out var found))
            {
                continue;
            }

            if (values.Count == 1)
            {
                return found;
            }

            union ??= new HashSet<int>();
            union.UnionWith(found);
        }

        return union;
    }

    private static HashSet<int>? ResolveYearPostings(IndexData data, IReadOnlyList<SearchYearRange> ranges)
    {
        HashSet<int>? union = null;
        foreach (var posting in data.YearPostings)
        {
            var matches = false;
            foreach (var range in ranges)
            {
                if (MatchesYearRange(range, posting.Key))
                {
                    matches = true;
                    break;
                }
            }

            if (!matches)
            {
                continue;
            }

            union ??= new HashSet<int>();
            union.UnionWith(posting.Value);
        }

        return union;
    }

    private static HashSet<int>? ResolveRuntimePostings(IndexData data, IReadOnlyList<SearchRuntimeRange> ranges)
    {
        HashSet<int>? union = null;
        foreach (var posting in data.RuntimePostings)
        {
            var matches = false;
            foreach (var range in ranges)
            {
                if (MatchesRuntimeRange(range, posting.Key))
                {
                    matches = true;
                    break;
                }
            }

            if (!matches)
            {
                continue;
            }

            union ??= new HashSet<int>();
            union.UnionWith(posting.Value);
        }

        return union;
    }

    private static void AddOrReplace(IndexData data, SearchIndexItem item)
    {
        RemoveInternal(data, item.ItemId);

        var words = SearchTextNormalizer.SplitWords(item.Name);
        if (words.Count == 0)
        {
            return;
        }

        var genres = NormalizeMetadataValues(item.Genres);
        var tags = NormalizeMetadataValues(item.Tags);
        var actors = NormalizeMetadataValues(item.Actors);
        var guestStars = NormalizeMetadataValues(item.GuestStars);
        var directors = NormalizeMetadataValues(item.Directors);
        var studios = NormalizeMetadataValues(item.Studios);
        var writers = NormalizeMetadataValues(item.Writers);
        var producers = NormalizeMetadataValues(item.Producers);
        var composers = NormalizeMetadataValues(item.Composers);
        var albums = NormalizeMetadataValues(item.Albums);
        var artists = NormalizeMetadataValues(item.Artists);
        var tracks = NormalizeMetadataValues(item.Tracks);
        var countries = NormalizeMetadataValues(item.ProductionLocations, SearchCriterionKind.Country);
        var audioLanguages = NormalizeMetadataValues(item.AudioLanguages, SearchCriterionKind.AudioLanguage);
        var subtitleLanguages = NormalizeMetadataValues(item.SubtitleLanguages, SearchCriterionKind.SubtitleLanguage);
        var collections = NormalizeMetadataValues(item.Collections);
        var providerIds = NormalizeProviderIds(item.ProviderIds);
        var people = CombineMetadataValues(actors, directors, writers, producers, composers, guestStars);
        var originalLanguage = NormalizeSingleMetadataValue(item.OriginalLanguage, SearchCriterionKind.Language);
        var languages = CombineLanguages(originalLanguage, audioLanguages, subtitleLanguages);
        var titleWords = words.ToArray();
        var originalTitleWords = GetWords(item.OriginalTitle);
        var sortNameWords = GetWords(item.SortName);
        var metadataWords = CollectMetadataWords(
            item.Actors,
            item.GuestStars,
            item.Directors,
            item.Studios);
        var searchWords = CollectSearchWords(
            words,
            item.OriginalTitle,
            item.SortName,
            item.Actors,
            item.GuestStars,
            item.Directors,
            item.Studios);
        var officialRating = NormalizeSingleMetadataValue(item.OfficialRating);

        var internalId = data.NextInternalId++;
        var entry = new IndexedItem(
            item,
            internalId,
            string.Join(' ', words),
            titleWords,
            originalTitleWords,
            sortNameWords,
            metadataWords,
            searchWords,
            genres,
            tags,
            actors,
            guestStars,
            directors,
            studios,
            writers,
            producers,
            composers,
            officialRating,
            albums,
            artists,
            tracks,
            countries,
            originalLanguage,
            audioLanguages,
            subtitleLanguages,
            collections,
            providerIds,
            people,
            languages);

        data.ItemsByGuid[item.ItemId] = entry;
        data.ItemsById[internalId] = entry;

        foreach (var word in searchWords)
        {
            data.WordPrefixPostings.AddWord(word, internalId);
        }

        foreach (var word in titleWords)
        {
            data.TitlePrefixPostings.AddWord(word, internalId);
        }

        AddMetadataPostings(data.GenrePostings, genres, internalId);
        AddMetadataWordPrefixPostings(data.GenrePrefixPostings, genres, internalId);
        AddMetadataPostings(data.TagPostings, tags, internalId);
        AddMetadataWordPrefixPostings(data.TagPrefixPostings, tags, internalId);
        AddMetadataPostings(data.AlbumPostings, albums, internalId);
        AddMetadataWordPrefixPostings(data.AlbumPrefixPostings, albums, internalId);
        AddMetadataPostings(data.ArtistPostings, artists, internalId);
        AddMetadataWordPrefixPostings(data.ArtistPrefixPostings, artists, internalId);
        AddMetadataPostings(data.TrackPostings, tracks, internalId);
        AddMetadataWordPrefixPostings(data.TrackPrefixPostings, tracks, internalId);
        AddNamePostings(data.ActorPostings, actors, internalId);
        AddNamePostings(data.GuestStarPostings, guestStars, internalId);
        AddNamePostings(data.PersonPostings, people, internalId);
        AddNamePostings(data.DirectorPostings, directors, internalId);
        AddNamePostings(data.StudioPostings, studios, internalId);
        AddNamePostings(data.WriterPostings, writers, internalId);
        AddNamePostings(data.ProducerPostings, producers, internalId);
        AddNamePostings(data.ComposerPostings, composers, internalId);
        AddMetadataPostings(data.CollectionPostings, collections, internalId);
        AddMetadataWordPrefixPostings(data.CollectionPrefixPostings, collections, internalId);
        AddMetadataPostings(data.CountryPostings, countries, internalId);
        AddMetadataWordPrefixPostings(data.CountryPrefixPostings, countries, internalId);
        AddMetadataPostings(data.AudioLanguagePostings, audioLanguages, internalId);
        AddMetadataPostings(data.SubtitleLanguagePostings, subtitleLanguages, internalId);
        if (originalLanguage is not null)
        {
            AddPosting(data.OriginalLanguagePostings, originalLanguage, internalId);
        }

        AddMetadataPostings(data.LanguagePostings, languages, internalId);
        AddMetadataPostings(data.ProviderIdPostings, providerIds, internalId);
        AddPosting(data.TypePostings, GetTypeKey(item.ItemType), internalId);

        if (officialRating is not null)
        {
            AddPosting(data.OfficialRatingPostings, officialRating, internalId);
        }

        if (item.ProductionYear.HasValue)
        {
            AddYearPosting(data, item.ProductionYear.Value, internalId);
        }

        if (item.RuntimeMinutes.HasValue)
        {
            AddRuntimePosting(data, item.RuntimeMinutes.Value, internalId);
        }
    }

    private static bool RemoveInternal(IndexData data, Guid itemId)
    {
        if (!data.ItemsByGuid.Remove(itemId, out var entry))
        {
            return false;
        }

        data.ItemsById.Remove(entry.InternalId);

        foreach (var word in entry.SearchWords)
        {
            data.WordPrefixPostings.RemoveWord(word, entry.InternalId);
        }

        foreach (var word in entry.TitleWords)
        {
            data.TitlePrefixPostings.RemoveWord(word, entry.InternalId);
        }

        RemoveMetadataPostings(data.GenrePostings, entry.Genres, entry.InternalId);
        RemoveMetadataWordPrefixPostings(data.GenrePrefixPostings, entry.Genres, entry.InternalId);
        RemoveMetadataPostings(data.TagPostings, entry.Tags, entry.InternalId);
        RemoveMetadataWordPrefixPostings(data.TagPrefixPostings, entry.Tags, entry.InternalId);
        RemoveMetadataPostings(data.AlbumPostings, entry.Albums, entry.InternalId);
        RemoveMetadataWordPrefixPostings(data.AlbumPrefixPostings, entry.Albums, entry.InternalId);
        RemoveMetadataPostings(data.ArtistPostings, entry.Artists, entry.InternalId);
        RemoveMetadataWordPrefixPostings(data.ArtistPrefixPostings, entry.Artists, entry.InternalId);
        RemoveMetadataPostings(data.TrackPostings, entry.Tracks, entry.InternalId);
        RemoveMetadataWordPrefixPostings(data.TrackPrefixPostings, entry.Tracks, entry.InternalId);
        RemoveNamePostings(data.ActorPostings, entry.Actors, entry.InternalId);
        RemoveNamePostings(data.GuestStarPostings, entry.GuestStars, entry.InternalId);
        RemoveNamePostings(data.PersonPostings, entry.People, entry.InternalId);
        RemoveNamePostings(data.DirectorPostings, entry.Directors, entry.InternalId);
        RemoveNamePostings(data.StudioPostings, entry.Studios, entry.InternalId);
        RemoveNamePostings(data.WriterPostings, entry.Writers, entry.InternalId);
        RemoveNamePostings(data.ProducerPostings, entry.Producers, entry.InternalId);
        RemoveNamePostings(data.ComposerPostings, entry.Composers, entry.InternalId);
        RemoveMetadataPostings(data.CollectionPostings, entry.Collections, entry.InternalId);
        RemoveMetadataWordPrefixPostings(data.CollectionPrefixPostings, entry.Collections, entry.InternalId);
        RemoveMetadataPostings(data.CountryPostings, entry.ProductionLocations, entry.InternalId);
        RemoveMetadataWordPrefixPostings(data.CountryPrefixPostings, entry.ProductionLocations, entry.InternalId);
        RemoveMetadataPostings(data.AudioLanguagePostings, entry.AudioLanguages, entry.InternalId);
        RemoveMetadataPostings(data.SubtitleLanguagePostings, entry.SubtitleLanguages, entry.InternalId);
        if (entry.OriginalLanguage is not null)
        {
            RemovePosting(data.OriginalLanguagePostings, entry.OriginalLanguage, entry.InternalId);
        }

        RemoveMetadataPostings(data.LanguagePostings, entry.Languages, entry.InternalId);
        RemoveMetadataPostings(data.ProviderIdPostings, entry.ProviderIds, entry.InternalId);
        RemovePosting(data.TypePostings, GetTypeKey(entry.Item.ItemType), entry.InternalId);

        if (entry.OfficialRating is not null)
        {
            RemovePosting(data.OfficialRatingPostings, entry.OfficialRating, entry.InternalId);
        }

        if (entry.Item.ProductionYear.HasValue)
        {
            RemoveYearPosting(data, entry.Item.ProductionYear.Value, entry.InternalId);
        }

        if (entry.Item.RuntimeMinutes.HasValue)
        {
            RemoveRuntimePosting(data, entry.Item.RuntimeMinutes.Value, entry.InternalId);
        }

        return true;
    }

    private static void AddPosting(
        Dictionary<string, HashSet<int>> postings,
        string key,
        int internalId)
    {
        if (!postings.TryGetValue(key, out var set))
        {
            set = [];
            postings[key] = set;
        }

        set.Add(internalId);
    }

    private static void RemovePosting(
        Dictionary<string, HashSet<int>> postings,
        string key,
        int internalId)
    {
        if (!postings.TryGetValue(key, out var set))
        {
            return;
        }

        set.Remove(internalId);
        if (set.Count == 0)
        {
            postings.Remove(key);
        }
    }

    private static void AddMetadataPostings(
        Dictionary<string, HashSet<int>> postings,
        IReadOnlyList<string> values,
        int internalId)
    {
        foreach (var value in values)
        {
            AddPosting(postings, value, internalId);
        }
    }

    private static void RemoveMetadataPostings(
        Dictionary<string, HashSet<int>> postings,
        IReadOnlyList<string> values,
        int internalId)
    {
        foreach (var value in values)
        {
            RemovePosting(postings, value, internalId);
        }
    }

    private static void AddMetadataWordPrefixPostings(
        PrefixPostingIndex postings,
        IReadOnlyList<string> values,
        int internalId)
    {
        foreach (var value in values)
        {
            foreach (var word in value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                postings.AddWord(word, internalId);
            }
        }
    }

    private static void RemoveMetadataWordPrefixPostings(
        PrefixPostingIndex postings,
        IReadOnlyList<string> values,
        int internalId)
    {
        foreach (var value in values)
        {
            foreach (var word in value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                postings.RemoveWord(word, internalId);
            }
        }
    }

    private static void AddNamePostings(
        Dictionary<string, HashSet<int>> postings,
        IReadOnlyList<string> values,
        int internalId)
    {
        foreach (var value in values)
        {
            AddPosting(postings, value, internalId);
            foreach (var word in value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                AddPosting(postings, word, internalId);
            }
        }
    }

    private static void RemoveNamePostings(
        Dictionary<string, HashSet<int>> postings,
        IReadOnlyList<string> values,
        int internalId)
    {
        foreach (var value in values)
        {
            RemovePosting(postings, value, internalId);
            foreach (var word in value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                RemovePosting(postings, word, internalId);
            }
        }
    }

    private static void AddYearPosting(IndexData data, int year, int internalId)
    {
        if (!data.YearPostings.TryGetValue(year, out var set))
        {
            set = [];
            data.YearPostings[year] = set;
        }

        set.Add(internalId);
    }

    private static void RemoveYearPosting(IndexData data, int year, int internalId)
    {
        if (!data.YearPostings.TryGetValue(year, out var set))
        {
            return;
        }

        set.Remove(internalId);
        if (set.Count == 0)
        {
            data.YearPostings.Remove(year);
        }
    }

    private static void AddRuntimePosting(IndexData data, int minutes, int internalId)
    {
        if (!data.RuntimePostings.TryGetValue(minutes, out var set))
        {
            set = [];
            data.RuntimePostings[minutes] = set;
        }

        set.Add(internalId);
    }

    private static void RemoveRuntimePosting(IndexData data, int minutes, int internalId)
    {
        if (!data.RuntimePostings.TryGetValue(minutes, out var set))
        {
            return;
        }

        set.Remove(internalId);
        if (set.Count == 0)
        {
            data.RuntimePostings.Remove(minutes);
        }
    }

    private static string? NormalizeSingleMetadataValue(
        string? value,
        SearchCriterionKind kind = SearchCriterionKind.OfficialRating)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var words = SearchTextNormalizer.SplitWords(value);
        return words.Count == 0
            ? null
            : SearchMetadataAliases.NormalizeValue(
                kind,
                string.Join(' ', words));
    }

    private static string[] CombineMetadataValues(params IReadOnlyList<string>[] valueSets)
    {
        var combined = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var values in valueSets)
        {
            foreach (var value in values)
            {
                if (seen.Add(value))
                {
                    combined.Add(value);
                }
            }
        }

        return combined.ToArray();
    }

    private static string[] CombineLanguages(
        string? originalLanguage,
        IReadOnlyList<string> audioLanguages,
        IReadOnlyList<string> subtitleLanguages)
    {
        var combined = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (originalLanguage is not null && seen.Add(originalLanguage))
        {
            combined.Add(originalLanguage);
        }

        foreach (var language in audioLanguages)
        {
            if (seen.Add(language))
            {
                combined.Add(language);
            }
        }

        foreach (var language in subtitleLanguages)
        {
            if (seen.Add(language))
            {
                combined.Add(language);
            }
        }

        return combined.ToArray();
    }

    private static string[] NormalizeProviderIds(IReadOnlyDictionary<string, string>? providerIds)
    {
        if (providerIds is null || providerIds.Count == 0)
        {
            return [];
        }

        var normalized = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var pair in providerIds)
        {
            if (string.IsNullOrWhiteSpace(pair.Key) || string.IsNullOrWhiteSpace(pair.Value))
            {
                continue;
            }

            var keyBuilder = new StringBuilder();
            foreach (var character in pair.Key.Trim())
            {
                if (char.IsLetterOrDigit(character))
                {
                    keyBuilder.Append(char.ToLowerInvariant(character));
                }
            }

            var valueWords = SearchTextNormalizer.SplitWords(pair.Value);
            if (keyBuilder.Length == 0 || valueWords.Count != 1)
            {
                continue;
            }

            var value = keyBuilder + ":" + valueWords[0];
            if (seen.Add(value))
            {
                normalized.Add(value);
            }
        }

        return normalized.ToArray();
    }

    private static string[] GetWords(string? text)
    {
        return string.IsNullOrWhiteSpace(text)
            ? []
            : SearchTextNormalizer.SplitWords(text).ToArray();
    }

    private static string[] CollectMetadataWords(
        IReadOnlyList<string> actors,
        IReadOnlyList<string> guestStars,
        IReadOnlyList<string> directors,
        IReadOnlyList<string> studios)
    {
        var words = new HashSet<string>(StringComparer.Ordinal);
        foreach (var value in actors)
        {
            AddWords(words, value);
        }

        foreach (var value in guestStars)
        {
            AddWords(words, value);
        }

        foreach (var value in directors)
        {
            AddWords(words, value);
        }

        foreach (var value in studios)
        {
            AddWords(words, value);
        }

        return words.ToArray();
    }

    private static string[] NormalizeMetadataValues(IReadOnlyList<string> values)
    {
        return NormalizeMetadataValues(values, kind: null);
    }

    private static string[] NormalizeMetadataValues(
        IReadOnlyList<string> values,
        SearchCriterionKind? kind)
    {
        var normalized = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var value in values)
        {
            var words = SearchTextNormalizer.SplitWords(value);
            if (words.Count == 0)
            {
                continue;
            }

            var phrase = string.Join(' ', words);
            if (kind.HasValue)
            {
                phrase = SearchMetadataAliases.NormalizeValue(kind.Value, phrase);
            }

            if (seen.Add(phrase))
            {
                normalized.Add(phrase);
            }
        }

        return normalized.ToArray();
    }

    private static string[] CollectSearchWords(
        IReadOnlyList<string> titleWords,
        string? originalTitle,
        string? sortName,
        IReadOnlyList<string> actors,
        IReadOnlyList<string> guestStars,
        IReadOnlyList<string> directors,
        IReadOnlyList<string> studios)
    {
        var words = new HashSet<string>(titleWords, StringComparer.Ordinal);
        AddWords(words, originalTitle);
        AddWords(words, sortName);

        foreach (var actor in actors)
        {
            AddWords(words, actor);
        }

        foreach (var guestStar in guestStars)
        {
            AddWords(words, guestStar);
        }

        foreach (var director in directors)
        {
            AddWords(words, director);
        }

        foreach (var studio in studios)
        {
            AddWords(words, studio);
        }

        return words.ToArray();
    }

    private static void AddWords(HashSet<string> words, string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        foreach (var word in SearchTextNormalizer.SplitWords(text))
        {
            words.Add(word);
        }
    }

    private static bool RequiresPlayedState(ParsedSearchQuery parsedQuery)
    {
        foreach (var criterion in parsedQuery.Criteria)
        {
            if (criterion.Kind == SearchCriterionKind.Seen)
            {
                return true;
            }
        }

        foreach (var group in parsedQuery.AnyGroups)
        {
            foreach (var criterion in group.Criteria)
            {
                if (criterion.Kind == SearchCriterionKind.Seen)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool MatchesNegatedCriteria(
        IndexedItem entry,
        IReadOnlyList<SearchCriterion> criteria,
        IReadOnlyDictionary<Guid, bool>? playedStates)
    {
        foreach (var criterion in criteria)
        {
            if (MatchesExcludedCriterion(entry, criterion, playedStates))
            {
                return false;
            }
        }

        return true;
    }

    private static bool MatchesAnyGroups(
        IndexedItem entry,
        IReadOnlyList<SearchCriterionGroup> groups,
        IReadOnlyDictionary<Guid, bool>? playedStates)
    {
        foreach (var group in groups)
        {
            var matched = false;
            foreach (var criterion in group.Criteria)
            {
                if (MatchesCriterion(entry, criterion, playedStates))
                {
                    matched = true;
                    break;
                }
            }

            if (!matched)
            {
                return false;
            }
        }

        return true;
    }

    private static bool MatchesCriterion(
        IndexedItem entry,
        SearchCriterion criterion,
        IReadOnlyDictionary<Guid, bool>? playedStates)
    {
        return criterion.IsNegated
            ? !MatchesExcludedCriterion(entry, criterion, playedStates)
            : MatchesPositiveCriterion(entry, criterion, playedStates);
    }

    private static bool MatchesPositiveCriterion(
        IndexedItem entry,
        SearchCriterion criterion,
        IReadOnlyDictionary<Guid, bool>? playedStates)
    {
        return criterion.Kind switch
        {
            SearchCriterionKind.Genre => MatchesAllPrefixValues(entry.Genres, criterion.Values),
            SearchCriterionKind.Tag => MatchesAllPrefixValues(entry.Tags, criterion.Values),
            SearchCriterionKind.Actor => MatchesAllNames(entry.Actors, criterion.Values),
            SearchCriterionKind.Director => MatchesAllNames(entry.Directors, criterion.Values),
            SearchCriterionKind.Studio => MatchesAllNames(entry.Studios, criterion.Values),
            SearchCriterionKind.Writer => MatchesAllNames(entry.Writers, criterion.Values),
            SearchCriterionKind.Producer => MatchesAllNames(entry.Producers, criterion.Values),
            SearchCriterionKind.Composer => MatchesAllNames(entry.Composers, criterion.Values),
            SearchCriterionKind.OfficialRating => entry.OfficialRating is not null
                && ContainsValue(criterion.Values, entry.OfficialRating),
            SearchCriterionKind.Type => ContainsValue(criterion.Values, GetTypeKey(entry.Item.ItemType)),
            SearchCriterionKind.Year => entry.Item.ProductionYear.HasValue
                && MatchesAnyYearRange(criterion.YearRanges, entry.Item.ProductionYear.Value),
            SearchCriterionKind.Rating => TryGetUserRating(entry.Item, out var rating)
                && MatchesAnyRatingRange(criterion.RatingRanges, rating),
            SearchCriterionKind.Runtime => entry.Item.RuntimeMinutes.HasValue
                && MatchesAnyRuntimeRange(criterion.RuntimeRanges, entry.Item.RuntimeMinutes.Value),
            SearchCriterionKind.Album => MatchesAllPrefixValues(entry.Albums, criterion.Values),
            SearchCriterionKind.Artist => MatchesAllPrefixValues(entry.Artists, criterion.Values),
            SearchCriterionKind.Track => MatchesAllPrefixValues(entry.Tracks, criterion.Values),
            SearchCriterionKind.Title => MatchesAllTitlePrefixValues(entry.TitleWords, criterion.Values),
            SearchCriterionKind.Country => ContainsAnyPrefixValue(entry.ProductionLocations, criterion.Values),
            SearchCriterionKind.Language => MatchesAnyLanguage(entry, criterion.Values),
            SearchCriterionKind.AudioLanguage => ContainsAnyValue(entry.AudioLanguages, criterion.Values),
            SearchCriterionKind.SubtitleLanguage => ContainsAnyValue(entry.SubtitleLanguages, criterion.Values),
            SearchCriterionKind.Person => MatchesAllNames(entry.People, criterion.Values),
            SearchCriterionKind.GuestStar => MatchesAllNames(entry.GuestStars, criterion.Values),
            SearchCriterionKind.Collection => MatchesAllPrefixValues(entry.Collections, criterion.Values),
            SearchCriterionKind.ProviderId => ContainsAnyValue(entry.ProviderIds, criterion.Values),
            SearchCriterionKind.Seen => MatchesSeenCriterion(entry, criterion, playedStates),
            _ => false
        };
    }

    private static bool MatchesExcludedCriterion(
        IndexedItem entry,
        SearchCriterion criterion,
        IReadOnlyDictionary<Guid, bool>? playedStates)
    {
        return criterion.Kind switch
        {
            SearchCriterionKind.Genre => ContainsAnyPrefixValue(entry.Genres, criterion.Values),
            SearchCriterionKind.Tag => ContainsAnyPrefixValue(entry.Tags, criterion.Values),
            SearchCriterionKind.Actor => ContainsAnyName(entry.Actors, criterion.Values),
            SearchCriterionKind.Director => ContainsAnyName(entry.Directors, criterion.Values),
            SearchCriterionKind.Studio => ContainsAnyName(entry.Studios, criterion.Values),
            SearchCriterionKind.Writer => ContainsAnyName(entry.Writers, criterion.Values),
            SearchCriterionKind.Producer => ContainsAnyName(entry.Producers, criterion.Values),
            SearchCriterionKind.Composer => ContainsAnyName(entry.Composers, criterion.Values),
            SearchCriterionKind.OfficialRating => entry.OfficialRating is not null
                && ContainsValue(criterion.Values, entry.OfficialRating),
            SearchCriterionKind.Type => ContainsValue(criterion.Values, GetTypeKey(entry.Item.ItemType)),
            SearchCriterionKind.Year => entry.Item.ProductionYear.HasValue
                && MatchesAnyYearRange(criterion.YearRanges, entry.Item.ProductionYear.Value),
            SearchCriterionKind.Rating => TryGetUserRating(entry.Item, out var rating)
                && MatchesAnyRatingRange(criterion.RatingRanges, rating),
            SearchCriterionKind.Runtime => entry.Item.RuntimeMinutes.HasValue
                && MatchesAnyRuntimeRange(criterion.RuntimeRanges, entry.Item.RuntimeMinutes.Value),
            SearchCriterionKind.Album => ContainsAnyPrefixValue(entry.Albums, criterion.Values),
            SearchCriterionKind.Artist => ContainsAnyPrefixValue(entry.Artists, criterion.Values),
            SearchCriterionKind.Track => ContainsAnyPrefixValue(entry.Tracks, criterion.Values),
            SearchCriterionKind.Title => ContainsAnyTitlePrefixValue(entry.TitleWords, criterion.Values),
            SearchCriterionKind.Country => ContainsAnyPrefixValue(entry.ProductionLocations, criterion.Values),
            SearchCriterionKind.Language => MatchesAnyLanguage(entry, criterion.Values),
            SearchCriterionKind.AudioLanguage => ContainsAnyValue(entry.AudioLanguages, criterion.Values),
            SearchCriterionKind.SubtitleLanguage => ContainsAnyValue(entry.SubtitleLanguages, criterion.Values),
            SearchCriterionKind.Person => ContainsAnyName(entry.People, criterion.Values),
            SearchCriterionKind.GuestStar => ContainsAnyName(entry.GuestStars, criterion.Values),
            SearchCriterionKind.Collection => ContainsAnyPrefixValue(entry.Collections, criterion.Values),
            SearchCriterionKind.ProviderId => ContainsAnyValue(entry.ProviderIds, criterion.Values),
            SearchCriterionKind.Seen => MatchesSeenCriterion(entry, criterion, playedStates),
            _ => false
        };
    }

    private static bool MatchesSeenCriterion(
        IndexedItem entry,
        SearchCriterion criterion,
        IReadOnlyDictionary<Guid, bool>? playedStates)
    {
        if (playedStates is null)
        {
            return false;
        }

        var played = playedStates.TryGetValue(entry.Item.ItemId, out var isPlayed) && isPlayed;
        foreach (var value in criterion.Values)
        {
            if ((value == "true" && played) || (value == "false" && !played))
            {
                return true;
            }
        }

        return false;
    }

    private static bool MatchesAnyRuntimeRange(IReadOnlyList<SearchRuntimeRange> ranges, int minutes)
    {
        foreach (var range in ranges)
        {
            if (MatchesRuntimeRange(range, minutes))
            {
                return true;
            }
        }

        return false;
    }

    private static bool MatchesAllTitlePrefixValues(
        IReadOnlyList<string> titleWords,
        IReadOnlyList<string> criterionValues)
    {
        foreach (var criterionValue in criterionValues)
        {
            if (!ContainsTitlePrefixPhrase(titleWords, criterionValue))
            {
                return false;
            }
        }

        return true;
    }

    private static bool ContainsAnyTitlePrefixValue(
        IReadOnlyList<string> titleWords,
        IReadOnlyList<string> criterionValues)
    {
        foreach (var criterionValue in criterionValues)
        {
            if (ContainsTitlePrefixPhrase(titleWords, criterionValue))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsTitlePrefixPhrase(
        IReadOnlyList<string> titleWords,
        string queryPhrase)
    {
        var queryWords = queryPhrase.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        foreach (var queryWord in queryWords)
        {
            var matched = false;
            foreach (var titleWord in titleWords)
            {
                if (titleWord.StartsWith(queryWord, StringComparison.Ordinal))
                {
                    matched = true;
                    break;
                }
            }

            if (!matched)
            {
                return false;
            }
        }

        return true;
    }

    private static bool MatchesAllNames(
        IReadOnlyList<string> itemValues,
        IReadOnlyList<string> criterionValues)
    {
        foreach (var criterionValue in criterionValues)
        {
            if (!ContainsAnyName(itemValues, [criterionValue]))
            {
                return false;
            }
        }

        return true;
    }

    private static bool ContainsValue(IReadOnlyList<string> values, string value)
    {
        foreach (var candidate in values)
        {
            if (string.Equals(candidate, value, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsAnyValue(IReadOnlyList<string> values, IReadOnlyList<string> expectedValues)
    {
        foreach (var expected in expectedValues)
        {
            if (ContainsValue(values, expected))
            {
                return true;
            }
        }

        return false;
    }

    private static bool MatchesAnyLanguage(IndexedItem entry, IReadOnlyList<string> values)
    {
        if (ContainsAnyValue(entry.AudioLanguages, values)
            || ContainsAnyValue(entry.SubtitleLanguages, values))
        {
            return true;
        }

        return entry.OriginalLanguage is not null
            && ContainsValue(values, entry.OriginalLanguage);
    }

    private static string GetTypeKey(BaseItemKind itemType)
    {
        return itemType.ToString().ToLowerInvariant();
    }

    private static bool MatchesAnyYearRange(IReadOnlyList<SearchYearRange> ranges, int year)
    {
        foreach (var range in ranges)
        {
            if (MatchesYearRange(range, year))
            {
                return true;
            }
        }

        return false;
    }

    private static bool MatchesAnyRatingRange(IReadOnlyList<SearchRatingRange> ranges, float rating)
    {
        foreach (var range in ranges)
        {
            if (MatchesRatingRange(range, rating))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsAnyPrefixValue(
        IReadOnlyList<string> itemValues,
        IReadOnlyList<string> criterionValues)
    {
        foreach (var criterionValue in criterionValues)
        {
            if (ContainsPrefixPhrase(itemValues, criterionValue))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsPrefixPhrase(
        IReadOnlyList<string> itemValues,
        string queryPhrase)
    {
        var queryWords = queryPhrase.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        foreach (var itemValue in itemValues)
        {
            var itemWords = itemValue.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var matchesAll = true;

            foreach (var queryWord in queryWords)
            {
                var matched = false;
                foreach (var itemWord in itemWords)
                {
                    if (itemWord.StartsWith(queryWord, StringComparison.Ordinal))
                    {
                        matched = true;
                        break;
                    }
                }

                if (!matched)
                {
                    matchesAll = false;
                    break;
                }
            }

            if (matchesAll)
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsAnyName(
        IReadOnlyList<string> itemValues,
        IReadOnlyList<string> criterionValues)
    {
        foreach (var criterionValue in criterionValues)
        {
            foreach (var itemValue in itemValues)
            {
                if (string.Equals(itemValue, criterionValue, StringComparison.Ordinal))
                {
                    return true;
                }

                foreach (var word in itemValue.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    if (string.Equals(word, criterionValue, StringComparison.Ordinal))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    private static bool MatchesNegatedTitleTerms(
        IndexedItem entry,
        IReadOnlyList<string> excludedTerms)
    {
        foreach (var excludedTerm in excludedTerms)
        {
            var termWords = excludedTerm.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var matchesAll = true;

            foreach (var termWord in termWords)
            {
                var matched = false;
                foreach (var searchWord in entry.SearchWords)
                {
                    if (searchWord.StartsWith(termWord, StringComparison.Ordinal))
                    {
                        matched = true;
                        break;
                    }
                }

                if (!matched)
                {
                    matchesAll = false;
                    break;
                }
            }

            if (matchesAll)
            {
                return false;
            }
        }

        return true;
    }

    private static bool MatchesPositiveCriteria(
        IndexedItem entry,
        IReadOnlyList<SearchCriterion> criteria,
        IReadOnlyDictionary<Guid, bool>? playedStates)
    {
        foreach (var criterion in criteria)
        {
            if (!MatchesPositiveCriterion(entry, criterion, playedStates))
            {
                return false;
            }
        }

        return true;
    }

    private static bool MatchesTitlePhrases(
        IndexedItem entry,
        IReadOnlyList<IReadOnlyList<string>> phrases)
    {
        foreach (var phrase in phrases)
        {
            if (!ContainsPhrase(entry.TitleWords, phrase)
                && !ContainsPhrase(entry.OriginalTitleWords, phrase)
                && !ContainsPhrase(entry.SortNameWords, phrase))
            {
                return false;
            }
        }

        return true;
    }

    private static bool ContainsPhrase(
        IReadOnlyList<string> words,
        IReadOnlyList<string> phrase)
    {
        if (phrase.Count == 0 || words.Count < phrase.Count)
        {
            return false;
        }

        for (var start = 0; start <= words.Count - phrase.Count; start++)
        {
            var matched = true;
            for (var offset = 0; offset < phrase.Count; offset++)
            {
                if (!string.Equals(
                        words[start + offset],
                        phrase[offset],
                        StringComparison.Ordinal))
                {
                    matched = false;
                    break;
                }
            }

            if (matched)
            {
                return true;
            }
        }

        return false;
    }

    private static bool MatchesAllPrefixValues(
        IReadOnlyList<string> itemValues,
        IReadOnlyList<string> criterionValues)
    {
        foreach (var criterionValue in criterionValues)
        {
            if (!ContainsPrefixPhrase(itemValues, criterionValue))
            {
                return false;
            }
        }

        return true;
    }

    private static long SumPostingCounts(Dictionary<string, HashSet<int>> postings)
    {
        long total = 0;
        foreach (var set in postings.Values)
        {
            total += set.Count;
        }

        return total;
    }

    private static long SumPostingCounts(SortedDictionary<int, HashSet<int>> postings)
    {
        long total = 0;
        foreach (var set in postings.Values)
        {
            total += set.Count;
        }

        return total;
    }

    private static bool MatchesFilters(SearchIndexItem item, SearchProviderQuery query)
    {
        var includeEpisodes = Plugin.Instance?.Configuration?.IncludeEpisodes ?? false;
        if (item.ItemType == BaseItemKind.Episode && !includeEpisodes)
        {
            return false;
        }

        if (query.IncludeItemTypes.Length > 0)
        {
            if (!query.IncludeItemTypes.Contains(item.ItemType))
            {
                return false;
            }
        }
        else if (query.ExcludeItemTypes.Length > 0 && query.ExcludeItemTypes.Contains(item.ItemType))
        {
            return false;
        }

        if (query.MediaTypes.Length > 0 && !query.MediaTypes.Contains(item.MediaType))
        {
            return false;
        }

        if (query.ParentId.HasValue
            && query.ParentId.Value != Guid.Empty
            && !item.AncestorIds.Contains(query.ParentId.Value))
        {
            return false;
        }

        return true;
    }

    private static float Score(
        IndexedItem entry,
        string normalizedQuery,
        IReadOnlyList<string> queryWords)
    {
        if (string.Equals(entry.NormalizedTitle, normalizedQuery, StringComparison.Ordinal))
        {
            return ExactTitleScore;
        }

        if (entry.NormalizedOriginalTitle is not null
            && string.Equals(entry.NormalizedOriginalTitle, normalizedQuery, StringComparison.Ordinal))
        {
            return ExactOriginalTitleScore;
        }

        if (entry.NormalizedSortName is not null
            && string.Equals(entry.NormalizedSortName, normalizedQuery, StringComparison.Ordinal))
        {
            return ExactSortNameScore;
        }

        if (entry.NormalizedTitle.StartsWith(normalizedQuery, StringComparison.Ordinal))
        {
            return TitlePrefixScore;
        }

        if (entry.NormalizedOriginalTitle is not null
            && entry.NormalizedOriginalTitle.StartsWith(normalizedQuery, StringComparison.Ordinal))
        {
            return OriginalTitlePrefixScore;
        }

        if (entry.NormalizedSortName is not null
            && entry.NormalizedSortName.StartsWith(normalizedQuery, StringComparison.Ordinal))
        {
            return SortNamePrefixScore;
        }

        var score = GeneralScoreBase;
        foreach (var queryWord in queryWords)
        {
            score += BestWordScore(entry, queryWord);
        }

        return score;
    }

    private static float BestWordScore(IndexedItem entry, string queryWord)
    {
        var best = float.NegativeInfinity;
        foreach (var (words, fieldBonus) in new (IReadOnlyList<string> Words, float Bonus)[]
        {
            (entry.TitleWords, 0f),
            (entry.OriginalTitleWords, OriginalTitleWordBonus),
            (entry.SortNameWords, SortNameWordBonus),
            (entry.MetadataWords, MetadataWordBonus)
        })
        {
            var bestIndex = int.MaxValue;
            var exactMatch = false;
            for (var index = 0; index < words.Count; index++)
            {
                var word = words[index];
                if (!word.StartsWith(queryWord, StringComparison.Ordinal))
                {
                    continue;
                }

                if (index < bestIndex)
                {
                    bestIndex = index;
                }

                if (string.Equals(word, queryWord, StringComparison.Ordinal))
                {
                    exactMatch = true;
                }
            }

            if (bestIndex == int.MaxValue)
            {
                continue;
            }

            var candidate = fieldBonus
                + (exactMatch ? ExactWordBonus : 0f)
                + (bestIndex == 0
                    ? FirstWordBonus
                    : -Math.Min(bestIndex, 20) * WordPositionPenalty);
            if (candidate > best)
            {
                best = candidate;
            }
        }

        return float.IsNegativeInfinity(best) ? 0f : best;
    }

    private IReadOnlyList<SearchHit> FindSimilarCore(
        Guid sourceItemId,
        int limit,
        IReadOnlyCollection<Guid>? excludedItemIds,
        CancellationToken cancellationToken)
    {
        if (!_data.ItemsByGuid.TryGetValue(sourceItemId, out var source))
        {
            return [];
        }

        var excluded = excludedItemIds is null
            ? new HashSet<Guid>()
            : new HashSet<Guid>(excludedItemIds);
        excluded.Add(sourceItemId);

        var scores = new Dictionary<int, float>();
        AddSimilarityFeature(scores, source.Genres, _data.GenrePostings, SimilarGenreWeight, source.InternalId, cancellationToken);
        AddSimilarityFeature(scores, source.Tags, _data.TagPostings, SimilarTagWeight, source.InternalId, cancellationToken);
        AddSimilarityFeature(scores, source.Studios, _data.StudioPostings, SimilarStudioWeight, source.InternalId, cancellationToken);
        AddSimilarityFeature(scores, source.Directors, _data.DirectorPostings, SimilarDirectorWeight, source.InternalId, cancellationToken);
        AddSimilarityFeature(scores, source.Actors, _data.ActorPostings, SimilarActorWeight, source.InternalId, cancellationToken);
        AddSimilarityFeature(scores, source.GuestStars, _data.GuestStarPostings, SimilarGuestStarWeight, source.InternalId, cancellationToken);
        AddSimilarityFeature(scores, source.Writers, _data.WriterPostings, SimilarWriterWeight, source.InternalId, cancellationToken);
        AddSimilarityFeature(scores, source.Producers, _data.ProducerPostings, SimilarProducerWeight, source.InternalId, cancellationToken);
        AddSimilarityFeature(scores, source.Composers, _data.ComposerPostings, SimilarComposerWeight, source.InternalId, cancellationToken);
        AddSimilarityFeature(scores, source.Collections, _data.CollectionPostings, SimilarCollectionWeight, source.InternalId, cancellationToken);
        AddSimilarityFeature(scores, source.ProductionLocations, _data.CountryPostings, SimilarCountryWeight, source.InternalId, cancellationToken);
        AddSimilarityFeature(scores, source.Languages, _data.LanguagePostings, SimilarLanguageWeight, source.InternalId, cancellationToken);
        AddSimilarityFeature(scores, source.Albums, _data.AlbumPostings, SimilarAlbumWeight, source.InternalId, cancellationToken);
        AddSimilarityFeature(scores, source.Artists, _data.ArtistPostings, SimilarArtistWeight, source.InternalId, cancellationToken);
        AddSimilarityFeature(scores, source.Tracks, _data.TrackPostings, SimilarTrackWeight, source.InternalId, cancellationToken);

        if (scores.Count == 0)
        {
            return [];
        }

        var stopwatch = Stopwatch.StartNew();
        var timeout = SearchTimeout;
        var candidates = new List<SimilarHit>(scores.Count);
        foreach (var pair in scores)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (timeout <= TimeSpan.Zero || stopwatch.Elapsed >= timeout)
            {
                throw new TimeoutException("Similar item lookup exceeded the configured time budget.");
            }

            if (!_data.ItemsById.TryGetValue(pair.Key, out var candidate))
            {
                continue;
            }

            if (!AreCompatibleSimilarItemTypes(source.Item.ItemType, candidate.Item.ItemType)
                || excluded.Contains(candidate.Item.ItemId))
            {
                continue;
            }

            if (pair.Value < SimilarMinimumScore)
            {
                continue;
            }

            var score = pair.Value + GetSimilarityRecencyBonus(source.Item, candidate.Item);
            candidates.Add(new SimilarHit(
                candidate.Item.ItemId,
                score,
                GetUserRating(candidate.Item),
                candidate.NormalizedTitle));
        }

        candidates.Sort(CompareSimilarHits);
        var resultCount = Math.Min(limit, candidates.Count);
        var results = new List<SearchHit>(resultCount);
        for (var index = 0; index < resultCount; index++)
        {
            var candidate = candidates[index];
            results.Add(new SearchHit(candidate.ItemId, candidate.Score));
        }

        return results;
    }

    private IReadOnlyList<SearchHit> SearchCore(
        SearchProviderQuery query,
        ParsedSearchQuery parsedQuery,
        int limit,
        CancellationToken cancellationToken)
    {
        var constraints = new List<HashSet<int>>(
            parsedQuery.TitleWords.Count + parsedQuery.Criteria.Count);
        var positiveCriteria = new List<SearchCriterion>();
        var negatedCriteria = new List<SearchCriterion>();

        foreach (var titleWord in parsedQuery.TitleWords)
        {
            if (!_data.WordPrefixPostings.TryGet(titleWord, out var posting))
            {
                return [];
            }

            constraints.Add(posting);
        }

        foreach (var criterion in parsedQuery.Criteria)
        {
            if (criterion.IsNegated)
            {
                negatedCriteria.Add(criterion);
                continue;
            }

            if (criterion.Kind is SearchCriterionKind.Rating or SearchCriterionKind.Seen)
            {
                positiveCriteria.Add(criterion);
                continue;
            }

            var posting = ResolveCriterion(_data, criterion);
            if (posting is null || posting.Count == 0)
            {
                return [];
            }

            positiveCriteria.Add(criterion);
            constraints.Add(posting);
        }

        var hasConstraints = constraints.Count > 0;
        var smallestIndex = 0;
        if (hasConstraints)
        {
            for (var index = 1; index < constraints.Count; index++)
            {
                if (constraints[index].Count < constraints[smallestIndex].Count)
                {
                    smallestIndex = index;
                }
            }
        }

        var normalizedQuery = string.Join(' ', parsedQuery.TitleWords);
        var isRandom = parsedQuery.SortField == SearchSortField.Random;
        var explicitSort = parsedQuery.SortField is not (SearchSortField.Relevance or SearchSortField.Random);
        var desiredComparer = Comparer<RankedHit>.Create(
            (left, right) => CompareRankedHits(left, right, parsedQuery));
        var worstFirstComparer = Comparer<RankedHit>.Create(
            (left, right) => desiredComparer.Compare(right, left));
        var candidates = isRandom
            ? null
            : new PriorityQueue<RankedHit, RankedHit>(worstFirstComparer);
        var randomCandidates = isRandom
            ? new List<RankedHit>(Math.Min(limit, _data.ItemsById.Count))
            : null;
        var randomMatchCount = 0;
        var stopwatch = Stopwatch.StartNew();
        var timeout = SearchTimeout;
        IEnumerable<int> candidateIds = hasConstraints
            ? constraints[smallestIndex]
            : _data.ItemsById.Keys;
        IReadOnlyDictionary<Guid, bool>? playedStates = null;
        if (RequiresPlayedState(parsedQuery))
        {
            if (_playedStateResolver is null
                || query.UserId is not { } userId
                || userId == Guid.Empty)
            {
                return [];
            }

            var candidateItemIds = new List<Guid>();
            foreach (var internalId in candidateIds)
            {
                if (_data.ItemsById.TryGetValue(internalId, out var candidate))
                {
                    candidateItemIds.Add(candidate.Item.ItemId);
                }
            }

            playedStates = _playedStateResolver.GetPlayedStates(
                userId,
                candidateItemIds,
                cancellationToken);
            if (playedStates is null)
            {
                return [];
            }
        }

        foreach (var internalId in candidateIds)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (timeout <= TimeSpan.Zero || stopwatch.Elapsed >= timeout)
            {
                throw new TimeoutException("Search exceeded the configured time budget.");
            }

            if (hasConstraints)
            {
                var matchesAllConstraints = true;
                for (var index = 0; index < constraints.Count; index++)
                {
                    if (index != smallestIndex && !constraints[index].Contains(internalId))
                    {
                        matchesAllConstraints = false;
                        break;
                    }
                }

                if (!matchesAllConstraints)
                {
                    continue;
                }
            }

            if (!_data.ItemsById.TryGetValue(internalId, out var entry))
            {
                continue;
            }

            if (!MatchesTitlePhrases(entry, parsedQuery.TitlePhrases)
                || !MatchesPositiveCriteria(entry, positiveCriteria, playedStates)
                || !MatchesNegatedCriteria(entry, negatedCriteria, playedStates)
                || !MatchesAnyGroups(entry, parsedQuery.AnyGroups, playedStates)
                || !MatchesNegatedTitleTerms(entry, parsedQuery.ExcludedTitleTerms)
                || !MatchesFilters(entry.Item, query))
            {
                continue;
            }

            var score = parsedQuery.TitleWords.Count == 0
                ? GetUserRating(entry.Item)
                : Score(entry, normalizedQuery, parsedQuery.TitleWords);
            float? userRating = TryGetUserRating(entry.Item, out var rating) ? rating : null;
            var hit = new RankedHit(
                entry.Item.ItemId,
                score,
                entry.NormalizedTitle,
                entry.Item.ProductionYear,
                userRating,
                entry.Item.RuntimeMinutes);

            if (randomCandidates is not null)
            {
                if (randomCandidates.Count < limit)
                {
                    randomCandidates.Add(hit);
                }
                else
                {
                    var replacementIndex = Random.Shared.Next(randomMatchCount + 1);
                    if (replacementIndex < limit)
                    {
                        randomCandidates[replacementIndex] = hit;
                    }
                }

                randomMatchCount++;
                continue;
            }

            if (candidates!.Count < limit)
            {
                candidates.Enqueue(hit, hit);
            }
            else if (desiredComparer.Compare(hit, candidates.Peek()) < 0)
            {
                candidates.Dequeue();
                candidates.Enqueue(hit, hit);
            }
        }

        if (randomCandidates is not null)
        {
            Shuffle(randomCandidates);
            var randomResults = new SearchHit[randomCandidates.Count];
            for (var index = 0; index < randomCandidates.Count; index++)
            {
                // Unique descending scores keep the shuffled order on clients that
                // re-sort search results by provider score.
                randomResults[index] = new SearchHit(
                    randomCandidates[index].ItemId,
                    randomCandidates.Count - index);
            }

            return randomResults;
        }

        var top = new List<RankedHit>(candidates!.Count);
        while (candidates.TryDequeue(out var topHit, out _))
        {
            top.Add(topHit);
        }

        top.Sort(desiredComparer);
        var results = new SearchHit[top.Count];
        for (var index = 0; index < top.Count; index++)
        {
            results[index] = new SearchHit(
                top[index].ItemId,
                explicitSort ? top.Count - index : top[index].Score);
        }

        return results;
    }

    private static void AddSimilarityFeature(
        Dictionary<int, float> scores,
        IReadOnlyList<string> values,
        Dictionary<string, HashSet<int>> postings,
        float weight,
        int sourceInternalId,
        CancellationToken cancellationToken)
    {
        foreach (var value in values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!postings.TryGetValue(value, out var ids))
            {
                continue;
            }

            foreach (var internalId in ids)
            {
                if (internalId == sourceInternalId)
                {
                    continue;
                }

                scores[internalId] = scores.GetValueOrDefault(internalId) + weight;
            }
        }
    }

    private static bool AreCompatibleSimilarItemTypes(BaseItemKind source, BaseItemKind candidate)
    {
        if (source == candidate)
        {
            return true;
        }

        return source is BaseItemKind.Movie or BaseItemKind.Trailer
            && candidate is BaseItemKind.Movie or BaseItemKind.Trailer;
    }

    private static float GetSimilarityRecencyBonus(SearchIndexItem source, SearchIndexItem candidate)
    {
        var bonus = 0f;
        if (source.ProductionYear is { } sourceYear
            && candidate.ProductionYear is { } candidateYear)
        {
            var yearDistance = Math.Abs(sourceYear - candidateYear);
            if (yearDistance < SimilarYearDistance)
            {
                bonus += SimilarYearBonus * (1f - ((float)yearDistance / SimilarYearDistance));
            }
        }

        if (source.RuntimeMinutes is { } sourceRuntime
            && candidate.RuntimeMinutes is { } candidateRuntime)
        {
            var runtimeDistance = Math.Abs(sourceRuntime - candidateRuntime);
            if (runtimeDistance < SimilarRuntimeDistanceMinutes)
            {
                bonus += SimilarRuntimeBonus
                    * (1f - ((float)runtimeDistance / SimilarRuntimeDistanceMinutes));
            }
        }

        return bonus;
    }

    private static int CompareSimilarHits(SimilarHit left, SimilarHit right)
    {
        var comparison = right.Score.CompareTo(left.Score);
        if (comparison != 0)
        {
            return comparison;
        }

        comparison = right.Rating.CompareTo(left.Rating);
        if (comparison != 0)
        {
            return comparison;
        }

        comparison = string.CompareOrdinal(left.NormalizedTitle, right.NormalizedTitle);
        if (comparison != 0)
        {
            return comparison;
        }

        return left.ItemId.CompareTo(right.ItemId);
    }

    private static int CompareRankedHits(
        RankedHit left,
        RankedHit right,
        ParsedSearchQuery parsedQuery)
    {
        var comparison = parsedQuery.SortField switch
        {
            SearchSortField.Year => CompareNullable(left.Year, right.Year, parsedQuery.SortDescending),
            SearchSortField.Rating => CompareNullable(left.Rating, right.Rating, parsedQuery.SortDescending),
            SearchSortField.Runtime => CompareNullable(left.Runtime, right.Runtime, parsedQuery.SortDescending),
            SearchSortField.Title => parsedQuery.SortDescending
                ? string.CompareOrdinal(right.NormalizedTitle, left.NormalizedTitle)
                : string.CompareOrdinal(left.NormalizedTitle, right.NormalizedTitle),
            _ => 0
        };

        if (comparison != 0)
        {
            return comparison;
        }

        comparison = right.Score.CompareTo(left.Score);
        if (comparison != 0)
        {
            return comparison;
        }

        comparison = CompareNullable(left.Rating, right.Rating, descending: true);
        if (comparison != 0)
        {
            return comparison;
        }

        comparison = string.CompareOrdinal(left.NormalizedTitle, right.NormalizedTitle);
        if (comparison != 0)
        {
            return comparison;
        }

        return left.ItemId.CompareTo(right.ItemId);
    }

    private static int CompareNullable<T>(T? left, T? right, bool descending)
        where T : struct, IComparable<T>
    {
        if (!left.HasValue)
        {
            return right.HasValue ? 1 : 0;
        }

        if (!right.HasValue)
        {
            return -1;
        }

        var comparison = left.Value.CompareTo(right.Value);
        return descending ? -comparison : comparison;
    }

    private static void Shuffle<T>(List<T> items)
    {
        for (var index = items.Count - 1; index > 0; index--)
        {
            var swapIndex = Random.Shared.Next(index + 1);
            (items[index], items[swapIndex]) = (items[swapIndex], items[index]);
        }
    }

    private readonly record struct RankedHit(
        Guid ItemId,
        float Score,
        string NormalizedTitle,
        int? Year,
        float? Rating,
        int? Runtime);

    private readonly record struct SimilarHit(
        Guid ItemId,
        float Score,
        float Rating,
        string NormalizedTitle);

    private sealed class IndexData
    {
        public Dictionary<Guid, IndexedItem> ItemsByGuid { get; } = [];

        public Dictionary<int, IndexedItem> ItemsById { get; } = [];

        public PrefixPostingIndex WordPrefixPostings { get; } = new();

        public Dictionary<string, HashSet<int>> GenrePostings { get; } = new(StringComparer.Ordinal);

        public PrefixPostingIndex GenrePrefixPostings { get; } = new();

        public Dictionary<string, HashSet<int>> TagPostings { get; } = new(StringComparer.Ordinal);

        public PrefixPostingIndex TagPrefixPostings { get; } = new();

        public Dictionary<string, HashSet<int>> OfficialRatingPostings { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, HashSet<int>> ActorPostings { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, HashSet<int>> GuestStarPostings { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, HashSet<int>> PersonPostings { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, HashSet<int>> DirectorPostings { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, HashSet<int>> StudioPostings { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, HashSet<int>> WriterPostings { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, HashSet<int>> ProducerPostings { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, HashSet<int>> ComposerPostings { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, HashSet<int>> AlbumPostings { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, HashSet<int>> ArtistPostings { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, HashSet<int>> TrackPostings { get; } = new(StringComparer.Ordinal);

        public PrefixPostingIndex TitlePrefixPostings { get; } = new();

        public PrefixPostingIndex AlbumPrefixPostings { get; } = new();

        public PrefixPostingIndex ArtistPrefixPostings { get; } = new();

        public PrefixPostingIndex TrackPrefixPostings { get; } = new();

        public Dictionary<string, HashSet<int>> CollectionPostings { get; } = new(StringComparer.Ordinal);

        public PrefixPostingIndex CollectionPrefixPostings { get; } = new();

        public Dictionary<string, HashSet<int>> CountryPostings { get; } = new(StringComparer.Ordinal);

        public PrefixPostingIndex CountryPrefixPostings { get; } = new();

        public Dictionary<string, HashSet<int>> LanguagePostings { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, HashSet<int>> AudioLanguagePostings { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, HashSet<int>> SubtitleLanguagePostings { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, HashSet<int>> OriginalLanguagePostings { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, HashSet<int>> ProviderIdPostings { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, HashSet<int>> TypePostings { get; } = new(StringComparer.Ordinal);

        public SortedDictionary<int, HashSet<int>> YearPostings { get; } = [];

        public SortedDictionary<int, HashSet<int>> RuntimePostings { get; } = [];

        public int NextInternalId { get; set; } = 1;
    }

    private sealed class IndexedItem
    {
        public IndexedItem(
            SearchIndexItem item,
            int internalId,
            string normalizedTitle,
            IReadOnlyList<string> words,
            IReadOnlyList<string> originalTitleWords,
            IReadOnlyList<string> sortNameWords,
            IReadOnlyList<string> metadataWords,
            IReadOnlyList<string> searchWords,
            IReadOnlyList<string> genres,
            IReadOnlyList<string> tags,
            IReadOnlyList<string> actors,
            IReadOnlyList<string> guestStars,
            IReadOnlyList<string> directors,
            IReadOnlyList<string> studios,
            IReadOnlyList<string> writers,
            IReadOnlyList<string> producers,
            IReadOnlyList<string> composers,
            string? officialRating,
            IReadOnlyList<string> albums,
            IReadOnlyList<string> artists,
            IReadOnlyList<string> tracks,
            IReadOnlyList<string> productionLocations,
            string? originalLanguage,
            IReadOnlyList<string> audioLanguages,
            IReadOnlyList<string> subtitleLanguages,
            IReadOnlyList<string> collections,
            IReadOnlyList<string> providerIds,
            IReadOnlyList<string> people,
            IReadOnlyList<string> languages)
        {
            Item = item;
            InternalId = internalId;
            NormalizedTitle = normalizedTitle;
            TitleWords = words;
            OriginalTitleWords = originalTitleWords;
            SortNameWords = sortNameWords;
            MetadataWords = metadataWords;
            SearchWords = searchWords;
            NormalizedOriginalTitle = originalTitleWords.Count == 0
                ? null
                : string.Join(' ', originalTitleWords);
            NormalizedSortName = sortNameWords.Count == 0
                ? null
                : string.Join(' ', sortNameWords);
            Genres = genres;
            Tags = tags;
            Actors = actors;
            GuestStars = guestStars;
            Directors = directors;
            Studios = studios;
            Writers = writers;
            Producers = producers;
            Composers = composers;
            OfficialRating = officialRating;
            Albums = albums;
            Artists = artists;
            Tracks = tracks;
            ProductionLocations = productionLocations;
            OriginalLanguage = originalLanguage;
            AudioLanguages = audioLanguages;
            SubtitleLanguages = subtitleLanguages;
            Collections = collections;
            ProviderIds = providerIds;
            People = people;
            Languages = languages;
        }

        public SearchIndexItem Item { get; }

        public int InternalId { get; }

        public string NormalizedTitle { get; }

        public string? NormalizedOriginalTitle { get; }

        public string? NormalizedSortName { get; }

        public IReadOnlyList<string> TitleWords { get; }

        public IReadOnlyList<string> OriginalTitleWords { get; }

        public IReadOnlyList<string> SortNameWords { get; }

        public IReadOnlyList<string> MetadataWords { get; }

        public IReadOnlyList<string> SearchWords { get; }

        public IReadOnlyList<string> Genres { get; }

        public IReadOnlyList<string> Tags { get; }

        public IReadOnlyList<string> Actors { get; }

        public IReadOnlyList<string> GuestStars { get; }

        public IReadOnlyList<string> Directors { get; }

        public IReadOnlyList<string> Studios { get; }

        public IReadOnlyList<string> Writers { get; }

        public IReadOnlyList<string> Producers { get; }

        public IReadOnlyList<string> Composers { get; }

        public string? OfficialRating { get; }

        public IReadOnlyList<string> Albums { get; }

        public IReadOnlyList<string> Artists { get; }

        public IReadOnlyList<string> Tracks { get; }

        public IReadOnlyList<string> ProductionLocations { get; }

        public string? OriginalLanguage { get; }

        public IReadOnlyList<string> AudioLanguages { get; }

        public IReadOnlyList<string> SubtitleLanguages { get; }

        public IReadOnlyList<string> Collections { get; }

        public IReadOnlyList<string> ProviderIds { get; }

        public IReadOnlyList<string> People { get; }

        public IReadOnlyList<string> Languages { get; }
    }
}
