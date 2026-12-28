// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: Phase 2.1 — text search

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Chuvadi.Pdf.Documents;

namespace Chuvadi.Pdf.Rendering.DisplayList;

/// <summary>
/// Searches the text of a <see cref="PdfDocument"/> by page, streaming
/// matches asynchronously.
/// </summary>
/// <remarks>
/// Reads the page's text in reading order, performs a sliding-window string
/// search, and emits matches as they're found. Cancellation is checked
/// between pages and between matches.
/// <para>
/// Since 3.38.0, text that the PDF gives a replacement for (/ActualText) is
/// searched as that replacement, and a space is read between two pieces of
/// text only where there is a gap or a new line between them. A query is also
/// found with a space where two pieces touch, without one across a gap too narrow
/// to be sure of, and where its words follow each other in the order the page is
/// drawn in or in the order of its lines.
/// </para>
/// </remarks>
public static class DocumentSearch
{
    /// <summary>Searches the document for occurrences of <paramref name="query"/>.</summary>
    public static async IAsyncEnumerable<SearchMatch> SearchAsync(
        PdfDocument document,
        string query,
        SearchOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(query);

        SearchOptions opts = options ?? new SearchOptions();
        if (query.Length == 0) { yield break; }

        int startPage = Math.Max(0, opts.PageRangeStart ?? 0);
        int endPage = Math.Min(document.PageCount, opts.PageRangeEnd ?? document.PageCount);

        StringComparison comparison = opts.CaseSensitive
            ? StringComparison.Ordinal
            : StringComparison.OrdinalIgnoreCase;

        for (int pageIdx = startPage; pageIdx < endPage; pageIdx++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // The page's logical text, and where each character came from.
            SearchPageText page = await Task.Run(() => ReadPage(document, pageIdx), cancellationToken)
                .ConfigureAwait(false);
            string text = page.Text;

            if (text.Length == 0) { continue; }

            // Compare in compatibility decomposition when asked (3.29); the
            // folded text maps each of its characters back to the page text.
            string haystack = text;
            string needle = query;
            List<int>? origin = null;
            if (opts.MatchCompatibilityForms)
            {
                origin = new List<int>(text.Length);
                haystack = Fold(text, origin);
                needle = Fold(query, null);
                if (needle.Length == 0) { continue; }
            }

            foreach (SearchMatch match in FindOnPage(page, pageIdx, haystack, origin, needle, comparison, opts.WholeWord))
            {
                yield return match;
                cancellationToken.ThrowIfCancellationRequested();
            }
        }
    }

    // The matches in the page's text, and those that only another reading of the
    // page has, in the order of the text.
    private static List<SearchMatch> FindOnPage(
        SearchPageText page, int pageIdx, string haystack, List<int>? origin, string needle, StringComparison comparison, bool wholeWord)
    {
        List<SearchMatch> matches = new List<SearchMatch>();
        int from = 0;
        while (from <= haystack.Length)
        {
            int foundAt = haystack.IndexOf(needle, from, comparison);
            if (foundAt < 0) { break; }
            (int matchIdx, int matchLen) = origin is null
                ? (foundAt, needle.Length)
                : ToPageText(page.Text, origin, foundAt, needle.Length);
            if (!wholeWord
                || (IsWholeWord(page, matchIdx, matchLen) && !EndsInsideALetter(haystack, origin, foundAt + needle.Length)))
            {
                matches.Add(new SearchMatch(pageIdx, matchIdx, matchLen, page.Boxes(matchIdx, matchLen)));
            }

            from = foundAt + Math.Max(1, needle.Length);
        }

        SearchLetters.Query query = new SearchLetters.Query(needle);
        if (query.Letters.Length == 0 || needle.Length == 1) { return matches; }

        // A match in another reading that shares characters with one already found
        // is not another match.
        int inTheText = matches.Count;
        bool[] found = new bool[page.Text.Length];
        foreach (SearchMatch match in matches)
        {
            Array.Fill(found, true, match.CharacterOffset, match.Length);
        }

        SearchLetters letters = page.Letters(haystack, origin);
        foreach (int[] places in OtherMatches(page, letters, found, query, comparison, wholeWord))
        {
            // The match is one stretch of the text; it can hold a space the query has not.
            int length = EndOfCharacter(page.Text, places[^1]) - places[0];
            matches.Add(new SearchMatch(pageIdx, places[0], length, page.Boxes(places[0], length)));
        }

        foreach (SearchLetters order in page.OtherOrders(letters))
        {
            foreach (int[] places in OtherMatches(page, order, found, query, comparison, wholeWord))
            {
                matches.Add(new SearchMatch(pageIdx, places[0], places.Length, page.Boxes(places)));
            }
        }

        return matches.Count == inTheText ? matches : matches.OrderBy(match => match.CharacterOffset).ToList();
    }

    // The matches in a reading that are not found yet, each as the places of its
    // characters in the page's text. They are marked as found.
    private static IEnumerable<int[]> OtherMatches(
        SearchPageText page, SearchLetters letters, bool[] found, SearchLetters.Query query, StringComparison comparison, bool wholeWord)
    {
        int count = query.Letters.Length;
        for (int at = letters.Find(query, 0, comparison); at >= 0; at = letters.Find(query, at + count, comparison))
        {
            int[] places = Enumerable.Range(at, count).Select(letters.At).Distinct().ToArray();
            if (Array.Exists(places, place => found[place]) || (wholeWord && !IsWholeWord(page, letters, query, at)))
            {
                continue;
            }

            foreach (int place in places)
            {
                found[place] = true;
            }

            yield return places;
        }
    }

    // As GetTextRuns, within the document's limits, but with the /ActualText.
    private static SearchPageText ReadPage(PdfDocument document, int pageIdx)
    {
        using Chuvadi.Pdf.Primitives.PdfWorkScope scope = Chuvadi.Pdf.Primitives.PdfWorkScope.Enter(document.Objects.Limits, onWarning: document.Objects.OnWarning);
        return SearchPageText.Build(TextRunExtractor.Extract(DisplayListBuilder.BuildForSearch(document, pageIdx)));
    }

    // The compatibility decomposition (NFKD) of each character, the minus
    // sign read as a hyphen-minus; origin receives, for each folded
    // character, the index of the page-text character it came from.
    private static string Fold(string text, List<int>? origin)
    {
        System.Text.StringBuilder sb = new(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c < 0x80)
            {
                sb.Append(c);
                origin?.Add(i);
                continue;
            }

            int width = char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]) ? 2 : 1;

            // A lone surrogate cannot be normalised: kept as it is.
            string folded = width == 1 && char.IsSurrogate(c)
                ? c.ToString()
                : text.Substring(i, width).Normalize(System.Text.NormalizationForm.FormKD).Replace('\u2212', '-');
            foreach (char f in folded)
            {
                sb.Append(f);
                origin?.Add(i);
            }

            i += width - 1;
        }

        return sb.ToString();
    }

    // A match in the folded text as a start and length in the page text.
    private static (int Start, int Length) ToPageText(string text, List<int> origin, int start, int length)
    {
        int first = origin[start];
        return (first, EndOfCharacter(text, origin[start + length - 1]) - first);
    }

    private static int EndOfCharacter(string text, int at) =>
        at + (char.IsHighSurrogate(text[at]) && at + 1 < text.Length ? 2 : 1);

    private static bool IsWholeWord(SearchPageText page, int start, int length) =>
        IsWordStart(page, start) && IsWordEnd(page, start + length);

    // The same for a match in another reading: its ends are held against the page's text.
    private static bool IsWholeWord(SearchPageText page, SearchLetters letters, SearchLetters.Query query, int at)
    {
        int last = at + query.Letters.Length - 1;
        return (query.StartsWithSpace || IsWordStart(page, letters.At(at)))
            && (query.EndsWithSpace
                || (IsWordEnd(page, EndOfCharacter(page.Text, letters.At(last))) && !letters.EndsInsideALetter(last)));
    }

    private static bool IsWordStart(SearchPageText page, int start)
    {
        string text = page.Text;
        return start == 0 || !IsPartOfAWord(text[start - 1]) || (page.IsWordEdge(start) && !IsMark(text[start]));
    }

    private static bool IsWordEnd(SearchPageText page, int end)
    {
        // An accent left over is not looked at, whether it is part of the letter
        // (as é is one character) or stands after it.
        string text = page.Text;
        while (end < text.Length && IsAccent(text[end])) { end++; }
        return end >= text.Length || !IsPartOfAWord(text[end]) || (page.IsWordEdge(end) && !IsMark(text[end]));
    }

    // Letters, digits, and what belongs to the letter before it: vowel signs,
    // viramas and other combining marks, and the joiners used with them (since
    // 3.38.0; before, a word ended at its first vowel sign).
    private static bool IsPartOfAWord(char c) => char.IsLetterOrDigit(c) || c is '\u200C' or '\u200D' || IsMark(c);

    // Combining Diacritical Marks: the accents of Latin, Greek and Cyrillic letters, and
    // the marks and variation selectors used with symbols (1 with a keycap is still 1).
    private static bool IsAccent(char c) => c is (>= '\u0300' and <= '\u036F') or (>= '\u1AB0' and <= '\u1AFF')
        or (>= '\u1DC0' and <= '\u1DFF') or (>= '\u20D0' and <= '\u20FF') or (>= '\uFE00' and <= '\uFE0F') or (>= '\uFE20' and <= '\uFE2F');

    private static bool IsMark(char c) => char.GetUnicodeCategory(c) is System.Globalization.UnicodeCategory.NonSpacingMark
        or System.Globalization.UnicodeCategory.SpacingCombiningMark
        or System.Globalization.UnicodeCategory.EnclosingMark;

    // A vowel sign of two parts is one character of the page and two of the folded
    // text (ொ is ெ and ா), so a match can end between them: மெ is not a word of மொழி.
    private static bool EndsInsideALetter(string folded, List<int>? origin, int end) =>
        origin is not null && end < folded.Length && origin[end] == origin[end - 1]
        && char.GetUnicodeCategory(folded[end]) == System.Globalization.UnicodeCategory.SpacingCombiningMark;
}
