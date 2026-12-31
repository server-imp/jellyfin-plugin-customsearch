using System;

namespace Jellyfin.Plugin.CustomSearch.Api;

/// <summary>
/// Search index status returned by the diagnostic endpoint.
/// </summary>
/// <param name="IsReady">Whether the initial index build has completed.</param>
/// <param name="ProviderEnabled">Whether the search provider is enabled in configuration.</param>
/// <param name="IncludeEpisodes">Whether episodes are included in the index.</param>
/// <param name="ChangeWorkerRunning">Whether the library change worker is running.</param>
/// <param name="IsBuilding">Whether an index build is currently running.</param>
/// <param name="LastBuildError">The last index build error message, if the latest build failed.</param>
/// <param name="LastBuildTime">The time of the last completed index build, if any.</param>
/// <param name="LastBuildDurationMs">The duration of the last completed index build in milliseconds, if any.</param>
/// <param name="ItemCount">The number of indexed items.</param>
/// <param name="WordPrefixCount">The number of distinct word prefixes.</param>
/// <param name="GenreCount">The number of distinct genres.</param>
/// <param name="TagCount">The number of distinct tags.</param>
/// <param name="ActorCount">The number of distinct actors.</param>
/// <param name="GuestStarCount">The number of distinct guest stars.</param>
/// <param name="DirectorCount">The number of distinct directors.</param>
/// <param name="WriterCount">The number of distinct writers.</param>
/// <param name="ProducerCount">The number of distinct producers.</param>
/// <param name="ComposerCount">The number of distinct composers.</param>
/// <param name="StudioCount">The number of distinct studios.</param>
/// <param name="PersonCount">The number of distinct people in any role.</param>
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
public sealed record CustomSearchStatus(
    bool IsReady,
    bool ProviderEnabled,
    bool IncludeEpisodes,
    bool ChangeWorkerRunning,
    bool IsBuilding,
    string? LastBuildError,
    DateTimeOffset? LastBuildTime,
    double? LastBuildDurationMs,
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
