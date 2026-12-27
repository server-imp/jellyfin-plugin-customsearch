namespace Jellyfin.Plugin.CustomSearch.Search;

/// <summary>
/// Maps common genre and tag aliases to normalized canonical values.
/// </summary>
internal static class SearchMetadataAliases
{
    /// <summary>
    /// Normalizes a genre or tag criterion value using known aliases.
    /// </summary>
    /// <param name="kind">The criterion kind.</param>
    /// <param name="normalizedValue">The normalized criterion value.</param>
    /// <returns>The canonical normalized value.</returns>
    public static string NormalizeValue(SearchCriterionKind kind, string normalizedValue)
    {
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
