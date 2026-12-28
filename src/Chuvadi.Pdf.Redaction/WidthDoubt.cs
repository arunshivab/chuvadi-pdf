// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §9.6.2 (simple font /FirstChar, /Widths, /MissingWidth)
// PHASE: 3.38.0 (D-1114) — which character codes of a font have a width the file does not state.

using System;
using System.Collections.Generic;
using Chuvadi.Pdf.Fonts;
using Chuvadi.Pdf.Fonts.Rendering;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;

namespace Chuvadi.Pdf.Redaction;

/// <summary>
/// For a simple font, how far the width the redactor assumes for each code may be
/// from the width a viewer uses, when the file does not state it: a font that is not
/// one of the standard 14 and has no <c>/Widths</c>, a code outside <c>/Widths</c>
/// with no <c>/MissingWidth</c>, or a standard 14 font without <c>/Widths</c> whose
/// encoding puts another character at the code. A viewer then takes the width from
/// the font it draws with, so text can sit elsewhere than the redactor works out.
/// </summary>
internal sealed class WidthDoubt
{
    // What the redactor assumes when a font states no width for a code.
    private const double AssumedWidth = 500;

    // The widest a glyph is taken to be when its width is not stated: half as wide
    // again as in a bold sans serif, and at least this. It holds over a whole run
    // for the fonts viewers substitute.
    private const double LeastUpperWidth = 750;
    private const double WidestUnknown = 1500;
    private const double WideFactor = 1.5;

    // The names viewers take for a standard 14 font, each checked to be drawn with
    // its metrics by three independent viewers (D-1133). No name counts for looking
    // like one: "Times", "Courier-Regular" and "CourierStd" are drawn with others.
    private static readonly HashSet<string> StandardNames = new HashSet<string>(StringComparer.Ordinal)
    {
        "Helvetica", "Helvetica-Bold", "Helvetica-Oblique", "Helvetica-BoldOblique",
        "Helvetica-Italic", "Helvetica-BoldItalic", "Helvetica,Bold", "Helvetica,Italic", "Helvetica,BoldItalic",
        "Times-Roman", "Times-Bold", "Times-Italic", "Times-BoldItalic",
        "TimesNewRoman", "TimesNewRoman,Bold", "TimesNewRoman,Italic", "TimesNewRoman,BoldItalic",
        "TimesNewRoman-Bold", "TimesNewRoman-Italic", "TimesNewRoman-BoldItalic",
        "Times New Roman", "Times New Roman,Bold", "Times New Roman,Italic", "Times New Roman,BoldItalic",
        "Times New Roman-Bold", "Times New Roman-Italic", "Times New Roman-BoldItalic",
        "TimesNewRomanPS", "TimesNewRomanPS-Bold", "TimesNewRomanPS-Italic", "TimesNewRomanPS-BoldItalic",
        "TimesNewRomanPSMT", "TimesNewRomanPS-BoldMT", "TimesNewRomanPS-ItalicMT", "TimesNewRomanPS-BoldItalicMT",
        "Courier", "Courier-Bold", "Courier-Oblique", "Courier-BoldOblique",
        "Courier,Bold", "Courier,Italic", "Courier,BoldItalic",
        "CourierNew", "CourierNew,Bold", "CourierNew,Italic", "CourierNew,BoldItalic",
        "CourierNew-Bold", "CourierNew-Italic", "CourierNew-BoldItalic",
        "Courier New", "Courier New,Bold", "Courier New,Italic", "Courier New,BoldItalic",
        "Courier New-Bold", "Courier New-Italic", "Courier New-BoldItalic",
        "CourierNewPSMT", "CourierNewPS-BoldMT", "CourierNewPS-ItalicMT", "CourierNewPS-BoldItalicMT",
        "Symbol", "ZapfDingbats",
    };

    private readonly double[] _less = new double[256];
    private readonly double[] _more = new double[256];
    private bool _any;

    private WidthDoubt()
    {
    }

    /// <summary>How much narrower than assumed the code's glyph may be (1/1000 em).</summary>
    internal double Less(int code) => code is >= 0 and < 256 ? _less[code] : 0;

    /// <summary>How much wider than assumed the code's glyph may be (1/1000 em).</summary>
    internal double More(int code) => code is >= 0 and < 256 ? _more[code] : 0;

    /// <summary>
    /// The doubt about a font's widths, or null when the file states every width
    /// the redactor uses (a composite or Type 3 font states its own).
    /// </summary>
    /// <param name="font">The font dictionary, or null when it cannot be found.</param>
    /// <param name="decoder">The font, for its encoding; null when it cannot be read.</param>
    /// <param name="resolver">Resolves indirect objects.</param>
    internal static WidthDoubt? Of(PdfDictionary? font, PdfFont? decoder, IPdfObjectResolver resolver)
    {
        WidthDoubt doubt = new WidthDoubt();
        if (font is null)
        {
            for (int code = 0; code < 256; code++)
            {
                doubt.SetUnknown(code, null, 0);
            }

            return doubt;
        }

        if (font.Subtype?.Value is "Type0" or "Type3")
        {
            return null;
        }

        double missing = Entry(font, "FontDescriptor", resolver) is PdfDictionary descriptor
            ? Number(Entry(descriptor, "MissingWidth", resolver)) ?? 0
            : 0;
        if (Entry(font, "Widths", resolver) is PdfArray widths)
        {
            if (missing > 0)
            {
                return null;
            }

            HashSet<int> stated = new HashSet<int>();
            int first = (int)(Number(Entry(font, "FirstChar", resolver)) ?? 0);
            for (int i = 0; i < widths.Count; i++)
            {
                if (Number(resolver.Resolve(widths[i])) is not null)
                {
                    stated.Add(first + i);
                }
            }

            for (int code = 0; code < 256; code++)
            {
                if (!stated.Contains(code))
                {
                    doubt.SetUnknown(code, decoder, 0);
                }
            }
        }
        else if (Entry(font, "BaseFont", resolver) is PdfName name && StandardNames.Contains(name.Value))
        {
            // The assumed width is that of the WinAnsi character at the code; the
            // font's encoding may put another character there.
            for (int code = 0; code < 256; code++)
            {
                char character = decoder?.GetEncodingCharacter(code) ?? '\0';
                if (character != '\0' && name.Value is not ("Symbol" or "ZapfDingbats"))
                {
                    double difference = Standard14GlyphWidths.Width(name.Value, character)
                        - Standard14GlyphWidths.Width(name.Value, (char)code);
                    doubt.Set(code, Math.Max(0, -difference), Math.Max(0, difference));
                }
            }
        }
        else
        {
            for (int code = 0; code < 256; code++)
            {
                doubt.SetUnknown(code, decoder, missing);
            }
        }

        return doubt._any ? doubt : null;
    }

    private void SetUnknown(int code, PdfFont? decoder, double missing)
    {
        char character = decoder?.GetEncodingCharacter(code) ?? '\0';
        double widest = WidestUnknown;
        if (character is > ' ' and < '\u0100')
        {
            widest = Math.Max(LeastUpperWidth, WideFactor * Standard14GlyphWidths.Width("Helvetica-Bold", character));
        }
        else if (character == ' ')
        {
            widest = LeastUpperWidth;
        }

        Set(code, AssumedWidth, Math.Max(widest, missing) - AssumedWidth);
    }

    private void Set(int code, double less, double more)
    {
        _less[code] = less;
        _more[code] = more;
        _any |= less > 0 || more > 0;
    }

    private static PdfPrimitive? Entry(PdfDictionary dictionary, string key, IPdfObjectResolver resolver) =>
        dictionary.TryGetValue(PdfName.Intern(key), out PdfPrimitive? value) ? resolver.Resolve(value) : null;

    private static double? Number(PdfPrimitive? value) => value switch
    {
        PdfInteger integer => integer.Value,
        PdfReal real => real.Value,
        _ => null,
    };
}
