using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Audio;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Configuration;

namespace Jellyfin.Plugin.CustomSearch.Search;

/// <summary>
/// Provides similar items using the plugin's in-memory index.
/// </summary>
public sealed class CustomSimilarItemsProvider : ILocalSimilarItemsProvider
{
    private const int DefaultLimit = 50;

    private readonly ISearchEngine _engine;
    private readonly ILibraryManager _libraryManager;

    /// <summary>
    /// Initializes a new instance of the <see cref="CustomSimilarItemsProvider"/> class.
    /// </summary>
    /// <param name="engine">The search engine.</param>
    /// <param name="libraryManager">The library manager.</param>
    public CustomSimilarItemsProvider(ISearchEngine engine, ILibraryManager libraryManager)
    {
        _engine = engine;
        _libraryManager = libraryManager;
    }

    /// <inheritdoc />
    public string Name => "CustomSearch";

    /// <inheritdoc />
    public MetadataPluginType Type => MetadataPluginType.LocalSimilarityProvider;

    /// <inheritdoc />
    public TimeSpan? CacheDuration => null;

    /// <inheritdoc />
    public bool Supports(Type itemType)
    {
        ArgumentNullException.ThrowIfNull(itemType);
        return typeof(BaseItem).IsAssignableFrom(itemType);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<BaseItem>> GetSimilarItemsAsync(
        BaseItem item,
        SimilarItemsQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();

        var enabled = Plugin.Instance?.Configuration?.EnableSimilarityProvider ?? true;
        if (!enabled
            || !_engine.IsReady
            || item.Id == Guid.Empty
            || !Supports(item.GetType()))
        {
            return [];
        }

        var limit = query.Limit ?? DefaultLimit;
        if (limit <= 0)
        {
            return [];
        }

        var excluded = new HashSet<Guid> { item.Id };
        if (query.ExcludeItemIds is not null)
        {
            foreach (var itemId in query.ExcludeItemIds)
            {
                excluded.Add(itemId);
            }
        }

        var excludedArtistNames = new HashSet<string>(StringComparer.Ordinal);
        if (query.ExcludeArtistIds is not null)
        {
            foreach (var artistId in query.ExcludeArtistIds)
            {
                excluded.Add(artistId);
                var artist = _libraryManager.GetItemById(artistId);
                var normalizedName = NormalizeName(artist?.Name);
                if (normalizedName is not null)
                {
                    excludedArtistNames.Add(normalizedName);
                }
            }
        }

        var hits = await _engine.FindSimilarAsync(item.Id, limit, excluded, cancellationToken)
            .ConfigureAwait(false);
        if (hits.Count == 0)
        {
            return [];
        }

        var results = new List<BaseItem>(Math.Min(hits.Count, limit));
        foreach (var hit in hits)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var candidate = _libraryManager.GetItemById(hit.ItemId);
            if (candidate is null
                || candidate.Id == item.Id
                || excluded.Contains(candidate.Id)
                || IsExcludedArtist(candidate, excludedArtistNames))
            {
                continue;
            }

            results.Add(candidate);
            if (results.Count >= limit)
            {
                break;
            }
        }

        return results;
    }

    private static bool IsExcludedArtist(BaseItem candidate, HashSet<string> excludedArtistNames)
    {
        if (excludedArtistNames.Count == 0)
        {
            return false;
        }

        if (candidate is MusicArtist && NormalizeName(candidate.Name) is { } artistName)
        {
            if (excludedArtistNames.Contains(artistName))
            {
                return true;
            }
        }

        if (candidate is IHasArtist hasArtist && hasArtist.Artists is not null)
        {
            foreach (var artist in hasArtist.Artists)
            {
                var normalizedName = NormalizeName(artist);
                if (normalizedName is not null && excludedArtistNames.Contains(normalizedName))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static string? NormalizeName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var words = SearchTextNormalizer.SplitWords(value);
        return words.Count == 0 ? null : string.Join(' ', words);
    }
}
