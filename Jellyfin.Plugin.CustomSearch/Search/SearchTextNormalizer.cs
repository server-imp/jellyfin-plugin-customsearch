using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Jellyfin.Plugin.CustomSearch.Search;

/// <summary>
/// Normalizes and tokenizes search text.
/// </summary>
internal static class SearchTextNormalizer
{
    /// <summary>
    /// Normalizes text by removing accents, lowercasing, and collapsing punctuation into word breaks.
    /// </summary>
    /// <param name="text">The text to normalize.</param>
    /// <returns>The normalized words.</returns>
    public static List<string> SplitWords(string text)
    {
        var words = new List<string>();
        var current = new StringBuilder();

        foreach (var character in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            if (char.IsLetterOrDigit(character))
            {
                current.Append(char.ToLowerInvariant(character));
            }
            else if (current.Length > 0)
            {
                words.Add(current.ToString());
                current.Clear();
            }
        }

        if (current.Length > 0)
        {
            words.Add(current.ToString());
        }

        return words;
    }
}
