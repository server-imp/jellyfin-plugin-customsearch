using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Jellyfin.Plugin.CustomSearch.Search;

/// <summary>
/// Parses structured criteria such as genre, tag, and year from a search term.
/// </summary>
internal static class SearchQueryParser
{
    private const int MaxSearchTermLength = 1024;
    private const int MaxCriteriaCount = 16;
    private const int MaxTitleWordCount = 16;
    private const int MaxCriterionValueCount = 32;
    private static readonly string[] FieldNames = ["genre", "genres", "tag", "tags", "year"];

    /// <summary>
    /// Parses a search term into title words and structured criteria.
    /// </summary>
    /// <param name="searchTerm">The raw search term.</param>
    /// <returns>The parsed query.</returns>
    public static ParsedSearchQuery Parse(string? searchTerm)
    {
        if (string.IsNullOrWhiteSpace(searchTerm))
        {
            return new ParsedSearchQuery();
        }

        if (searchTerm.Length > MaxSearchTermLength)
        {
            return new ParsedSearchQuery { IsValid = false };
        }

        var criteria = new List<SearchCriterion>();
        var titleBuilder = new StringBuilder();
        var segmentStart = 0;
        var index = 0;

        while (index < searchTerm.Length)
        {
            if (!TryReadField(searchTerm, index, out var field, out var colonIndex))
            {
                index++;
                continue;
            }

            AppendSegment(titleBuilder, searchTerm, segmentStart, index);

            var valueStart = colonIndex + 1;
            var nextFieldIndex = FindNextField(searchTerm, valueStart);
            var valueEnd = nextFieldIndex < 0 ? searchTerm.Length : nextFieldIndex;
            var rawValue = searchTerm[valueStart..valueEnd].Trim();

            if (criteria.Count >= MaxCriteriaCount)
            {
                return new ParsedSearchQuery { IsValid = false };
            }

            var criterion = ParseCriterion(field, rawValue);
            if (criterion is null)
            {
                return new ParsedSearchQuery { IsValid = false };
            }

            criteria.Add(criterion);
            segmentStart = valueEnd;
            index = valueEnd;
        }

        AppendSegment(titleBuilder, searchTerm, segmentStart, searchTerm.Length);

        var rawTitleWords = SearchTextNormalizer.SplitWords(titleBuilder.ToString());
        if (rawTitleWords.Count > MaxTitleWordCount)
        {
            return new ParsedSearchQuery { IsValid = false };
        }

        var titleWords = rawTitleWords
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        return new ParsedSearchQuery
        {
            TitleWords = titleWords,
            Criteria = criteria
        };
    }

    private static void AppendSegment(
        StringBuilder builder,
        string input,
        int startIndex,
        int endIndex)
    {
        if (endIndex <= startIndex)
        {
            return;
        }

        if (builder.Length > 0)
        {
            builder.Append(' ');
        }

        builder.Append(input, startIndex, endIndex - startIndex);
    }

    private static int FindNextField(string input, int startIndex)
    {
        for (var index = startIndex; index < input.Length; index++)
        {
            if (TryReadField(input, index, out _, out _))
            {
                return index;
            }
        }

        return -1;
    }

    private static bool TryReadField(
        string input,
        int index,
        out string field,
        out int colonIndex)
    {
        field = string.Empty;
        colonIndex = -1;

        if (index > 0 && !char.IsWhiteSpace(input[index - 1]))
        {
            return false;
        }

        foreach (var candidate in FieldNames)
        {
            var colonPosition = index + candidate.Length;
            if (colonPosition >= input.Length || input[colonPosition] != ':')
            {
                continue;
            }

            if (string.Compare(
                    input,
                    index,
                    candidate,
                    0,
                    candidate.Length,
                    StringComparison.OrdinalIgnoreCase) != 0)
            {
                continue;
            }

            field = candidate;
            colonIndex = colonPosition;
            return true;
        }

        return false;
    }

    private static SearchCriterion? ParseCriterion(string field, string value)
    {
        if (value.Length == 0)
        {
            return null;
        }

        return field.ToLowerInvariant() switch
        {
            "genre" or "genres" => ParseTextCriterion(SearchCriterionKind.Genre, value),
            "tag" or "tags" => ParseTextCriterion(SearchCriterionKind.Tag, value),
            "year" => ParseYearCriterion(value),
            _ => null
        };
    }

    private static SearchCriterion? ParseTextCriterion(SearchCriterionKind kind, string value)
    {
        var entries = value.Split(
            ',',
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (entries.Length > MaxCriterionValueCount)
        {
            return null;
        }

        var values = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var entry in entries)
        {
            var words = SearchTextNormalizer.SplitWords(entry);
            if (words.Count == 0)
            {
                continue;
            }

            var normalized = string.Join(' ', words);
            if (seen.Add(normalized))
            {
                values.Add(normalized);
            }
        }

        if (values.Count == 0)
        {
            return null;
        }

        return new SearchCriterion(kind, values, 0, 0);
    }

    private static SearchCriterion? ParseYearCriterion(string value)
    {
        var trimmed = value.Trim();
        if (trimmed.Length == 0)
        {
            return null;
        }

        if (trimmed.Contains('-', StringComparison.Ordinal))
        {
            var parts = trimmed.Split('-', StringSplitOptions.TrimEntries);
            if (parts.Length != 2
                || !TryParseYear(parts[0], out var startYear)
                || !TryParseYear(parts[1], out var endYear))
            {
                return null;
            }

            if (startYear > endYear)
            {
                (startYear, endYear) = (endYear, startYear);
            }

            return new SearchCriterion(SearchCriterionKind.Year, [], startYear, endYear);
        }

        if (trimmed.EndsWith('s') || trimmed.EndsWith('S'))
        {
            var decadeText = trimmed[..^1];
            if (decadeText.Length == 4 && TryParseYear(decadeText, out var decadeStart))
            {
                return new SearchCriterion(SearchCriterionKind.Year, [], decadeStart, decadeStart + 9);
            }

            if (decadeText.Length == 2
                && int.TryParse(
                    decadeText,
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out var shortDecade))
            {
                var century = shortDecade >= 30 ? 1900 : 2000;
                var startYear = century + shortDecade;
                return new SearchCriterion(SearchCriterionKind.Year, [], startYear, startYear + 9);
            }

            return null;
        }

        if (TryParseYear(trimmed, out var year))
        {
            return new SearchCriterion(SearchCriterionKind.Year, [], year, year);
        }

        return null;
    }

    private static bool TryParseYear(string text, out int year)
    {
        year = 0;
        return text.Length == 4
            && int.TryParse(
                text,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out year)
            && year is >= 1000 and <= 9999;
    }
}
