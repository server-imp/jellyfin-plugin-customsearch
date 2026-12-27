namespace Jellyfin.Plugin.CustomSearch.Search;

/// <summary>
/// Diagnostic statistics for a search index.
/// </summary>
/// <param name="ItemCount">The number of indexed items.</param>
/// <param name="WordPrefixCount">The number of distinct searchable word prefixes.</param>
/// <param name="GenreCount">The number of distinct normalized genres.</param>
/// <param name="TagCount">The number of distinct normalized tags.</param>
/// <param name="ActorCount">The number of distinct normalized actor names.</param>
/// <param name="DirectorCount">The number of distinct normalized director names.</param>
/// <param name="StudioCount">The number of distinct normalized studio names.</param>
/// <param name="TypeCount">The number of distinct item types.</param>
/// <param name="YearCount">The number of distinct production years.</param>
/// <param name="PostingEntryCount">The total number of item IDs stored in posting lists.</param>
public sealed record SearchIndexStatistics(
    int ItemCount,
    int WordPrefixCount,
    int GenreCount,
    int TagCount,
    int ActorCount,
    int DirectorCount,
    int StudioCount,
    int TypeCount,
    int YearCount,
    long PostingEntryCount);
