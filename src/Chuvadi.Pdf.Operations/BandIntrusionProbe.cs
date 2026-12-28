// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §7.8.2 (content streams), §8.3 (coordinate systems),
//        §8.5 (paths), §8.8 and §8.10 (XObjects), §9.4 (text positioning)
// PHASE: 3.38.0 (D-1029) — does page content reach into the header or footer
//        band of the page as it is shown?

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Graphics;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;

namespace Chuvadi.Pdf.Operations;

/// <summary>
/// Reads a page's content once, following the transformation matrix, text
/// positions and form XObjects, and reports whether anything it paints reaches
/// a band given in display space. Nothing is rendered, so the document's
/// rendering limits are not charged.
/// </summary>
/// <remarks>
/// It errs towards reporting an intrusion: clipping is ignored, a shading
/// counts as filling the page, and content that is damaged or too long to
/// follow counts as intruding. Text is tested from where each string starts to
/// where it ends by the font's widths, at the height of its font size.
/// </remarks>
internal sealed class BandIntrusionProbe
{
    private const int MaxFormDepth = 12;
    private const int MaxTokens = 4_000_000;

    private readonly IPdfObjectResolver _objects;
    private readonly PdfRectangle _shown;
    private readonly double _headerBottom;
    private readonly double _footerTop;
    private readonly Dictionary<PdfDictionary, TextMeasure> _fonts = new Dictionary<PdfDictionary, TextMeasure>(ReferenceEqualityComparer.Instance);
    private int _tokens;

    private BandIntrusionProbe(IPdfObjectResolver objects, PdfRectangle shown, double headerBand, double footerBand)
    {
        _objects = objects;
        _shown = shown;

        // A band of no height cannot be reached.
        _headerBottom = headerBand > 0 ? shown.Y2 - headerBand : double.PositiveInfinity;
        _footerTop = footerBand > 0 ? shown.Y1 + footerBand : double.NegativeInfinity;
    }

    /// <summary>Returns whether the page's content reaches into either band.</summary>
    /// <param name="document">The document.</param>
    /// <param name="page">The page.</param>
    /// <param name="shown">The shown page in display space.</param>
    /// <param name="toUser">The transform from display space to user space.</param>
    /// <param name="headerBand">The header band height, or 0 for none.</param>
    /// <param name="footerBand">The footer band height, or 0 for none.</param>
    internal static bool Intrudes(
        PdfDocument document, PdfPage page, PdfRectangle shown, Transform toUser, double headerBand, double footerBand)
    {
        BandIntrusionProbe probe = new BandIntrusionProbe(document.Objects, shown, headerBand, footerBand);
        try
        {
            byte[] content = ObjectImporter.ConcatenatePageContent(page, document.Objects);
            return probe.Scan(content, page.Resources, toUser.Invert(), 0);
        }
        catch (PdfException ex) when (!PdfWorkScope.IsAbort(ex))
        {
            // Content that cannot be followed is kept clear of the bands.
            return true;
        }
    }

    private bool Scan(byte[] content, PdfDictionary? resources, Transform toDisplay, int depth)
    {
        using MemoryStream stream = new MemoryStream(content, writable: false);
        using PdfTokenizer tokenizer = new PdfTokenizer(stream);

        State state = new State(toDisplay);
        Stack<State> saved = new Stack<State>();
        List<double> operands = new List<double>();

        // The strings of a text operator, with the adjustments between them.
        List<(byte[]? Text, double Adjustment)> shown = new List<(byte[]?, double)>();
        Bounds path = Bounds.Empty;
        string? name = null;

        while (true)
        {
            PdfToken token = tokenizer.Read();
            if (token.IsEndOfStream)
            {
                return false;
            }

            if (++_tokens > MaxTokens)
            {
                return true;
            }

            if ((_tokens & 0xFFF) == 0)
            {
                PdfWorkScope.ThrowIfCancellationRequested();
            }

            if (token.IsNumeric)
            {
                if (double.TryParse(token.RawText, NumberStyles.Float, CultureInfo.InvariantCulture, out double number))
                {
                    operands.Add(number);
                    shown.Add((null, number));
                }

                continue;
            }

            if (token.Type == PdfTokenType.Name)
            {
                name = PdfName.FromRawBytes(token.RawBytes).Value;
                continue;
            }

            if (token.Type is PdfTokenType.LiteralString or PdfTokenType.HexString)
            {
                shown.Add((token.Type == PdfTokenType.HexString
                    ? PdfString.DecodeHexToken(token.RawBytes)
                    : PdfString.DecodeLiteralToken(token.RawBytes), 0));
                continue;
            }

            if (token.Type != PdfTokenType.Keyword)
            {
                continue;
            }

            int n = operands.Count;
            switch (token.RawText)
            {
                case "q":
                    saved.Push(state);
                    break;

                case "Q":
                    if (saved.Count > 0)
                    {
                        state = saved.Pop();
                    }

                    break;

                case "cm" when n >= 6:
                    state.Matrix = Matrix(operands).Multiply(state.Matrix);
                    break;

                case "m" or "l" when n >= 2:
                    path = path.Include(state.Matrix, operands[n - 2], operands[n - 1]);
                    break;

                case "c" when n >= 6:
                    path = path.Include(state.Matrix, operands[n - 6], operands[n - 5]);
                    path = path.Include(state.Matrix, operands[n - 4], operands[n - 3]);
                    path = path.Include(state.Matrix, operands[n - 2], operands[n - 1]);
                    break;

                case "v" or "y" when n >= 4:
                    path = path.Include(state.Matrix, operands[n - 4], operands[n - 3]);
                    path = path.Include(state.Matrix, operands[n - 2], operands[n - 1]);
                    break;

                case "re" when n >= 4:
                    path = path.IncludeBox(state.Matrix, operands[n - 4], operands[n - 3], operands[n - 2], operands[n - 1]);
                    break;

                case "f" or "F" or "f*" or "B" or "B*" or "b" or "b*" or "S" or "s":
                    if (Reaches(path))
                    {
                        return true;
                    }

                    path = Bounds.Empty;
                    break;

                case "n":
                    path = Bounds.Empty;
                    break;

                case "BT":
                    state.SetText(Transform.Identity);
                    break;

                case "Tf" when n >= 1:
                    state.FontSize = operands[n - 1];
                    state.Font = Font(name, resources);
                    break;

                case "Tc" when n >= 1:
                    state.CharacterSpacing = operands[n - 1];
                    break;

                case "Tw" when n >= 1:
                    state.WordSpacing = operands[n - 1];
                    break;

                case "Tz" when n >= 1:
                    state.HorizontalScale = operands[n - 1] / 100;
                    break;

                case "Ts" when n >= 1:
                    state.Rise = operands[n - 1];
                    break;

                case "TL" when n >= 1:
                    state.Leading = operands[n - 1];
                    break;

                case "Td" when n >= 2:
                    state.MoveText(operands[n - 2], operands[n - 1]);
                    break;

                case "TD" when n >= 2:
                    state.Leading = -operands[n - 1];
                    state.MoveText(operands[n - 2], operands[n - 1]);
                    break;

                case "Tm" when n >= 6:
                    state.SetText(Matrix(operands));
                    break;

                case "T*":
                    state.MoveText(0, -state.Leading);
                    break;

                case "Tj" or "TJ" or "'" or "\"":
                    if (token.RawText is "'" or "\"")
                    {
                        state.MoveText(0, -state.Leading);
                    }

                    if (token.RawText == "\"" && n >= 2)
                    {
                        state.WordSpacing = operands[n - 2];
                        state.CharacterSpacing = operands[n - 1];
                    }

                    if (TextReaches(shown, token.RawText == "TJ", ref state))
                    {
                        return true;
                    }

                    break;

                case "Do":
                    if (name is not null && ReachesXObject(name, resources, state.Matrix, depth))
                    {
                        return true;
                    }

                    break;

                case "sh":
                    return true;

                case "ID":
                    if (Reaches(Bounds.Empty.IncludeBox(state.Matrix, 0, 0, 1, 1)))
                    {
                        return true;
                    }

                    tokenizer.Seek(EndOfInlineImage(content, token.ByteOffset + 2));
                    break;
            }

            operands.Clear();
            shown.Clear();
            name = null;
        }
    }

    // Tests each string from its start to its end, and leaves the text position
    // after the last (§9.4.4).
    private bool TextReaches(List<(byte[]? Text, double Adjustment)> shown, bool adjusts, ref State state)
    {
        foreach ((byte[]? text, double adjustment) in shown)
        {
            if (text is null)
            {
                if (adjusts)
                {
                    state.Advance(-adjustment / 1000 * state.FontSize);
                }

                continue;
            }

            (double width, int codes, int spaces) = state.Font.Measure(text);
            double length = (width / 1000 * state.FontSize) + (codes * state.CharacterSpacing) + (spaces * state.WordSpacing);
            Transform matrix = state.Text.Multiply(state.Matrix);
            double x = state.Font.IsVertical ? 0 : length * state.HorizontalScale;
            double y = state.Font.IsVertical ? length : 0;
            if (Reaches(Bounds.Empty
                .Include(matrix, 0, state.Rise)
                .Include(matrix, 0, state.Rise + state.FontSize)
                .Include(matrix, x, state.Rise + y)
                .Include(matrix, x, state.Rise + y + state.FontSize)))
            {
                return true;
            }

            state.Advance(length);
        }

        return false;
    }

    private TextMeasure Font(string? name, PdfDictionary? resources)
    {
        if (name is null
            || Resolve(Resolve(resources, PdfName.Font) as PdfDictionary, PdfName.Intern(name)) is not PdfDictionary font)
        {
            return TextMeasure.Unknown;
        }

        if (!_fonts.TryGetValue(font, out TextMeasure? measure))
        {
            measure = TextMeasure.Of(font, _objects);
            _fonts.Add(font, measure);
        }

        return measure;
    }

    private bool ReachesXObject(string name, PdfDictionary? resources, Transform matrix, int depth)
    {
        if (Resolve(resources, PdfName.XObject) is not PdfDictionary xobjects
            || Resolve(xobjects, PdfName.Intern(name)) is not PdfStream xobject)
        {
            return false;
        }

        if (xobject.Dictionary.Subtype?.Value != "Form")
        {
            return Reaches(Bounds.Empty.IncludeBox(matrix, 0, 0, 1, 1));
        }

        if (depth >= MaxFormDepth)
        {
            return true;
        }

        Transform form = matrix;
        if (Resolve(xobject.Dictionary, PdfName.Intern("Matrix")) is PdfArray { Count: 6 } array)
        {
            List<double> values = new List<double>(6);
            for (int i = 0; i < 6; i++)
            {
                values.Add(_objects.Resolve(array[i]) switch
                {
                    PdfInteger integer => integer.Value,
                    PdfReal real => real.Value,
                    _ => i is 0 or 3 ? 1 : 0,
                });
            }

            form = Matrix(values).Multiply(matrix);
        }

        PdfDictionary? own = Resolve(xobject.Dictionary, PdfName.Resources) as PdfDictionary;
        return Scan(ObjectImporter.DecodeStreamContent(xobject), own ?? resources, form, depth + 1);
    }

    private PdfPrimitive? Resolve(PdfDictionary? dictionary, PdfName key) =>
        dictionary is not null && dictionary.TryGetValue(key, out PdfPrimitive? value) ? _objects.Resolve(value) : null;

    // Only what lies on the shown page counts: marks outside the CropBox do not.
    private bool Reaches(Bounds b) =>
        !b.IsEmpty
        && b.MaxX > _shown.X1 && b.MinX < _shown.X2
        && ((b.MaxY > _headerBottom && b.MinY < _shown.Y2)
            || (b.MinY < _footerTop && b.MaxY > _shown.Y1));

    private static Transform Matrix(List<double> operands)
    {
        int n = operands.Count;
        return new Transform(
            operands[n - 6], operands[n - 5], operands[n - 4], operands[n - 3], operands[n - 2], operands[n - 1]);
    }

    // The data ends at the first EI standing between white space (§8.9.7).
    private static long EndOfInlineImage(byte[] content, long start)
    {
        for (long i = start + 1; i + 1 < content.Length; i++)
        {
            if (content[i] == (byte)'E' && content[i + 1] == (byte)'I'
                && IsWhiteSpace(content[i - 1])
                && (i + 2 >= content.Length || IsWhiteSpace(content[i + 2])))
            {
                return i + 2;
            }
        }

        return content.Length;
    }

    private static bool IsWhiteSpace(byte value) => value is 0 or 9 or 10 or 12 or 13 or 32;

    // The part of the graphics state that places content; copied by q.
    private struct State
    {
        internal State(Transform matrix)
        {
            Matrix = matrix;
            Text = Transform.Identity;
            Line = Transform.Identity;
            Font = TextMeasure.Unknown;
            FontSize = 0;
            Leading = 0;
            CharacterSpacing = 0;
            WordSpacing = 0;
            HorizontalScale = 1;
            Rise = 0;
        }

        internal Transform Matrix { get; set; }

        // Where the next string starts, and where its line does.
        internal Transform Text { get; private set; }

        private Transform Line { get; set; }

        internal TextMeasure Font { get; set; }

        internal double FontSize { get; set; }

        internal double Leading { get; set; }

        internal double CharacterSpacing { get; set; }

        internal double WordSpacing { get; set; }

        internal double HorizontalScale { get; set; }

        internal double Rise { get; set; }

        internal void SetText(Transform matrix) => Text = Line = matrix;

        internal void MoveText(double x, double y) => SetText(Transform.CreateTranslation(x, y).Multiply(Line));

        internal void Advance(double length) => Text = (Font.IsVertical
            ? Transform.CreateTranslation(0, length)
            : Transform.CreateTranslation(length * HorizontalScale, 0)).Multiply(Text);
    }

    // An axis-aligned box in display space.
    private readonly record struct Bounds(double MinX, double MinY, double MaxX, double MaxY)
    {
        internal static Bounds Empty { get; } = new Bounds(
            double.PositiveInfinity, double.PositiveInfinity, double.NegativeInfinity, double.NegativeInfinity);

        internal bool IsEmpty => MinX > MaxX;

        internal Bounds Include(Transform matrix, double x, double y)
        {
            PointF p = matrix.TransformPoint(new PointF(x, y));
            return new Bounds(Math.Min(MinX, p.X), Math.Min(MinY, p.Y), Math.Max(MaxX, p.X), Math.Max(MaxY, p.Y));
        }

        internal Bounds IncludeBox(Transform matrix, double x, double y, double width, double height) =>
            Include(matrix, x, y)
                .Include(matrix, x + width, y)
                .Include(matrix, x, y + height)
                .Include(matrix, x + width, y + height);
    }
}
