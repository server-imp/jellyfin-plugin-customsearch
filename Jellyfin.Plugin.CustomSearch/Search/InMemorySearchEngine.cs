using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using MediaBrowser.Controller.Library;

namespace Jellyfin.Plugin.CustomSearch.Search;

/// <summary>
/// Thread-safe in-memory search engine with inverted indexes, word-prefix matching, and relevance ranking.
/// </summary>
public sealed class InMemorySearchEngine : ISearchEngine, IDisposable
{
    private const int DefaultLimit = 100;
    private const float ExactTitleScore = 1000f;
    private const float TitlePrefixScore = 800f;
    private const float GeneralScoreBase = 500f;
    private const float ExactWordBonus = 25f;
    private const float FirstWordBonus = 25f;
    private const float WordPositionPenalty = 5f;

    private readonly ReaderWriterLockSlim _lock = new(LockRecursionPolicy.NoRecursion);
    private IndexData _data = new();
    private volatile bool _isReady;

    /// <inheritdoc />
    public bool IsReady => _isReady;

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
            var postingEntries = SumPostingCounts(_data.WordPrefixPostings)
                + SumPostingCounts(_data.GenrePostings)
                + SumPostingCounts(_data.GenrePrefixPostings)
                + SumPostingCounts(_data.TagPostings)
                + SumPostingCounts(_data.TagPrefixPostings)
                + SumPostingCounts(_data.ActorPostings)
                + SumPostingCounts(_data.DirectorPostings)
                + SumPostingCounts(_data.StudioPostings)
                + SumPostingCounts(_data.TypePostings)
                + SumPostingCounts(_data.YearPostings);

            return new SearchIndexStatistics(
                _data.ItemsByGuid.Count,
                _data.WordPrefixPostings.Count,
                _data.GenrePostings.Count,
                _data.TagPostings.Count,
                _data.ActorPostings.Count,
                _data.DirectorPostings.Count,
                _data.StudioPostings.Count,
                _data.TypePostings.Count,
                _data.YearPostings.Count,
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
                && parsedQuery.ExcludedTitleTerms.Count == 0
                && !parsedQuery.SortRandom))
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

    private static HashSet<int>? ResolveCriterion(IndexData data, SearchCriterion criterion)
    {
        return criterion.Kind switch
        {
            SearchCriterionKind.Genre => ResolvePrefixPostings(data.GenrePrefixPostings, criterion.Values),
            SearchCriterionKind.Tag => ResolvePrefixPostings(data.TagPrefixPostings, criterion.Values),
            SearchCriterionKind.Actor => ResolveTextPostings(data.ActorPostings, criterion.Values),
            SearchCriterionKind.Director => ResolveTextPostings(data.DirectorPostings, criterion.Values),
            SearchCriterionKind.Studio => ResolveTextPostings(data.StudioPostings, criterion.Values),
            SearchCriterionKind.Type => ResolveTypePostings(data.TypePostings, criterion.Values),
            SearchCriterionKind.Year => ResolveYearPostings(data, criterion.YearRanges),
            _ => null
        };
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
        Dictionary<string, HashSet<int>> postings,
        IReadOnlyList<string> values)
    {
        HashSet<int>? intersection = null;
        foreach (var value in values)
        {
            var queryWords = value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            HashSet<int>? valuePosting = null;

            foreach (var queryWord in queryWords)
            {
                if (!postings.TryGetValue(queryWord, out var found))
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
        var directors = NormalizeMetadataValues(item.Directors);
        var studios = NormalizeMetadataValues(item.Studios);
        var searchWords = CollectSearchWords(
            words,
            item.OriginalTitle,
            item.SortName,
            item.Actors,
            item.Directors,
            item.Studios);

        var internalId = data.NextInternalId++;
        var entry = new IndexedItem(
            item,
            internalId,
            string.Join(' ', words),
            words,
            searchWords,
            genres,
            tags,
            actors,
            directors,
            studios);

        data.ItemsByGuid[item.ItemId] = entry;
        data.ItemsById[internalId] = entry;

        foreach (var word in searchWords)
        {
            for (var length = 1; length <= word.Length; length++)
            {
                AddPosting(data.WordPrefixPostings, word[..length], internalId);
            }
        }

        AddMetadataPostings(data.GenrePostings, genres, internalId);
        AddMetadataWordPrefixPostings(data.GenrePrefixPostings, genres, internalId);
        AddMetadataPostings(data.TagPostings, tags, internalId);
        AddMetadataWordPrefixPostings(data.TagPrefixPostings, tags, internalId);
        AddNamePostings(data.ActorPostings, actors, internalId);
        AddNamePostings(data.DirectorPostings, directors, internalId);
        AddNamePostings(data.StudioPostings, studios, internalId);
        AddPosting(data.TypePostings, GetTypeKey(item.ItemType), internalId);

        if (item.ProductionYear.HasValue)
        {
            AddYearPosting(data, item.ProductionYear.Value, internalId);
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
            for (var length = 1; length <= word.Length; length++)
            {
                RemovePosting(data.WordPrefixPostings, word[..length], entry.InternalId);
            }
        }

        RemoveMetadataPostings(data.GenrePostings, entry.Genres, entry.InternalId);
        RemoveMetadataWordPrefixPostings(data.GenrePrefixPostings, entry.Genres, entry.InternalId);
        RemoveMetadataPostings(data.TagPostings, entry.Tags, entry.InternalId);
        RemoveMetadataWordPrefixPostings(data.TagPrefixPostings, entry.Tags, entry.InternalId);
        RemoveNamePostings(data.ActorPostings, entry.Actors, entry.InternalId);
        RemoveNamePostings(data.DirectorPostings, entry.Directors, entry.InternalId);
        RemoveNamePostings(data.StudioPostings, entry.Studios, entry.InternalId);
        RemovePosting(data.TypePostings, GetTypeKey(entry.Item.ItemType), entry.InternalId);

        if (entry.Item.ProductionYear.HasValue)
        {
            RemoveYearPosting(data, entry.Item.ProductionYear.Value, entry.InternalId);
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
        Dictionary<string, HashSet<int>> postings,
        IReadOnlyList<string> values,
        int internalId)
    {
        foreach (var value in values)
        {
            foreach (var word in value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                for (var length = 1; length <= word.Length; length++)
                {
                    AddPosting(postings, word[..length], internalId);
                }
            }
        }
    }

    private static void RemoveMetadataWordPrefixPostings(
        Dictionary<string, HashSet<int>> postings,
        IReadOnlyList<string> values,
        int internalId)
    {
        foreach (var value in values)
        {
            foreach (var word in value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                for (var length = 1; length <= word.Length; length++)
                {
                    RemovePosting(postings, word[..length], internalId);
                }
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

    private static string[] NormalizeMetadataValues(IReadOnlyList<string> values)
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

    private static bool MatchesNegatedCriteria(
        IndexedItem entry,
        IReadOnlyList<SearchCriterion> criteria)
    {
        foreach (var criterion in criteria)
        {
            switch (criterion.Kind)
            {
                case SearchCriterionKind.Genre:
                    if (ContainsAnyPrefixValue(entry.Genres, criterion.Values))
                    {
                        return false;
                    }

                    break;
                case SearchCriterionKind.Tag:
                    if (ContainsAnyPrefixValue(entry.Tags, criterion.Values))
                    {
                        return false;
                    }

                    break;
                case SearchCriterionKind.Actor:
                    if (ContainsAnyName(entry.Actors, criterion.Values))
                    {
                        return false;
                    }

                    break;
                case SearchCriterionKind.Director:
                    if (ContainsAnyName(entry.Directors, criterion.Values))
                    {
                        return false;
                    }

                    break;
                case SearchCriterionKind.Studio:
                    if (ContainsAnyName(entry.Studios, criterion.Values))
                    {
                        return false;
                    }

                    break;
                case SearchCriterionKind.Type:
                    if (ContainsValue(criterion.Values, GetTypeKey(entry.Item.ItemType)))
                    {
                        return false;
                    }

                    break;
                case SearchCriterionKind.Year:
                    if (entry.Item.ProductionYear.HasValue
                        && MatchesAnyYearRange(criterion.YearRanges, entry.Item.ProductionYear.Value))
                    {
                        return false;
                    }

                    break;
                case SearchCriterionKind.Rating:
                    if (TryGetUserRating(entry.Item, out var itemRating)
                        && MatchesAnyRatingRange(criterion.RatingRanges, itemRating))
                    {
                        return false;
                    }

                    break;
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
        IReadOnlyList<SearchCriterion> criteria)
    {
        foreach (var criterion in criteria)
        {
            switch (criterion.Kind)
            {
                case SearchCriterionKind.Genre:
                    if (!MatchesAllPrefixValues(entry.Genres, criterion.Values))
                    {
                        return false;
                    }

                    break;
                case SearchCriterionKind.Tag:
                    if (!MatchesAllPrefixValues(entry.Tags, criterion.Values))
                    {
                        return false;
                    }

                    break;
                case SearchCriterionKind.Rating:
                    if (!TryGetUserRating(entry.Item, out var itemRating)
                        || !MatchesAnyRatingRange(criterion.RatingRanges, itemRating))
                    {
                        return false;
                    }

                    break;
            }
        }

        return true;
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
        if (item.ItemType == BaseItemKind.Episode)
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

        if (entry.NormalizedTitle.StartsWith(normalizedQuery, StringComparison.Ordinal))
        {
            return TitlePrefixScore;
        }

        var score = GeneralScoreBase;
        foreach (var queryWord in queryWords)
        {
            var bestIndex = int.MaxValue;
            var exactMatch = false;

            for (var index = 0; index < entry.Words.Count; index++)
            {
                var titleWord = entry.Words[index];
                if (!titleWord.StartsWith(queryWord, StringComparison.Ordinal))
                {
                    continue;
                }

                if (index < bestIndex)
                {
                    bestIndex = index;
                }

                if (string.Equals(titleWord, queryWord, StringComparison.Ordinal))
                {
                    exactMatch = true;
                }
            }

            if (exactMatch)
            {
                score += ExactWordBonus;
            }

            if (bestIndex == 0)
            {
                score += FirstWordBonus;
            }
            else
            {
                score -= Math.Min(bestIndex, 20) * WordPositionPenalty;
            }
        }

        return score;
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
            if (!_data.WordPrefixPostings.TryGetValue(titleWord, out var posting))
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

            if (criterion.Kind == SearchCriterionKind.Rating)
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
        var candidates = parsedQuery.SortRandom
            ? null
            : new PriorityQueue<RankedHit, RankedHit>(WorstFirstComparer.Instance);
        var randomCandidates = parsedQuery.SortRandom
            ? new List<RankedHit>(Math.Min(limit, _data.ItemsById.Count))
            : null;
        var randomMatchCount = 0;
        IEnumerable<int> candidateIds = hasConstraints
            ? constraints[smallestIndex]
            : _data.ItemsById.Keys;

        foreach (var internalId in candidateIds)
        {
            cancellationToken.ThrowIfCancellationRequested();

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

            if (!MatchesPositiveCriteria(entry, positiveCriteria)
                || !MatchesNegatedCriteria(entry, negatedCriteria)
                || !MatchesNegatedTitleTerms(entry, parsedQuery.ExcludedTitleTerms)
                || !MatchesFilters(entry.Item, query))
            {
                continue;
            }

            var score = parsedQuery.TitleWords.Count == 0
                ? GetUserRating(entry.Item)
                : Score(entry, normalizedQuery, parsedQuery.TitleWords);
            var hit = new RankedHit(entry.Item.ItemId, score, entry.NormalizedTitle);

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
            else if (DesirabilityComparer.Instance.Compare(hit, candidates.Peek()) < 0)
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

        top.Sort(DesirabilityComparer.Instance);
        var results = new SearchHit[top.Count];
        for (var index = 0; index < top.Count; index++)
        {
            results[index] = new SearchHit(top[index].ItemId, top[index].Score);
        }

        return results;
    }

    private static void Shuffle<T>(List<T> items)
    {
        for (var index = items.Count - 1; index > 0; index--)
        {
            var swapIndex = Random.Shared.Next(index + 1);
            (items[index], items[swapIndex]) = (items[swapIndex], items[index]);
        }
    }

    private readonly record struct RankedHit(Guid ItemId, float Score, string NormalizedTitle);

    private sealed class DesirabilityComparer : IComparer<RankedHit>
    {
        public static DesirabilityComparer Instance { get; } = new();

        public int Compare(RankedHit x, RankedHit y)
        {
            var scoreComparison = y.Score.CompareTo(x.Score);
            if (scoreComparison != 0)
            {
                return scoreComparison;
            }

            var titleComparison = string.CompareOrdinal(x.NormalizedTitle, y.NormalizedTitle);
            if (titleComparison != 0)
            {
                return titleComparison;
            }

            return x.ItemId.CompareTo(y.ItemId);
        }
    }

    private sealed class WorstFirstComparer : IComparer<RankedHit>
    {
        public static WorstFirstComparer Instance { get; } = new();

        public int Compare(RankedHit x, RankedHit y)
        {
            return DesirabilityComparer.Instance.Compare(y, x);
        }
    }

    private sealed class IndexData
    {
        public Dictionary<Guid, IndexedItem> ItemsByGuid { get; } = [];

        public Dictionary<int, IndexedItem> ItemsById { get; } = [];

        public Dictionary<string, HashSet<int>> WordPrefixPostings { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, HashSet<int>> GenrePostings { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, HashSet<int>> GenrePrefixPostings { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, HashSet<int>> TagPostings { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, HashSet<int>> TagPrefixPostings { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, HashSet<int>> ActorPostings { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, HashSet<int>> DirectorPostings { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, HashSet<int>> StudioPostings { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, HashSet<int>> TypePostings { get; } = new(StringComparer.Ordinal);

        public SortedDictionary<int, HashSet<int>> YearPostings { get; } = [];

        public int NextInternalId { get; set; } = 1;
    }

    private sealed class IndexedItem
    {
        public IndexedItem(
            SearchIndexItem item,
            int internalId,
            string normalizedTitle,
            IReadOnlyList<string> words,
            IReadOnlyList<string> searchWords,
            IReadOnlyList<string> genres,
            IReadOnlyList<string> tags,
            IReadOnlyList<string> actors,
            IReadOnlyList<string> directors,
            IReadOnlyList<string> studios)
        {
            Item = item;
            InternalId = internalId;
            NormalizedTitle = normalizedTitle;
            Words = words;
            SearchWords = searchWords;
            Genres = genres;
            Tags = tags;
            Actors = actors;
            Directors = directors;
            Studios = studios;
        }

        public SearchIndexItem Item { get; }

        public int InternalId { get; }

        public string NormalizedTitle { get; }

        public IReadOnlyList<string> Words { get; }

        public IReadOnlyList<string> SearchWords { get; }

        public IReadOnlyList<string> Genres { get; }

        public IReadOnlyList<string> Tags { get; }

        public IReadOnlyList<string> Actors { get; }

        public IReadOnlyList<string> Directors { get; }

        public IReadOnlyList<string> Studios { get; }
    }
}
