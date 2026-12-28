// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §9.4.4 (text space), §14.9.4 (replacement text)
// PHASE: 3.38.0 (D-1041, D-1065) — the text of a page as search sees it.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Chuvadi.Pdf.Rendering.DisplayList;

/// <summary>
/// The logical text of a page for <see cref="DocumentSearch"/>, with the place
/// each character came from.
/// </summary>
/// <remarks>
/// Text shown inside an /ActualText reads as that text. Pieces of text that
/// touch on the page are joined; others are separated by one space. Where that is
/// not certain, <see cref="Letters"/> and <see cref="OtherOrders"/> give the
/// other readings.
/// </remarks>
internal sealed class SearchPageText
{
    // A gap below this part of an em is no word space. Dashes and logos are set
    // with kerns of about a tenth; the narrowest word spaces, in tightly
    // justified lines, are about a sixth.
    private const double TouchingGap = 0.12;

    // From there up to this part of an em, a gap can be a word space or not. In the
    // documents measured, all gaps between letters below it were inside a word
    // (logos such as pdfTEX, a spaced-out title), and all above it were not.
    private const double UncertainGap = 0.15;

    // A piece may start this far (in em) before the last one ended, as kerned
    // letters do. Text drawn over itself starts further back.
    private const double TouchingOverlap = 0.5;

    // Pieces further apart than this (in em) across the baseline are on
    // different lines; the run order uses the same half line.
    private const double SameLine = 0.5;

    // A piece raised or lowered by more than this (in em) is a superscript or
    // subscript: joined to its word, but still the edge of a word.
    private const double RaisedBaseline = 0.1;

    // So is a piece this many times larger or smaller than the last one.
    private const double SizeStep = 1.2;

    private readonly StringBuilder _text = new StringBuilder();
    private readonly List<(Piece? Piece, int Offset)> _source = new List<(Piece?, int)>();
    private readonly HashSet<int> _wordEdges = new HashSet<int>();
    private readonly List<(Piece Piece, int Start)> _pieces = new List<(Piece, int)>();

    // Where a piece starts that touches the last one, and the spaces added for an
    // uncertain gap. A space can be read there or not; one the PDF shows is always read.
    private readonly HashSet<int> _joins = new HashSet<int>();
    private readonly HashSet<int> _uncertainSpaces = new HashSet<int>();

    private SearchPageText()
    {
        Text = string.Empty;
    }

    /// <summary>The page's text in reading order.</summary>
    internal string Text { get; private set; }

    /// <summary>
    /// True when text of another size or height (a superscript, say) meets its
    /// neighbour just before the character at <paramref name="index"/>.
    /// </summary>
    internal bool IsWordEdge(int index) => _wordEdges.Contains(index);

    /// <summary>Builds the text of a page from its runs in reading order.</summary>
    internal static SearchPageText Build(IReadOnlyList<TextRun> runs)
    {
        SearchPageText page = new SearchPageText();
        Piece? previous = null;
        foreach (Piece piece in Order(Pieces(runs)))
        {
            page.Append(piece, previous);
            previous = piece;
        }

        page.Text = page._text.ToString();
        return page;
    }

    /// <summary>
    /// The page's letters in the order of <see cref="Text"/>. <paramref name="folded"/>
    /// is the text as it is compared, and <paramref name="origin"/> the place of each of
    /// its characters in <see cref="Text"/> (null: the same).
    /// </summary>
    internal SearchLetters Letters(string folded, IReadOnlyList<int>? origin)
    {
        SearchLetters letters = new SearchLetters();
        int next = 0;
        bool space = false;
        bool either = false;
        for (int i = 0; i < folded.Length; i++)
        {
            int at = origin is null ? i : origin[i];
            for (; next <= at; next++)
            {
                either |= _joins.Contains(next) || _uncertainSpaces.Contains(next);
            }

            if (char.IsWhiteSpace(folded[i]))
            {
                space |= !_uncertainSpaces.Contains(at);
                continue;
            }

            letters.Add(folded[i], at, space ? LetterGap.Space : either ? LetterGap.Either : LetterGap.None);
            space = false;
            either = false;
        }

        return letters;
    }

    /// <summary>
    /// The same letters in the two other orders a phrase can stand in: as the content
    /// draws the text, and by lines from left to right. An order that is the one of
    /// <see cref="Text"/> is left out.
    /// </summary>
    /// <remarks>
    /// Where a line of one column runs over the next, or a small mark sits between two
    /// words, no one order is right for every phrase.
    /// </remarks>
    internal IEnumerable<SearchLetters> OtherOrders(SearchLetters letters)
    {
        if (InOrder(letters, piece => piece.DrawIndex) is SearchLetters drawn)
        {
            yield return drawn;
        }

        if (InOrder(letters, piece => piece.ReadingIndex) is SearchLetters lines)
        {
            yield return lines;
        }
    }

    private SearchLetters? InOrder(SearchLetters letters, Func<Piece, int> position)
    {
        // The letters of each piece: from one index up to the next.
        int[] first = new int[_pieces.Count + 1];
        int letter = 0;
        for (int p = 0; p < _pieces.Count; p++)
        {
            while (letter < letters.Count && letters.At(letter) < _pieces[p].Start)
            {
                letter++;
            }

            first[p] = letter;
        }

        first[^1] = letters.Count;
        List<int> order = Enumerable.Range(0, _pieces.Count)
            .Where(p => first[p] < first[p + 1])
            .OrderBy(p => position(_pieces[p].Piece))
            .ToList();
        SearchLetters ordered = new SearchLetters();
        bool same = true;
        int end = 0;
        foreach (int p in order)
        {
            bool follows = first[p] == end;
            same &= follows;
            for (int i = first[p]; i < first[p + 1]; i++)
            {
                ordered.Add(letters, i, i > first[p] || follows ? letters.Gap(i) : LetterGap.Space);
            }

            end = first[p + 1];
        }

        return same ? null : ordered;
    }

    /// <summary>The boxes a match covers: one for each run of text it touches.</summary>
    internal IReadOnlyList<Rect> Boxes(int start, int length) => Boxes(Enumerable.Range(start, length));

    /// <summary>The boxes of the characters at some places in the text.</summary>
    internal IReadOnlyList<Rect> Boxes(IEnumerable<int> places)
    {
        List<Rect> boxes = new List<Rect>();
        Piece? open = null;
        int first = 0;
        int last = 0;
        foreach (int place in places)
        {
            (Piece? piece, int offset) = _source[place];
            if (!ReferenceEquals(piece, open))
            {
                open?.AddBoxes(first, last, boxes);
                open = piece;
                first = offset;
            }

            last = offset;
        }

        open?.AddBoxes(first, last, boxes);
        return boxes;
    }

    private void Append(Piece piece, Piece? previous)
    {
        if (previous is not null)
        {
            if (!piece.Follows(previous))
            {
                bool hasSpace = _text.Length == 0 || char.IsWhiteSpace(_text[^1])
                    || (piece.Text.Length > 0 && char.IsWhiteSpace(piece.Text[0]));
                if (!hasSpace)
                {
                    if (piece.Follows(previous, UncertainGap))
                    {
                        _uncertainSpaces.Add(_text.Length);
                    }

                    _text.Append(' ');
                    _source.Add((null, 0));
                }
            }
            else
            {
                piece.ExtendFrom(previous);
                _joins.Add(_text.Length);
                if (piece.Shift(previous) > RaisedBaseline || piece.SizeRatio(previous) > SizeStep)
                {
                    _wordEdges.Add(_text.Length);
                }
            }
        }

        _pieces.Add((piece, _text.Length));
        for (int c = 0; c < piece.Text.Length; c++)
        {
            _text.Append(piece.Text[c]);
            _source.Add((piece, c));
        }
    }

    // One piece for each run, and one for all the runs of an /ActualText.
    private static List<Piece> Pieces(IReadOnlyList<TextRun> runs)
    {
        List<Piece> pieces = new List<Piece>(runs.Count);
        Dictionary<ActualTextSpan, Piece> spans = new Dictionary<ActualTextSpan, Piece>();
        foreach (TextRun run in runs.OrderBy(r => r.DrawOrder))
        {
            if (run.ActualText is not { IsClosed: true } span)
            {
                pieces.Add(new Piece(run, run.Unicode, isActualText: false));
            }
            else if (spans.TryGetValue(span, out Piece? open))
            {
                open.Add(run);
            }
            else
            {
                Piece piece = new Piece(run, span.Text, isActualText: true);
                spans.Add(span, piece);
                pieces.Add(piece);
            }
        }

        return pieces;
    }

    // Reading order, except that pieces drawn one after another and touching
    // stay together: a word on a slope is not split into lines.
    private static IEnumerable<Piece> Order(List<Piece> drawn)
    {
        List<List<Piece>> chains = new List<List<Piece>>();
        foreach (Piece piece in drawn)
        {
            if (chains.Count > 0 && piece.Follows(chains[^1][^1]))
            {
                piece.ExtendFrom(chains[^1][^1]);
                chains[^1].Add(piece);
            }
            else
            {
                chains.Add(new List<Piece> { piece });
            }
        }

        return chains.OrderBy(chain => chain[0].ReadingIndex).SelectMany(chain => chain);
    }

    // A run of text, or the runs that one /ActualText stands for.
    private sealed class Piece
    {
        private readonly List<TextRun> _runs = new List<TextRun>();
        private readonly bool _isActualText;
        private double _directionX;
        private double _directionY;
        private double _reach;

        internal Piece(TextRun run, string text, bool isActualText)
        {
            _runs.Add(run);
            _isActualText = isActualText;
            Text = text;
            double dx = run.End.X - run.Start.X;
            double dy = run.End.Y - run.Start.Y;
            double length = Math.Sqrt((dx * dx) + (dy * dy));
            (_directionX, _directionY) = length > 0 ? (dx / length, dy / length) : (0, 0);
            _reach = length;
        }

        internal string Text { get; }

        internal int DrawIndex => _runs[0].DrawOrder;

        internal int ReadingIndex => _runs[0].ReadingOrderIndex;

        private TextRun First => _runs[0];

        // Another run of the same /ActualText: the piece reaches as far as the
        // run that ends furthest along its line.
        internal void Add(TextRun run)
        {
            _runs.Add(run);
            _reach = Math.Max(_reach, Along(run.End));
        }

        // A mark drawn over the end of the last piece leaves the line where
        // that piece ended.
        internal void ExtendFrom(Piece previous)
        {
            if (_directionX == 0 && _directionY == 0)
            {
                (_directionX, _directionY) = (previous._directionX, previous._directionY);
            }

            double carried = Along(previous.PointAt(previous._reach));
            _reach = Math.Max(_reach, carried);
        }

        // Whether this piece starts where the last one ended, on its line, with no
        // more than a gap of this part of an em between them.
        internal bool Follows(Piece previous, double touchingGap = TouchingGap)
        {
            double em = Math.Max(First.Em, previous.First.Em);
            if (previous._directionX == 0 && previous._directionY == 0)
            {
                // A mark with no width has no line to follow: only what is drawn
                // at its own place touches it.
                double dx = First.Start.X - previous.First.Start.X;
                double dy = First.Start.Y - previous.First.Start.Y;
                return Math.Sqrt((dx * dx) + (dy * dy)) < touchingGap * em;
            }

            if (em <= 0 || !SameDirection(previous) || Shift(previous) > SameLine)
            {
                return false;
            }

            // Right-to-left text drawn letter by letter: this one ends where the
            // last one started.
            if (IsRightToLeft(Text) && IsRightToLeft(previous.Text)
                && Math.Abs(previous.Along(First.End)) < touchingGap * em)
            {
                return true;
            }

            double gap = previous.Along(First.Start) - previous._reach;
            if (gap >= 0)
            {
                return gap < touchingGap * em;
            }

            // Marks sit on the letter before them, wherever they start; a
            // character with no shape can be drawn as a box under the next.
            if (Text.All(IsMark) || previous.Text.All(IsMark))
            {
                return -gap <= previous._reach + (touchingGap * em);
            }

            // Half of the last piece at most, so that a thin letter drawn twice
            // to look bold is not read as two letters.
            return -gap <= Math.Min(TouchingOverlap * em, previous._reach / 2);
        }

        // How far this piece's baseline is from the last one's, in em.
        internal double Shift(Piece previous)
        {
            double dx = First.Start.X - previous.First.Start.X;
            double dy = First.Start.Y - previous.First.Start.Y;
            double em = Math.Max(First.Em, previous.First.Em);
            return Math.Abs((dy * previous._directionX) - (dx * previous._directionY)) / em;
        }

        // The larger of the two sizes over the smaller; both are above zero here.
        internal double SizeRatio(Piece previous) =>
            Math.Max(First.Em, previous.First.Em) / Math.Min(First.Em, previous.First.Em);

        internal void AddBoxes(int from, int to, List<Rect> boxes)
        {
            if (_isActualText)
            {
                // Which glyphs draw which characters is not known: all of them.
                foreach (TextRun run in _runs)
                {
                    boxes.Add(run.BoundingBox);
                }
            }
            else
            {
                boxes.Add(BoxOfCharacters(First, from, to));
            }
        }

        private double Along((double X, double Y) point) =>
            ((point.X - First.Start.X) * _directionX) + ((point.Y - First.Start.Y) * _directionY);

        private (double X, double Y) PointAt(double along) =>
            (First.Start.X + (along * _directionX), First.Start.Y + (along * _directionY));

        private bool SameDirection(Piece previous) =>
            (_directionX == 0 && _directionY == 0)
            || ((_directionX * previous._directionX) + (_directionY * previous._directionY)) > 0.999;

        // Hebrew, Arabic and the scripts near them, with their presentation forms.
        private static bool IsRightToLeft(string text) => text.Length > 0
            && (text[0] is (>= '\u0590' and <= '\u08FF') or (>= '\uFB1D' and <= '\uFDFF') or (>= '\uFE70' and <= '\uFEFE'));

        private static bool IsMark(char c) => char.GetUnicodeCategory(c)
            is System.Globalization.UnicodeCategory.NonSpacingMark
            or System.Globalization.UnicodeCategory.SpacingCombiningMark
            or System.Globalization.UnicodeCategory.EnclosingMark
            or System.Globalization.UnicodeCategory.Format;

        private static Rect BoxOfCharacters(TextRun run, int from, int to)
        {
            if (run.Glyphs.Count == 0)
            {
                return run.BoundingBox;
            }

            // A glyph can stand for several characters or for none; one that
            // stands for none belongs to the glyph before it.
            double minX = double.MaxValue;
            double maxX = double.MinValue;
            int offset = 0;
            foreach (GlyphPosition glyph in run.Glyphs)
            {
                int end = offset + glyph.Unicode.Length;
                bool covered = glyph.Unicode.Length > 0
                    ? offset <= to && end > from
                    : offset > from && offset <= to + 1;
                if (covered)
                {
                    minX = Math.Min(minX, glyph.X);
                    maxX = Math.Max(maxX, glyph.X + glyph.Advance);
                }

                offset = end;
            }

            return new Rect(minX, run.BoundingBox.Y, maxX - minX, run.BoundingBox.Height);
        }
    }
}
