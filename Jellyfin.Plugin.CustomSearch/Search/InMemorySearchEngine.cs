using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Library;

namespace Jellyfin.Plugin.CustomSearch.Search;

/// <summary>
/// Thread-safe in-memory search engine with word-prefix matching and relevance ranking.
/// </summary>
public sealed class InMemorySearchEngine : ISearchEngine
{
    private const int DefaultLimit = 100;
    private const float ExactTitleScore = 1000f;
    private const float TitlePrefixScore = 800f;
    private const float GeneralScoreBase = 500f;
    private const float ExactWordBonus = 25f;
    private const float FirstWordBonus = 25f;
    private const float WordPositionPenalty = 5f;

    private readonly ConcurrentDictionary<Guid, IndexedItem> _items = new();
    private volatile bool _isReady;

    /// <inheritdoc />
    public bool IsReady => _isReady;

    /// <inheritdoc />
    public void Index(SearchIndexItem item)
    {
        ArgumentNullException.ThrowIfNull(item);

        var words = SearchTextNormalizer.SplitWords(item.Name);
        if (words.Count == 0)
        {
            _items.TryRemove(item.ItemId, out _);
            return;
        }

        var normalizedTitle = string.Join(' ', words);
        _items[item.ItemId] = new IndexedItem(item, normalizedTitle, words);
    }

    /// <inheritdoc />
    public void Remove(Guid itemId)
    {
        _items.TryRemove(itemId, out _);
    }

    /// <inheritdoc />
    public void MarkReady()
    {
        _isReady = true;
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

        var queryWords = SearchTextNormalizer.SplitWords(query.SearchTerm);
        if (queryWords.Count == 0)
        {
            return Task.FromResult<IReadOnlyList<SearchHit>>([]);
        }

        var distinctQueryWords = queryWords.Distinct(StringComparer.Ordinal).ToArray();
        var normalizedQuery = string.Join(' ', distinctQueryWords);
        var limit = query.Limit ?? DefaultLimit;
        if (limit <= 0)
        {
            return Task.FromResult<IReadOnlyList<SearchHit>>([]);
        }

        var matches = new List<SearchHit>();
        foreach (var entry in _items.Values)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!MatchesFilters(entry.Item, query)
                || !MatchesAllQueryWords(entry.Words, distinctQueryWords))
            {
                continue;
            }

            matches.Add(new SearchHit(
                entry.Item.ItemId,
                Score(entry, normalizedQuery, distinctQueryWords)));
        }

        var ordered = matches
            .OrderByDescending(hit => hit.Score)
            .ThenBy(hit => _items[hit.ItemId].NormalizedTitle, StringComparer.Ordinal)
            .ThenBy(hit => hit.ItemId)
            .Take(limit)
            .ToArray();

        return Task.FromResult<IReadOnlyList<SearchHit>>(ordered);
    }

    private static bool MatchesFilters(SearchIndexItem item, SearchProviderQuery query)
    {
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

    private static bool MatchesAllQueryWords(
        IReadOnlyList<string> titleWords,
        IReadOnlyList<string> queryWords)
    {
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

    private sealed class IndexedItem
    {
        public IndexedItem(
            SearchIndexItem item,
            string normalizedTitle,
            IReadOnlyList<string> words)
        {
            Item = item;
            NormalizedTitle = normalizedTitle;
            Words = words;
        }

        public SearchIndexItem Item { get; }

        public string NormalizedTitle { get; }

        public IReadOnlyList<string> Words { get; }
    }
}
