namespace Jellyfin.Plugin.CustomSearch.Search;

/// <summary>
/// Diagnostic statistics for a search index.
/// </summary>
/// <param name="ItemCount">The number of indexed items.</param>
/// <param name="WordPrefixCount">The number of distinct searchable word prefixes.</param>
/// <param name="GenreCount">The number of distinct normalized genres.</param>
/// <param name="TagCount">The number of distinct normalized tags.</param>
/// <param name="ActorCount">The number of distinct normalized actor names.</param>
/// <param name="GuestStarCount">The number of distinct normalized guest star names.</param>
/// <param name="DirectorCount">The number of distinct normalized director names.</param>
/// <param name="WriterCount">The number of distinct normalized writer names.</param>
/// <param name="ProducerCount">The number of distinct normalized producer names.</param>
/// <param name="ComposerCount">The number of distinct normalized composer names.</param>
/// <param name="StudioCount">The number of distinct normalized studio names.</param>
/// <param name="PersonCount">The number of distinct normalized people in any role.</param>
/// <param name="TypeCount">The number of distinct item types.</param>
/// <param name="YearCount">The number of distinct production years.</param>
/// <param name="RuntimeCount">The number of distinct runtime values.</param>
/// <param name="OfficialRatingCount">The number of distinct official ratings.</param>
/// <param name="CountryCount">The number of distinct production countries or locations.</param>
/// <param name="LanguageCount">The number of distinct languages.</param>
/// <param name="AlbumCount">The number of distinct album names.</param>
/// <param name="ArtistCount">The number of distinct artist names.</param>
/// <param name="TrackCount">The number of distinct track names.</param>
/// <param name="CollectionCount">The number of distinct collection or box set names.</param>
/// <param name="ProviderIdCount">The number of distinct provider identifiers.</param>
/// <param name="PostingEntryCount">The total number of item IDs stored in posting lists.</param>
public sealed record SearchIndexStatistics(
    int ItemCount,
    int WordPrefixCount,
    int GenreCount,
    int TagCount,
    int ActorCount,
    int GuestStarCount,
    int DirectorCount,
    int WriterCount,
    int ProducerCount,
    int ComposerCount,
    int StudioCount,
    int PersonCount,
    int TypeCount,
    int YearCount,
    int RuntimeCount,
    int OfficialRatingCount,
    int CountryCount,
    int LanguageCount,
    int AlbumCount,
    int ArtistCount,
    int TrackCount,
    int CollectionCount,
    int ProviderIdCount,
    long PostingEntryCount);
