namespace Jellyfin.Plugin.CustomSearch.Search;

/// <summary>
/// Maps common metadata aliases to normalized canonical values.
/// </summary>
internal static class SearchMetadataAliases
{
    /// <summary>
    /// Normalizes a criterion value using known aliases.
    /// </summary>
    /// <param name="kind">The criterion kind.</param>
    /// <param name="normalizedValue">The normalized criterion value.</param>
    /// <returns>The canonical normalized value.</returns>
    public static string NormalizeValue(SearchCriterionKind kind, string normalizedValue)
    {
        if (kind == SearchCriterionKind.OfficialRating)
        {
            return normalizedValue switch
            {
                "pg13" => "pg 13",
                "nc17" => "nc 17",
                "tv14" => "tv 14",
                "tvy7" => "tv y7",
                "tvg" => "tv g",
                "tvpg" => "tv pg",
                _ => normalizedValue
            };
        }

        if (kind is SearchCriterionKind.Language
            or SearchCriterionKind.AudioLanguage
            or SearchCriterionKind.SubtitleLanguage)
        {
            return normalizedValue switch
            {
                "english" or "eng" or "en" => "eng",
                "spanish" or "spa" or "es" => "spa",
                "french" or "fre" or "fra" or "fr" => "fre",
                "german" or "ger" or "deu" or "de" => "ger",
                "italian" or "ita" or "it" => "ita",
                "japanese" or "jpn" or "ja" => "jpn",
                "korean" or "kor" or "ko" => "kor",
                "chinese" or "chi" or "zho" or "zh" => "chi",
                "russian" or "rus" or "ru" => "rus",
                "portuguese" or "por" or "pt" => "por",
                "hindi" or "hin" or "hi" => "hin",
                "arabic" or "ara" or "ar" => "ara",
                "dutch" or "dut" or "nld" or "nl" => "dut",
                "swedish" or "swe" or "sv" => "swe",
                "norwegian" or "nor" or "no" => "nor",
                "danish" or "dan" or "da" => "dan",
                "finnish" or "fin" or "fi" => "fin",
                "polish" or "pol" or "pl" => "pol",
                "turkish" or "tur" or "tr" => "tur",
                "czech" or "cze" or "ces" or "cs" => "cze",
                "greek" or "gre" or "ell" or "el" => "gre",
                "hebrew" or "heb" or "he" => "heb",
                "thai" or "tha" or "th" => "tha",
                "vietnamese" or "vie" or "vi" => "vie",
                "ukrainian" or "ukr" or "uk" => "ukr",
                "romanian" or "rum" or "ron" or "ro" => "rum",
                "hungarian" or "hun" or "hu" => "hun",
                _ => normalizedValue
            };
        }

        if (kind == SearchCriterionKind.Country)
        {
            return normalizedValue switch
            {
                "us" or "usa" or "united states of america" => "united states",
                "uk" or "gb" or "gbr" or "great britain" or "united kingdom of great britain and northern ireland" => "united kingdom",
                "ussr" or "soviet union" => "soviet union",
                _ => normalizedValue
            };
        }

        if (kind is not (SearchCriterionKind.Genre or SearchCriterionKind.Tag))
        {
            return normalizedValue;
        }

        return normalizedValue switch
        {
            "sci fi" or "scifi" => "science fiction",
            "rom com" or "romcom" => "romantic comedy",
            "kid" or "kids" => "family",
            "cartoon" or "cartoons" => "animation",
            "action" or "actions" => "action",
            "comedy" or "comedies" => "comedy",
            "drama" or "dramas" => "drama",
            "documentary" or "documentaries" => "documentary",
            "fantasy" or "fantasies" => "fantasy",
            "horror" or "horrors" => "horror",
            "musical" or "musicals" => "musical",
            "mystery" or "mysteries" => "mystery",
            "romance" or "romances" => "romance",
            "thriller" or "thrillers" => "thriller",
            "western" or "westerns" => "western",
            _ => normalizedValue
        };
    }
}
