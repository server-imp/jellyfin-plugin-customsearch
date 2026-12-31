namespace Jellyfin.Plugin.CustomSearch.Search;

/// <summary>
/// The kind of structured search criterion.
/// </summary>
internal enum SearchCriterionKind
{
    /// <summary>
    /// Matches genres.
    /// </summary>
    Genre,

    /// <summary>
    /// Matches tags.
    /// </summary>
    Tag,

    /// <summary>
    /// Matches items whose production year is within the requested ranges.
    /// </summary>
    Year,

    /// <summary>
    /// Matches Jellyfin item types.
    /// </summary>
    Type,

    /// <summary>
    /// Matches items whose user rating is within the requested ranges.
    /// </summary>
    Rating,

    /// <summary>
    /// Matches actor names.
    /// </summary>
    Actor,

    /// <summary>
    /// Matches director names.
    /// </summary>
    Director,

    /// <summary>
    /// Matches studio names.
    /// </summary>
    Studio,

    /// <summary>
    /// Matches writer names.
    /// </summary>
    Writer,

    /// <summary>
    /// Matches producer names.
    /// </summary>
    Producer,

    /// <summary>
    /// Matches composer names.
    /// </summary>
    Composer,

    /// <summary>
    /// Matches official or parental ratings.
    /// </summary>
    OfficialRating,

    /// <summary>
    /// Matches items whose runtime is within the requested ranges.
    /// </summary>
    Runtime,

    /// <summary>
    /// Matches album names.
    /// </summary>
    Album,

    /// <summary>
    /// Matches artist names.
    /// </summary>
    Artist,

    /// <summary>
    /// Matches track names.
    /// </summary>
    Track,

    /// <summary>
    /// Matches words in the display title only.
    /// </summary>
    Title,

    /// <summary>
    /// Matches production country or location names.
    /// </summary>
    Country,

    /// <summary>
    /// Matches audio, subtitle, or original languages.
    /// </summary>
    Language,

    /// <summary>
    /// Matches audio languages.
    /// </summary>
    AudioLanguage,

    /// <summary>
    /// Matches subtitle languages.
    /// </summary>
    SubtitleLanguage,

    /// <summary>
    /// Matches people in any indexed role.
    /// </summary>
    Person,

    /// <summary>
    /// Matches guest stars.
    /// </summary>
    GuestStar,

    /// <summary>
    /// Matches collection or box set names.
    /// </summary>
    Collection,

    /// <summary>
    /// Matches external provider identifiers such as IMDb and TMDb IDs.
    /// </summary>
    ProviderId,

    /// <summary>
    /// Matches the user's played or unseen state.
    /// </summary>
    Seen
}
