using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Jellyfin.Data.Enums;

namespace Jellyfin.Plugin.CustomSearch.Search;

/// <summary>
/// Parses structured criteria such as genre, tag, year, actor, director, and studio from a search term.
/// </summary>
internal static class SearchQueryParser
{
    private const int MaxSearchTermLength = 1024;
    private const int MaxCriteriaCount = 16;
    private const int MaxTitleWordCount = 16;
    private const int MaxCriterionValueCount = 32;
    private static readonly string[] FieldNames =
    [
        "genre",
        "genres",
        "tag",
        "tags",
        "type",
        "types",
        "year",
        "rating",
        "ratings",
        "actor",
        "actors",
        "director",
        "directors",
        "studio",
        "studios",
        "sort"
    ];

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
        var excludedTitleTerms = new List<string>();
        var excludedWordCount = 0;
        var sortRandom = false;
        var titleBuilder = new StringBuilder();
        var segmentStart = 0;
        var index = 0;
        var inQuotes = false;

        while (index < searchTerm.Length)
        {
            var character = searchTerm[index];
            if (character == '\\' && index + 1 < searchTerm.Length)
            {
                index += 2;
                continue;
            }

            if (character == '"')
            {
                inQuotes = !inQuotes;
                index++;
                continue;
            }

            if (!inQuotes
                && TryReadField(searchTerm, index, out var field, out var colonIndex, out var negated))
            {
                AppendSegment(titleBuilder, searchTerm, segmentStart, index);

                var valueStart = colonIndex + 1;
                var nextFieldIndex = FindNextField(searchTerm, valueStart);
                var valueEnd = nextFieldIndex < 0 ? searchTerm.Length : nextFieldIndex;
                var rawValue = searchTerm[valueStart..valueEnd];

                if (field.Equals("sort", StringComparison.OrdinalIgnoreCase))
                {
                    if (negated
                        || !TryParseSortField(rawValue, out var trailingTitle))
                    {
                        return new ParsedSearchQuery { IsValid = false };
                    }

                    sortRandom = true;
                    if (!ProcessTitleSegment(
                            trailingTitle,
                            titleBuilder,
                            excludedTitleTerms,
                            ref excludedWordCount))
                    {
                        return new ParsedSearchQuery { IsValid = false };
                    }
                }
                else
                {
                    if (criteria.Count >= MaxCriteriaCount
                        || !TryParseCriterion(
                            field,
                            negated,
                            rawValue,
                            out var criterion,
                            out var trailingTitle))
                    {
                        return new ParsedSearchQuery { IsValid = false };
                    }

                    criteria.Add(criterion);
                    if (!ProcessTitleSegment(
                            trailingTitle,
                            titleBuilder,
                            excludedTitleTerms,
                            ref excludedWordCount))
                    {
                        return new ParsedSearchQuery { IsValid = false };
                    }
                }

                segmentStart = valueEnd;
                index = valueEnd;
                inQuotes = false;
                continue;
            }

            if (!inQuotes
                && TryReadNegativeTitleTerm(
                    searchTerm,
                    index,
                    out var rawNegativeTerm,
                    out var negativeEnd,
                    out var malformed))
            {
                if (malformed)
                {
                    return new ParsedSearchQuery { IsValid = false };
                }

                AppendSegment(titleBuilder, searchTerm, segmentStart, index);
                if (!AddExcludedTerm(
                        rawNegativeTerm,
                        excludedTitleTerms,
                        ref excludedWordCount))
                {
                    return new ParsedSearchQuery { IsValid = false };
                }

                segmentStart = negativeEnd;
                index = negativeEnd;
                continue;
            }

            index++;
        }

        AppendSegment(titleBuilder, searchTerm, segmentStart, searchTerm.Length);

        var rawTitleWords = SearchTextNormalizer.SplitWords(titleBuilder.ToString());
        if (rawTitleWords.Count + excludedWordCount > MaxTitleWordCount)
        {
            return new ParsedSearchQuery { IsValid = false };
        }

        var titleWords = rawTitleWords
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        return new ParsedSearchQuery
        {
            TitleWords = titleWords,
            Criteria = criteria,
            ExcludedTitleTerms = excludedTitleTerms,
            SortRandom = sortRandom
        };
    }

    private static bool TryParseSortField(string rawValue, out string trailingTitle)
    {
        trailingTitle = string.Empty;
        if (string.IsNullOrWhiteSpace(rawValue)
            || !TrySplitLastValue(rawValue.Trim(), out var value, out trailingTitle))
        {
            return false;
        }

        return string.Equals(value.Trim(), "random", StringComparison.OrdinalIgnoreCase);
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

    private static bool ProcessTitleSegment(
        string segment,
        StringBuilder titleBuilder,
        List<string> excludedTitleTerms,
        ref int excludedWordCount)
    {
        if (segment.Length == 0)
        {
            return true;
        }

        var segmentStart = 0;
        var index = 0;
        var inQuotes = false;

        while (index < segment.Length)
        {
            var character = segment[index];
            if (character == '\\' && index + 1 < segment.Length)
            {
                index += 2;
                continue;
            }

            if (character == '"')
            {
                inQuotes = !inQuotes;
                index++;
                continue;
            }

            if (!inQuotes
                && TryReadNegativeTitleTerm(
                    segment,
                    index,
                    out var rawNegativeTerm,
                    out var negativeEnd,
                    out var malformed))
            {
                if (malformed)
                {
                    return false;
                }

                AppendSegment(titleBuilder, segment, segmentStart, index);
                if (!AddExcludedTerm(
                        rawNegativeTerm,
                        excludedTitleTerms,
                        ref excludedWordCount))
                {
                    return false;
                }

                segmentStart = negativeEnd;
                index = negativeEnd;
                continue;
            }

            index++;
        }

        AppendSegment(titleBuilder, segment, segmentStart, segment.Length);
        return true;
    }

    private static bool AddExcludedTerm(
        string rawTerm,
        List<string> excludedTitleTerms,
        ref int excludedWordCount)
    {
        var words = SearchTextNormalizer.SplitWords(rawTerm);
        if (words.Count == 0)
        {
            return false;
        }

        excludedWordCount += words.Count;
        excludedTitleTerms.Add(string.Join(' ', words));
        return true;
    }

    private static bool TryReadNegativeTitleTerm(
        string input,
        int index,
        out string rawTerm,
        out int nextIndex,
        out bool malformed)
    {
        rawTerm = string.Empty;
        nextIndex = index;
        malformed = false;

        if (input[index] != '-'
            || (index > 0 && !char.IsWhiteSpace(input[index - 1])))
        {
            return false;
        }

        var start = index + 1;
        if (start >= input.Length || char.IsWhiteSpace(input[start]))
        {
            return false;
        }

        var builder = new StringBuilder();
        if (input[start] == '"')
        {
            var cursor = start + 1;
            while (cursor < input.Length)
            {
                var character = input[cursor];
                if (character == '\\' && cursor + 1 < input.Length)
                {
                    builder.Append(input[cursor + 1]);
                    cursor += 2;
                    continue;
                }

                if (character == '"')
                {
                    cursor++;
                    rawTerm = builder.ToString();
                    nextIndex = cursor;
                    if (rawTerm.Length == 0)
                    {
                        malformed = true;
                    }

                    return true;
                }

                builder.Append(character);
                cursor++;
            }

            malformed = true;
            return true;
        }

        var position = start;
        while (position < input.Length)
        {
            var character = input[position];
            if (character == '\\' && position + 1 < input.Length)
            {
                builder.Append(input[position + 1]);
                position += 2;
                continue;
            }

            if (char.IsWhiteSpace(character))
            {
                break;
            }

            builder.Append(character);
            position++;
        }

        rawTerm = builder.ToString();
        nextIndex = position;
        return rawTerm.Length > 0;
    }

    private static int FindNextField(string input, int startIndex)
    {
        var inQuotes = false;
        for (var index = startIndex; index < input.Length; index++)
        {
            var character = input[index];
            if (character == '\\' && index + 1 < input.Length)
            {
                index++;
                continue;
            }

            if (character == '"')
            {
                inQuotes = !inQuotes;
                continue;
            }

            if (!inQuotes
                && TryReadField(input, index, out _, out _, out _))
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
        out int colonIndex,
        out bool negated)
    {
        field = string.Empty;
        colonIndex = -1;
        negated = false;

        if (index > 0 && !char.IsWhiteSpace(input[index - 1]))
        {
            return false;
        }

        var keyStart = index;
        if (input[keyStart] == '-')
        {
            negated = true;
            keyStart++;
            if (keyStart >= input.Length)
            {
                return false;
            }
        }

        foreach (var candidate in FieldNames)
        {
            var colonPosition = keyStart + candidate.Length;
            if (colonPosition >= input.Length || input[colonPosition] != ':')
            {
                continue;
            }

            if (string.Compare(
                    input,
                    keyStart,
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

        negated = false;
        return false;
    }

    private static bool TryParseCriterion(
        string field,
        bool negated,
        string rawValue,
        out SearchCriterion criterion,
        out string trailingTitle)
    {
        criterion = null!;
        trailingTitle = string.Empty;

        switch (field.ToLowerInvariant())
        {
            case "genre":
            case "genres":
                return TryParseTextCriterion(
                    SearchCriterionKind.Genre,
                    negated,
                    rawValue,
                    out criterion,
                    out trailingTitle);
            case "tag":
            case "tags":
                return TryParseTextCriterion(
                    SearchCriterionKind.Tag,
                    negated,
                    rawValue,
                    out criterion,
                    out trailingTitle);
            case "actor":
            case "actors":
                return TryParseTextCriterion(
                    SearchCriterionKind.Actor,
                    negated,
                    rawValue,
                    out criterion,
                    out trailingTitle);
            case "director":
            case "directors":
                return TryParseTextCriterion(
                    SearchCriterionKind.Director,
                    negated,
                    rawValue,
                    out criterion,
                    out trailingTitle);
            case "studio":
            case "studios":
                return TryParseTextCriterion(
                    SearchCriterionKind.Studio,
                    negated,
                    rawValue,
                    out criterion,
                    out trailingTitle);
            case "type":
            case "types":
                return TryParseTypeCriterion(negated, rawValue, out criterion, out trailingTitle);
            case "year":
                return TryParseYearCriterion(negated, rawValue, out criterion, out trailingTitle);
            case "rating":
            case "ratings":
                return TryParseRatingCriterion(negated, rawValue, out criterion, out trailingTitle);
            default:
                return false;
        }
    }

    private static bool TryParseTextCriterion(
        SearchCriterionKind kind,
        bool negated,
        string rawValue,
        out SearchCriterion criterion,
        out string trailingTitle)
    {
        criterion = null!;
        trailingTitle = string.Empty;

        var parts = SplitCommaParts(rawValue);
        if (parts.Count > MaxCriterionValueCount)
        {
            return false;
        }

        var values = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        for (var index = 0; index < parts.Count; index++)
        {
            string rawEntry;
            if (index < parts.Count - 1)
            {
                rawEntry = parts[index];
            }
            else
            {
                if (string.IsNullOrWhiteSpace(parts[index]))
                {
                    continue;
                }

                if (!TrySplitLastValue(parts[index], out rawEntry, out trailingTitle))
                {
                    return false;
                }
            }

            var words = SearchTextNormalizer.SplitWords(rawEntry);
            if (words.Count == 0)
            {
                continue;
            }

            var normalized = SearchMetadataAliases.NormalizeValue(
                kind,
                string.Join(' ', words));
            if (seen.Add(normalized))
            {
                values.Add(normalized);
            }
        }

        if (values.Count == 0)
        {
            return false;
        }

        criterion = new SearchCriterion(kind, values, [], [], negated);
        return true;
    }

    private static bool TryParseTypeCriterion(
        bool negated,
        string rawValue,
        out SearchCriterion criterion,
        out string trailingTitle)
    {
        criterion = null!;
        trailingTitle = string.Empty;

        var parts = SplitCommaParts(rawValue);
        if (parts.Count > MaxCriterionValueCount)
        {
            return false;
        }

        var values = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        for (var index = 0; index < parts.Count; index++)
        {
            string rawEntry;
            if (index < parts.Count - 1)
            {
                rawEntry = parts[index];
            }
            else
            {
                if (string.IsNullOrWhiteSpace(parts[index]))
                {
                    continue;
                }

                if (!TrySplitLastValue(parts[index], out rawEntry, out trailingTitle))
                {
                    return false;
                }
            }

            if (!TryNormalizeItemType(rawEntry, out var typeKey))
            {
                return false;
            }

            if (seen.Add(typeKey))
            {
                values.Add(typeKey);
            }
        }

        if (values.Count == 0)
        {
            return false;
        }

        criterion = new SearchCriterion(SearchCriterionKind.Type, values, [], [], negated);
        return true;
    }

    private static bool TryNormalizeItemType(string value, out string typeKey)
    {
        typeKey = string.Empty;
        var words = SearchTextNormalizer.SplitWords(value);
        if (words.Count == 0)
        {
            return false;
        }

        var normalized = string.Join(" ", words);
        var alias = normalized switch
        {
            "movie" or "movies" => "movie",
            "series" or "show" or "shows" or "tv show" or "tv shows" => "series",
            "episode" or "episodes" => "episode",
            "person" or "people" => "person",
            "artist" or "artists" or "music artist" or "music artists" => "musicartist",
            "album" or "albums" or "music album" or "music albums" => "musicalbum",
            "boxset" or "box set" or "boxsets" or "box sets" => "boxset",
            "audio" => "audio",
            "folder" or "folders" => "folder",
            _ => normalized.Replace(" ", string.Empty, StringComparison.Ordinal)
        };

        if (!Enum.TryParse<BaseItemKind>(alias, ignoreCase: true, out var kind)
            || !Enum.IsDefined(kind))
        {
            return false;
        }

        typeKey = kind.ToString().ToLowerInvariant();
        return true;
    }

    private static bool TryParseYearCriterion(
        bool negated,
        string rawValue,
        out SearchCriterion criterion,
        out string trailingTitle)
    {
        criterion = null!;
        trailingTitle = string.Empty;

        var parts = SplitCommaParts(rawValue);
        if (parts.Count > MaxCriterionValueCount)
        {
            return false;
        }

        var ranges = new List<SearchYearRange>();

        for (var index = 0; index < parts.Count; index++)
        {
            string rawEntry;
            if (index < parts.Count - 1)
            {
                rawEntry = parts[index].Trim();
            }
            else
            {
                if (string.IsNullOrWhiteSpace(parts[index]))
                {
                    continue;
                }

                if (!TrySplitLastYearExpression(parts[index], out rawEntry, out trailingTitle))
                {
                    return false;
                }
            }

            if (!TryParseYearExpression(rawEntry, out var range))
            {
                return false;
            }

            ranges.Add(range);
        }

        if (ranges.Count == 0)
        {
            return false;
        }

        criterion = new SearchCriterion(SearchCriterionKind.Year, [], ranges, [], negated);
        return true;
    }

    private static bool TryParseRatingCriterion(
        bool negated,
        string rawValue,
        out SearchCriterion criterion,
        out string trailingTitle)
    {
        criterion = null!;
        trailingTitle = string.Empty;

        var parts = SplitCommaParts(rawValue);
        if (parts.Count > MaxCriterionValueCount)
        {
            return false;
        }

        var ranges = new List<SearchRatingRange>();

        for (var index = 0; index < parts.Count; index++)
        {
            string rawEntry;
            if (index < parts.Count - 1)
            {
                rawEntry = parts[index].Trim();
            }
            else
            {
                if (string.IsNullOrWhiteSpace(parts[index]))
                {
                    continue;
                }

                if (!TrySplitLastRatingExpression(parts[index], out rawEntry, out trailingTitle))
                {
                    return false;
                }
            }

            if (!TryParseRatingExpression(rawEntry, out var range))
            {
                return false;
            }

            ranges.Add(range);
        }

        if (ranges.Count == 0)
        {
            return false;
        }

        criterion = new SearchCriterion(SearchCriterionKind.Rating, [], [], ranges, negated);
        return true;
    }

    private static List<string> SplitCommaParts(string rawValue)
    {
        var parts = new List<string>();
        var start = 0;
        var inQuotes = false;

        for (var index = 0; index < rawValue.Length; index++)
        {
            var character = rawValue[index];
            if (character == '\\' && index + 1 < rawValue.Length)
            {
                index++;
                continue;
            }

            if (character == '"')
            {
                inQuotes = !inQuotes;
                continue;
            }

            if (character == ',' && !inQuotes)
            {
                parts.Add(rawValue[start..index]);
                start = index + 1;
            }
        }

        parts.Add(rawValue[start..]);
        return parts;
    }

    private static bool TrySplitLastValue(
        string part,
        out string value,
        out string trailing)
    {
        value = string.Empty;
        trailing = string.Empty;

        var index = 0;
        while (index < part.Length && char.IsWhiteSpace(part[index]))
        {
            index++;
        }

        if (index >= part.Length)
        {
            return false;
        }

        var builder = new StringBuilder();
        if (part[index] == '"')
        {
            index++;
            while (index < part.Length)
            {
                var character = part[index];
                if (character == '\\' && index + 1 < part.Length)
                {
                    builder.Append(part[index + 1]);
                    index += 2;
                    continue;
                }

                if (character == '"')
                {
                    index++;
                    value = builder.ToString();
                    trailing = part[index..].Trim();
                    return true;
                }

                builder.Append(character);
                index++;
            }

            return false;
        }

        while (index < part.Length)
        {
            var character = part[index];
            if (character == '\\' && index + 1 < part.Length)
            {
                builder.Append(part[index + 1]);
                index += 2;
                continue;
            }

            if (char.IsWhiteSpace(character))
            {
                break;
            }

            builder.Append(character);
            index++;
        }

        value = builder.ToString();
        trailing = part[index..].Trim();
        return value.Length > 0;
    }

    private static bool TrySplitLastYearExpression(
        string part,
        out string value,
        out string trailing)
    {
        value = string.Empty;
        trailing = string.Empty;

        var start = 0;
        while (start < part.Length && char.IsWhiteSpace(part[start]))
        {
            start++;
        }

        if (start >= part.Length)
        {
            return false;
        }

        if (part[start] == '"')
        {
            return TrySplitLastValue(part, out value, out trailing);
        }

        var trimmed = part[start..].TrimEnd();
        for (var end = trimmed.Length; end > 0; end--)
        {
            if (end < trimmed.Length && !char.IsWhiteSpace(trimmed[end]))
            {
                continue;
            }

            var candidate = trimmed[..end].TrimEnd();
            if (candidate.Length == 0 || !TryParseYearExpression(candidate, out _))
            {
                continue;
            }

            value = candidate;
            trailing = trimmed[end..].Trim();
            return true;
        }

        return false;
    }

    private static bool TrySplitLastRatingExpression(
        string part,
        out string value,
        out string trailing)
    {
        value = string.Empty;
        trailing = string.Empty;

        var start = 0;
        while (start < part.Length && char.IsWhiteSpace(part[start]))
        {
            start++;
        }

        if (start >= part.Length)
        {
            return false;
        }

        if (part[start] == '"')
        {
            return TrySplitLastValue(part, out value, out trailing);
        }

        var trimmed = part[start..].TrimEnd();
        for (var end = trimmed.Length; end > 0; end--)
        {
            if (end < trimmed.Length && !char.IsWhiteSpace(trimmed[end]))
            {
                continue;
            }

            var candidate = trimmed[..end].TrimEnd();
            if (candidate.Length == 0 || !TryParseRatingExpression(candidate, out _))
            {
                continue;
            }

            value = candidate;
            trailing = trimmed[end..].Trim();
            return true;
        }

        return false;
    }

    private static bool TryParseRatingExpression(string text, out SearchRatingRange range)
    {
        range = new SearchRatingRange(null, false, null, false);
        var trimmed = text.Trim();
        if (trimmed.Length == 0)
        {
            return false;
        }

        if (trimmed.StartsWith(">=", StringComparison.Ordinal))
        {
            if (!TryParseRatingValue(trimmed[2..], out var value))
            {
                return false;
            }

            range = new SearchRatingRange(value, false, null, false);
            return true;
        }

        if (trimmed.StartsWith("<=", StringComparison.Ordinal))
        {
            if (!TryParseRatingValue(trimmed[2..], out var value))
            {
                return false;
            }

            range = new SearchRatingRange(null, false, value, false);
            return true;
        }

        if (trimmed.StartsWith('>'))
        {
            if (!TryParseRatingValue(trimmed[1..], out var value))
            {
                return false;
            }

            range = new SearchRatingRange(value, true, null, false);
            return true;
        }

        if (trimmed.StartsWith('<'))
        {
            if (!TryParseRatingValue(trimmed[1..], out var value))
            {
                return false;
            }

            range = new SearchRatingRange(null, false, value, true);
            return true;
        }

        if (trimmed.Contains('-', StringComparison.Ordinal))
        {
            var parts = trimmed.Split('-', StringSplitOptions.TrimEntries);
            if (parts.Length != 2
                || !TryParseRatingValue(parts[0], out var min)
                || !TryParseRatingValue(parts[1], out var max))
            {
                return false;
            }

            if (min > max)
            {
                (min, max) = (max, min);
            }

            range = new SearchRatingRange(min, false, max, false);
            return true;
        }

        if (TryParseRatingValue(trimmed, out var exact))
        {
            range = new SearchRatingRange(exact, false, exact, false);
            return true;
        }

        return false;
    }

    private static bool TryParseRatingValue(string text, out float value)
    {
        return float.TryParse(
                text.Trim(),
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out value)
            && float.IsFinite(value)
            && value is >= 0f and <= 10f;
    }

    private static bool TryParseYearExpression(string text, out SearchYearRange range)
    {
        range = new SearchYearRange(null, null);
        var trimmed = text.Trim();
        if (trimmed.Length == 0)
        {
            return false;
        }

        if (trimmed.StartsWith(">=", StringComparison.Ordinal))
        {
            if (!TryParseYear(trimmed[2..].Trim(), out var year))
            {
                return false;
            }

            range = new SearchYearRange(year, null);
            return true;
        }

        if (trimmed.StartsWith("<=", StringComparison.Ordinal))
        {
            if (!TryParseYear(trimmed[2..].Trim(), out var year))
            {
                return false;
            }

            range = new SearchYearRange(null, year);
            return true;
        }

        if (trimmed.StartsWith('>'))
        {
            if (!TryParseYear(trimmed[1..].Trim(), out var year))
            {
                return false;
            }

            range = new SearchYearRange(year + 1, null);
            return true;
        }

        if (trimmed.StartsWith('<'))
        {
            if (!TryParseYear(trimmed[1..].Trim(), out var year))
            {
                return false;
            }

            range = new SearchYearRange(null, year - 1);
            return true;
        }

        if (trimmed.Contains('-', StringComparison.Ordinal))
        {
            var parts = trimmed.Split('-', StringSplitOptions.TrimEntries);
            if (parts.Length != 2
                || !TryParseYear(parts[0], out var startYear)
                || !TryParseYear(parts[1], out var endYear))
            {
                return false;
            }

            if (startYear > endYear)
            {
                (startYear, endYear) = (endYear, startYear);
            }

            range = new SearchYearRange(startYear, endYear);
            return true;
        }

        if (trimmed.EndsWith('s') || trimmed.EndsWith('S'))
        {
            var decadeText = trimmed[..^1];
            if (decadeText.Length == 4 && TryParseYear(decadeText, out var decadeStart))
            {
                range = new SearchYearRange(decadeStart, decadeStart + 9);
                return true;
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
                range = new SearchYearRange(startYear, startYear + 9);
                return true;
            }

            return false;
        }

        if (TryParseYear(trimmed, out var exactYear))
        {
            range = new SearchYearRange(exactYear, exactYear);
            return true;
        }

        return false;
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
