// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.38.0 (D-1065) — a page without its spaces, for the places where a
//        space can be read or not.

using System;
using System.Collections.Generic;
using System.Text;

namespace Chuvadi.Pdf.Rendering.DisplayList;

/// <summary>What stands between two letters of a page.</summary>
internal enum LetterGap
{
    /// <summary>Nothing: a query with a space here does not match.</summary>
    None,

    /// <summary>
    /// Two pieces of text that touch, or a gap that can be the kern of a logo or a
    /// very tight word space: a query matches with a space here, and without.
    /// </summary>
    Either,

    /// <summary>A space, or a new line: a query without a space here does not match.</summary>
    Space,
}

/// <summary>
/// The letters of a page in one reading order, with the gap before each. A query
/// is found by its letters, and then its spaces are held against the gaps.
/// </summary>
internal sealed class SearchLetters
{
    private readonly StringBuilder _builder = new StringBuilder();
    private readonly List<int> _at = new List<int>();
    private readonly List<LetterGap> _gaps = new List<LetterGap>();
    private string? _letters;

    /// <summary>How many letters there are.</summary>
    internal int Count => _at.Count;

    /// <summary>Adds a letter that stands at <paramref name="at"/> in the page's text.</summary>
    internal void Add(char letter, int at, LetterGap gap)
    {
        _builder.Append(letter);
        _at.Add(at);
        _gaps.Add(gap);
    }

    /// <summary>Adds the letter at <paramref name="index"/> of another reading.</summary>
    internal void Add(SearchLetters other, int index, LetterGap gap) =>
        Add(other._builder[index], other._at[index], gap);

    /// <summary>Where a letter stands in the page's text.</summary>
    internal int At(int index) => _at[index];

    /// <summary>The gap before a letter; none before the first and after the last.</summary>
    internal LetterGap Gap(int index) => index > 0 && index < _gaps.Count ? _gaps[index] : LetterGap.None;

    /// <summary>
    /// The first match at or after <paramref name="from"/>, or -1.
    /// </summary>
    internal int Find(Query query, int from, StringComparison comparison)
    {
        _letters ??= _builder.ToString();
        while (from <= _letters.Length - query.Letters.Length)
        {
            int found = _letters.IndexOf(query.Letters, from, comparison);
            if (found < 0)
            {
                return -1;
            }

            if (SpacesAgree(query, found))
            {
                return found;
            }

            from = found + 1;
        }

        return -1;
    }

    /// <summary>
    /// Whether the letter at <paramref name="index"/> is followed by a vowel sign of
    /// the same character of the page.
    /// </summary>
    internal bool EndsInsideALetter(int index) => index + 1 < Count && _at[index + 1] == _at[index]
        && char.GetUnicodeCategory(_builder[index + 1]) == System.Globalization.UnicodeCategory.SpacingCombiningMark;

    private bool SpacesAgree(Query query, int found)
    {
        if ((query.StartsWithSpace && Gap(found) == LetterGap.None)
            || (query.EndsWithSpace && Gap(found + query.Letters.Length) == LetterGap.None))
        {
            return false;
        }

        for (int i = 1; i < query.Letters.Length; i++)
        {
            LetterGap gap = Gap(found + i);
            if (gap != LetterGap.Either && query.HasSpaceBefore(i) != (gap != LetterGap.None))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>A query without its spaces, and where they stood.</summary>
    internal sealed class Query
    {
        private readonly HashSet<int> _spaces = new HashSet<int>();

        internal Query(string text)
        {
            StringBuilder letters = new StringBuilder(text.Length);
            foreach (char c in text)
            {
                if (char.IsWhiteSpace(c))
                {
                    _spaces.Add(letters.Length);
                }
                else
                {
                    letters.Append(c);
                }
            }

            Letters = letters.ToString();
        }

        internal string Letters { get; }

        internal bool StartsWithSpace => _spaces.Contains(0);

        internal bool EndsWithSpace => _spaces.Contains(Letters.Length);

        internal bool HasSpaceBefore(int index) => _spaces.Contains(index);
    }
}
