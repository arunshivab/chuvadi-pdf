// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §9.2.4 (glyph widths), §9.6.5 (Type 3 fonts)
// PHASE: 3.38.0 (D-1050) — how long a string is, for BandIntrusionProbe.

using Chuvadi.Pdf.Fonts;
using Chuvadi.Pdf.Fonts.Rendering;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;

namespace Chuvadi.Pdf.Operations;

/// <summary>Measures strings shown in one font.</summary>
internal sealed class TextMeasure
{
    // For a font whose widths are not known: as text extraction estimates.
    private const double TypicalWidth = 600;

    private readonly PdfFont? _font;
    private readonly string? _standardFont;
    private readonly double[]? _type3Widths;

    private TextMeasure(PdfFont? font, string? standardFont, double[]? type3Widths)
    {
        _font = font;
        _standardFont = standardFont;
        _type3Widths = type3Widths;
    }

    /// <summary>For text in no known font.</summary>
    internal static TextMeasure Unknown { get; } = new TextMeasure(null, null, null);

    /// <summary>True when the text runs down the page.</summary>
    internal bool IsVertical => _font?.IsVertical ?? false;

    internal static TextMeasure Of(PdfDictionary font, IPdfObjectResolver objects)
    {
        if (font.Subtype?.Value == "Type3")
        {
            return new TextMeasure(null, null, Type3Widths(font, objects));
        }

        try
        {
            string? name = Get(font, "BaseFont", objects) is PdfName baseFont && Standard14GlyphWidths.IsStandard14(baseFont.Value)
                ? baseFont.Value
                : null;
            return new TextMeasure(PdfFont.FromDictionary(font, objects), name, null);
        }
        catch (PdfException ex) when (!PdfWorkScope.IsAbort(ex))
        {
            return Unknown;
        }
    }

    /// <summary>The width in 1000ths of the font size, the number of codes, and of single-byte spaces.</summary>
    internal (double Width, int Codes, int Spaces) Measure(byte[] text)
    {
        if (_font is not null && _font.TryMeasure(text, out double known, out int codes, out int spaces))
        {
            return (known, codes, spaces);
        }

        spaces = 0;
        if (_font?.IsComposite == true)
        {
            return (text.Length / 2 * TypicalWidth, text.Length / 2, 0);
        }

        double width = 0;
        foreach (byte code in text)
        {
            spaces += code == 32 ? 1 : 0;
            width += _type3Widths?[code]
                ?? (_font is not null && _standardFont is not null
                    ? Standard14GlyphWidths.Width(_standardFont, _font.GetEncodingCharacter(code))
                    : TypicalWidth);
        }

        return (width, text.Length, spaces);
    }

    // A Type 3 font's widths are in its own glyph space, scaled by /FontMatrix.
    private static double[] Type3Widths(PdfDictionary font, IPdfObjectResolver objects)
    {
        double[] result = new double[256];
        double scale = Get(font, "FontMatrix", objects) is PdfArray { Count: 6 } matrix
            ? Number(objects.Resolve(matrix[0])) * 1000
            : 1;
        int first = (int)Number(Get(font, "FirstChar", objects));
        if (Get(font, "Widths", objects) is PdfArray widths)
        {
            for (int i = 0; i < widths.Count; i++)
            {
                if (first + i is >= 0 and < 256)
                {
                    result[first + i] = Number(objects.Resolve(widths[i])) * scale;
                }
            }
        }

        return result;
    }

    private static PdfPrimitive? Get(PdfDictionary dictionary, string key, IPdfObjectResolver objects) =>
        dictionary.TryGetValue(PdfName.Intern(key), out PdfPrimitive? value) ? objects.Resolve(value) : null;

    private static double Number(PdfPrimitive? value) => value switch
    {
        PdfInteger integer => integer.Value,
        PdfReal real => real.Value,
        _ => 0,
    };
}
