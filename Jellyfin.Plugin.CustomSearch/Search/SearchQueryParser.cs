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
        "writer",
        "writers",
        "producer",
        "producers",
        "composer",
        "composers",
        "officialrating",
        "officialratings",
        "parentalrating",
        "parentalratings",
        "mpaa",
        "runtime",
        "runtimes",
        "album",
        "albums",
        "artist",
        "artists",
        "track",
        "tracks",
        "title",
        "titles",
        "country",
        "countries",
        "productionlocation",
        "productionlocations",
        "language",
        "languages",
        "audiolanguage",
        "audiolanguages",
        "sublanguage",
        "sublanguages",
        "subtitlelanguage",
        "subtitlelanguages",
        "person",
        "people",
        "gueststar",
        "gueststars",
        "collection",
        "collections",
        "boxset",
        "boxsets",
        "imdb",
        "imdbid",
        "imdbids",
        "tmdb",
        "tmdbid",
        "tmdbids",
        "tvdb",
        "tvdbid",
        "tvdbids",
        "anidb",
        "anidbid",
        "anidbids",
        "providerid",
        "providerids",
        "seen",
        "unseen",
        "watched",
        "unwatched",
        "played",
        "unplayed",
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
        var anyGroups = new List<SearchCriterionGroup>();
        var excludedTitleTerms = new List<string>();
        var excludedWordCount = 0;
        var criteriaCount = 0;
        var sortField = SearchSortField.Relevance;
        var sortDescending = false;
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
                && TryReadAnyGroup(
                    searchTerm,
                    index,
                    out var groupContent,
                    out var groupEnd,
                    out var groupMalformed))
            {
                if (groupMalformed)
                {
                    return new ParsedSearchQuery { IsValid = false };
                }

                AppendSegment(titleBuilder, searchTerm, segmentStart, index);
                var groupQuery = Parse(groupContent);
                if (!groupQuery.IsValid
                    || groupQuery.Criteria.Count == 0
                    || groupQuery.TitleWords.Count > 0
                    || groupQuery.TitlePhrases.Count > 0
                    || groupQuery.AnyGroups.Count > 0
                    || groupQuery.ExcludedTitleTerms.Count > 0
                    || groupQuery.SortField != SearchSortField.Relevance
                    || criteriaCount + groupQuery.Criteria.Count > MaxCriteriaCount)
                {
                    return new ParsedSearchQuery { IsValid = false };
                }

                criteriaCount += groupQuery.Criteria.Count;
                anyGroups.Add(new SearchCriterionGroup(groupQuery.Criteria));
                segmentStart = groupEnd;
                index = groupEnd;
                inQuotes = false;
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
                        || !TryParseSortField(
                            rawValue,
                            out sortField,
                            out sortDescending,
                            out var trailingTitle))
                    {
                        return new ParsedSearchQuery { IsValid = false };
                    }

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
                    if (criteriaCount >= MaxCriteriaCount
                        || !TryParseCriterion(
                            field,
                            negated,
                            rawValue,
                            out var criterion,
                            out var trailingTitle))
                    {
                        return new ParsedSearchQuery { IsValid = false };
                    }

                    criteriaCount++;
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

        if (!TryExtractTitlePhrases(
                titleBuilder.ToString(),
                out var unquotedTitle,
                out var titlePhrases))
        {
            return new ParsedSearchQuery { IsValid = false };
        }

        var rawTitleWords = new List<string>();
        foreach (var word in SearchTextNormalizer.SplitWords(unquotedTitle))
        {
            if (IsImdbId(word))
            {
                if (criteriaCount >= MaxCriteriaCount)
                {
                    return new ParsedSearchQuery { IsValid = false };
                }

                criteriaCount++;
                criteria.Add(new SearchCriterion(
                    SearchCriterionKind.ProviderId,
                    ["imdb:" + word],
                    [],
                    [],
                    [],
                    IsNegated: false));
            }
            else
            {
                rawTitleWords.Add(word);
            }
        }

        foreach (var phrase in titlePhrases)
        {
            for (var phraseIndex = 0; phraseIndex < phrase.Count; phraseIndex++)
            {
                rawTitleWords.Add(phrase[phraseIndex]);
            }
        }

        if (rawTitleWords.Count + excludedWordCount > MaxTitleWordCount)
        {
            return new ParsedSearchQuery { IsValid = false };
        }

        var titleWords = rawTitleWords
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var normalizedPhrases = titlePhrases
            .Select(phrase => (IReadOnlyList<string>)phrase)
            .ToArray();

        return new ParsedSearchQuery
        {
            TitleWords = titleWords,
            TitlePhrases = normalizedPhrases,
            Criteria = criteria,
            AnyGroups = anyGroups,
            ExcludedTitleTerms = excludedTitleTerms,
            SortField = sortField,
            SortDescending = sortDescending
        };
    }

    private static bool TryParseSortField(
        string rawValue,
        out SearchSortField sortField,
        out bool sortDescending,
        out string trailingTitle)
    {
        sortField = SearchSortField.Relevance;
        sortDescending = false;
        trailingTitle = string.Empty;
        if (string.IsNullOrWhiteSpace(rawValue)
            || !TrySplitLastValue(rawValue.Trim(), out var value, out trailingTitle))
        {
            return false;
        }

        switch (value.Trim().ToLowerInvariant())
        {
            case "random":
                sortField = SearchSortField.Random;
                return true;
            case "year":
            case "year-desc":
                sortField = SearchSortField.Year;
                sortDescending = true;
                return true;
            case "year-asc":
                sortField = SearchSortField.Year;
                return true;
            case "rating":
            case "rating-desc":
                sortField = SearchSortField.Rating;
                sortDescending = true;
                return true;
            case "rating-asc":
                sortField = SearchSortField.Rating;
                return true;
            case "title":
            case "title-asc":
            case "name":
            case "name-asc":
                sortField = SearchSortField.Title;
                return true;
            case "title-desc":
            case "name-desc":
                sortField = SearchSortField.Title;
                sortDescending = true;
                return true;
            case "runtime":
            case "runtime-asc":
                sortField = SearchSortField.Runtime;
                return true;
            case "runtime-desc":
                sortField = SearchSortField.Runtime;
                sortDescending = true;
                return true;
            default:
                return false;
        }
    }

    private static bool TryExtractTitlePhrases(
        string rawTitle,
        out string unquotedTitle,
        out List<IReadOnlyList<string>> phrases)
    {
        var textBuilder = new StringBuilder(rawTitle.Length);
        var phraseBuilder = new StringBuilder();
        phrases = [];
        var inQuotes = false;

        for (var index = 0; index < rawTitle.Length; index++)
        {
            var character = rawTitle[index];
            if (character == '\\' && index + 1 < rawTitle.Length)
            {
                if (inQuotes)
                {
                    phraseBuilder.Append(rawTitle[index + 1]);
                }
                else
                {
                    textBuilder.Append(rawTitle[index + 1]);
                }

                index++;
                continue;
            }

            if (character == '"')
            {
                if (inQuotes)
                {
                    var words = SearchTextNormalizer.SplitWords(phraseBuilder.ToString());
                    if (words.Count > 0)
                    {
                        phrases.Add(words);
                    }

                    phraseBuilder.Clear();
                    textBuilder.Append(' ');
                }
                else
                {
                    textBuilder.Append(' ');
                }

                inQuotes = !inQuotes;
                continue;
            }

            if (inQuotes)
            {
                phraseBuilder.Append(character);
            }
            else
            {
                textBuilder.Append(character);
            }
        }

        if (inQuotes)
        {
            unquotedTitle = string.Empty;
            return false;
        }

        unquotedTitle = textBuilder.ToString();
        return true;
    }

    private static bool TryReadAnyGroup(
        string input,
        int index,
        out string content,
        out int nextIndex,
        out bool malformed)
    {
        const string Prefix = "any:(";
        content = string.Empty;
        nextIndex = index;
        malformed = false;

        if (index > 0 && !char.IsWhiteSpace(input[index - 1]))
        {
            return false;
        }

        if (index + Prefix.Length > input.Length
            || string.Compare(input, index, Prefix, 0, Prefix.Length, StringComparison.OrdinalIgnoreCase) != 0)
        {
            return false;
        }

        var start = index + Prefix.Length;
        var inQuotes = false;
        for (var cursor = start; cursor < input.Length; cursor++)
        {
            var character = input[cursor];
            if (character == '\\' && cursor + 1 < input.Length)
            {
                cursor++;
                continue;
            }

            if (character == '"')
            {
                inQuotes = !inQuotes;
                continue;
            }

            if (inQuotes)
            {
                continue;
            }

            if (character == '(')
            {
                malformed = true;
                nextIndex = input.Length;
                return true;
            }

            if (character == ')')
            {
                content = input[start..cursor];
                nextIndex = cursor + 1;
                return true;
            }
        }

        malformed = true;
        nextIndex = input.Length;
        return true;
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
            case "writer":
            case "writers":
                return TryParseTextCriterion(
                    SearchCriterionKind.Writer,
                    negated,
                    rawValue,
                    out criterion,
                    out trailingTitle);
            case "producer":
            case "producers":
                return TryParseTextCriterion(
                    SearchCriterionKind.Producer,
                    negated,
                    rawValue,
                    out criterion,
                    out trailingTitle);
            case "composer":
            case "composers":
                return TryParseTextCriterion(
                    SearchCriterionKind.Composer,
                    negated,
                    rawValue,
                    out criterion,
                    out trailingTitle);
            case "officialrating":
            case "officialratings":
            case "parentalrating":
            case "parentalratings":
            case "mpaa":
                return TryParseTextCriterion(
                    SearchCriterionKind.OfficialRating,
                    negated,
                    rawValue,
                    out criterion,
                    out trailingTitle);
            case "album":
            case "albums":
                return TryParseTextCriterion(
                    SearchCriterionKind.Album,
                    negated,
                    rawValue,
                    out criterion,
                    out trailingTitle);
            case "artist":
            case "artists":
                return TryParseTextCriterion(
                    SearchCriterionKind.Artist,
                    negated,
                    rawValue,
                    out criterion,
                    out trailingTitle);
            case "track":
            case "tracks":
                return TryParseTextCriterion(
                    SearchCriterionKind.Track,
                    negated,
                    rawValue,
                    out criterion,
                    out trailingTitle);
            case "title":
            case "titles":
                return TryParseTextCriterion(
                    SearchCriterionKind.Title,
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
            case "runtime":
            case "runtimes":
                return TryParseRuntimeCriterion(negated, rawValue, out criterion, out trailingTitle);
            case "country":
            case "countries":
            case "productionlocation":
            case "productionlocations":
                return TryParseTextCriterion(
                    SearchCriterionKind.Country,
                    negated,
                    rawValue,
                    out criterion,
                    out trailingTitle);
            case "language":
            case "languages":
                return TryParseTextCriterion(
                    SearchCriterionKind.Language,
                    negated,
                    rawValue,
                    out criterion,
                    out trailingTitle);
            case "audiolanguage":
            case "audiolanguages":
                return TryParseTextCriterion(
                    SearchCriterionKind.AudioLanguage,
                    negated,
                    rawValue,
                    out criterion,
                    out trailingTitle);
            case "sublanguage":
            case "sublanguages":
            case "subtitlelanguage":
            case "subtitlelanguages":
                return TryParseTextCriterion(
                    SearchCriterionKind.SubtitleLanguage,
                    negated,
                    rawValue,
                    out criterion,
                    out trailingTitle);
            case "person":
            case "people":
                return TryParseTextCriterion(
                    SearchCriterionKind.Person,
                    negated,
                    rawValue,
                    out criterion,
                    out trailingTitle);
            case "gueststar":
            case "gueststars":
                return TryParseTextCriterion(
                    SearchCriterionKind.GuestStar,
                    negated,
                    rawValue,
                    out criterion,
                    out trailingTitle);
            case "collection":
            case "collections":
            case "boxset":
            case "boxsets":
                return TryParseTextCriterion(
                    SearchCriterionKind.Collection,
                    negated,
                    rawValue,
                    out criterion,
                    out trailingTitle);
            case "imdb":
            case "imdbid":
            case "imdbids":
                return TryParseProviderIdCriterion("imdb", negated, rawValue, out criterion, out trailingTitle);
            case "tmdb":
            case "tmdbid":
            case "tmdbids":
                return TryParseProviderIdCriterion("tmdb", negated, rawValue, out criterion, out trailingTitle);
            case "tvdb":
            case "tvdbid":
            case "tvdbids":
                return TryParseProviderIdCriterion("tvdb", negated, rawValue, out criterion, out trailingTitle);
            case "anidb":
            case "anidbid":
            case "anidbids":
                return TryParseProviderIdCriterion("anidb", negated, rawValue, out criterion, out trailingTitle);
            case "providerid":
            case "providerids":
                return TryParseProviderIdCriterion(null, negated, rawValue, out criterion, out trailingTitle);
            case "seen":
            case "watched":
            case "played":
                return TryParseSeenCriterion(negated, rawValue, invert: false, out criterion, out trailingTitle);
            case "unseen":
            case "unwatched":
            case "unplayed":
                return TryParseSeenCriterion(negated, rawValue, invert: true, out criterion, out trailingTitle);
            default:
                return false;
        }
    }

    private static bool TryParseProviderIdCriterion(
        string? provider,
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

            if (!TryNormalizeProviderId(provider, rawEntry, out var normalized))
            {
                return false;
            }

            if (seen.Add(normalized))
            {
                values.Add(normalized);
            }
        }

        if (values.Count == 0)
        {
            return false;
        }

        criterion = new SearchCriterion(SearchCriterionKind.ProviderId, values, [], [], [], negated);
        return true;
    }

    private static bool TryNormalizeProviderId(
        string? fieldProvider,
        string rawEntry,
        out string normalized)
    {
        normalized = string.Empty;
        var provider = fieldProvider;
        var valueText = rawEntry.Trim();
        if (valueText.Length == 0)
        {
            return false;
        }

        if (provider is null)
        {
            var separator = valueText.IndexOfAny(['=', ':']);
            if (separator <= 0 || separator >= valueText.Length - 1)
            {
                return false;
            }

            provider = valueText[..separator];
            valueText = valueText[(separator + 1)..];
        }

        var normalizedProvider = new StringBuilder(provider.Length);
        foreach (var character in provider.Trim())
        {
            if (char.IsLetterOrDigit(character))
            {
                normalizedProvider.Append(char.ToLowerInvariant(character));
            }
        }

        var valueWords = SearchTextNormalizer.SplitWords(valueText);
        if (normalizedProvider.Length == 0 || valueWords.Count != 1)
        {
            return false;
        }

        normalized = normalizedProvider + ":" + valueWords[0];
        return true;
    }

    private static bool IsImdbId(string word)
    {
        if (word.Length is < 9 or > 12
            || !word.StartsWith("tt", StringComparison.Ordinal))
        {
            return false;
        }

        for (var index = 2; index < word.Length; index++)
        {
            if (!char.IsAsciiDigit(word[index]))
            {
                return false;
            }
        }

        return true;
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

        criterion = new SearchCriterion(kind, values, [], [], [], negated);
        return true;
    }

    private static bool TryParseSeenCriterion(
        bool negated,
        string rawValue,
        bool invert,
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

            if (!TryNormalizeSeenValue(rawEntry, out var value))
            {
                return false;
            }

            if (invert)
            {
                value = value == "true" ? "false" : "true";
            }

            if (seen.Add(value))
            {
                values.Add(value);
            }
        }

        if (values.Count == 0)
        {
            return false;
        }

        criterion = new SearchCriterion(SearchCriterionKind.Seen, values, [], [], [], negated);
        return true;
    }

    private static bool TryNormalizeSeenValue(string rawValue, out string value)
    {
        value = string.Empty;
        var words = SearchTextNormalizer.SplitWords(rawValue);
        if (words.Count != 1)
        {
            return false;
        }

        switch (words[0])
        {
            case "true":
            case "yes":
            case "y":
            case "1":
            case "seen":
            case "watched":
            case "played":
                value = "true";
                return true;
            case "false":
            case "no":
            case "n":
            case "0":
            case "unseen":
            case "unwatched":
            case "unplayed":
                value = "false";
                return true;
            default:
                return false;
        }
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

        criterion = new SearchCriterion(SearchCriterionKind.Type, values, [], [], [], negated);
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

        criterion = new SearchCriterion(SearchCriterionKind.Year, [], ranges, [], [], negated);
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

        criterion = new SearchCriterion(SearchCriterionKind.Rating, [], [], ranges, [], negated);
        return true;
    }

    private static bool TryParseRuntimeCriterion(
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

        var ranges = new List<SearchRuntimeRange>();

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

                if (!TrySplitLastRuntimeExpression(parts[index], out rawEntry, out trailingTitle))
                {
                    return false;
                }
            }

            if (!TryParseRuntimeExpression(rawEntry, out var range))
            {
                return false;
            }

            ranges.Add(range);
        }

        if (ranges.Count == 0)
        {
            return false;
        }

        criterion = new SearchCriterion(SearchCriterionKind.Runtime, [], [], [], ranges, negated);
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

    private static bool TrySplitLastRuntimeExpression(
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
            if (candidate.Length == 0 || !TryParseRuntimeExpression(candidate, out _))
            {
                continue;
            }

            value = candidate;
            trailing = trimmed[end..].Trim();
            return true;
        }

        return false;
    }

    private static bool TryParseRuntimeExpression(string text, out SearchRuntimeRange range)
    {
        range = new SearchRuntimeRange(null, null);
        var trimmed = text.Trim();
        if (trimmed.Length == 0)
        {
            return false;
        }

        if (trimmed.StartsWith(">=", StringComparison.Ordinal))
        {
            if (!TryParseRuntimeValue(trimmed[2..], out var value))
            {
                return false;
            }

            range = new SearchRuntimeRange(value, null);
            return true;
        }

        if (trimmed.StartsWith("<=", StringComparison.Ordinal))
        {
            if (!TryParseRuntimeValue(trimmed[2..], out var value))
            {
                return false;
            }

            range = new SearchRuntimeRange(null, value);
            return true;
        }

        if (trimmed.StartsWith('>'))
        {
            if (!TryParseRuntimeValue(trimmed[1..], out var value))
            {
                return false;
            }

            range = new SearchRuntimeRange(value + 1, null);
            return true;
        }

        if (trimmed.StartsWith('<'))
        {
            if (!TryParseRuntimeValue(trimmed[1..], out var value) || value == 0)
            {
                return false;
            }

            range = new SearchRuntimeRange(null, value - 1);
            return true;
        }

        if (trimmed.Contains('-', StringComparison.Ordinal))
        {
            var parts = trimmed.Split('-', StringSplitOptions.TrimEntries);
            if (parts.Length != 2
                || !TryParseRuntimeValue(parts[0], out var min)
                || !TryParseRuntimeValue(parts[1], out var max))
            {
                return false;
            }

            if (min > max)
            {
                (min, max) = (max, min);
            }

            range = new SearchRuntimeRange(min, max);
            return true;
        }

        if (TryParseRuntimeValue(trimmed, out var exact))
        {
            range = new SearchRuntimeRange(exact, exact);
            return true;
        }

        return false;
    }

    private static bool TryParseRuntimeValue(string text, out int value)
    {
        value = 0;
        return int.TryParse(
                text.Trim(),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out value)
            && value is >= 0 and <= 100000;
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
