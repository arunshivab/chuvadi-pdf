// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §9.6.2 (Simple font widths), §9.7.4 (CID font widths)
// PHASE: Phase 2.1 — glyph-level text positioning

using System.Collections.Generic;
using Chuvadi.Pdf.Fonts.Rendering;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;

namespace Chuvadi.Pdf.Rendering.DisplayList;

/// <summary>
/// Resolves per-glyph advance widths from a PDF font dictionary's /Widths
/// (simple fonts) or /W (CID fonts) array. Widths are in font units; the
/// PDF spec convention is 1000ths of an em (so a width of 500 = 0.5em).
/// </summary>
internal sealed class FontWidths
{
    private readonly Dictionary<int, double> _widths = new();
    private readonly double _defaultWidth;
    private readonly bool _isComposite;

    private FontWidths(double defaultWidth, bool isComposite)
    {
        _defaultWidth = defaultWidth;
        _isComposite = isComposite;
    }

    /// <summary>Returns advance width for code in font units (typically 1000ths of em).</summary>
    internal double GetWidth(int code)
    {
        if (_widths.TryGetValue(code, out double w)) { return w; }
        // Standard 14 fallback: when /Widths isn't present, look up per-char widths.
        if (_standard14BaseFont is not null && code < 256)
        {
            int sw = Standard14GlyphWidths.Width(_standard14BaseFont, (char)code);
            if (sw > 0) { return sw; }
        }
        return _defaultWidth;
    }

    /// <summary>Tells this widths table to use Standard 14 fallback for unmapped codes.</summary>
    internal void EnableStandard14Fallback(string baseFont)
    {
        if (Standard14GlyphWidths.IsStandard14(baseFont))
        {
            _standard14BaseFont = baseFont;
        }
    }

    private string? _standard14BaseFont;

    /// <summary>True if this font uses 2-byte codes (Type 0 composite).</summary>
    internal bool IsComposite => _isComposite;

    /// <summary>Builds the widths table for a font dictionary.</summary>
    internal static FontWidths FromDictionary(PdfDictionary fontDict, IPdfObjectResolver resolver)
    {
        if (fontDict.TryGetValue(PdfName.Intern("Subtype"), out PdfPrimitive? sub)
            && resolver.Resolve(sub) is PdfName { Value: "Type0" })
        {
            return BuildCidWidths(fontDict, resolver);
        }
        return BuildSimpleWidths(fontDict, resolver);
    }

    private static double? Number(PdfPrimitive? value) => value switch
    {
        PdfInteger integer => integer.Value,
        PdfReal real => real.Value,
        _ => null,
    };

    // A simple font's /FirstChar, /Widths and /MissingWidth (§9.6.2.1). Any of them,
    // the descriptor and each width may be an indirect object, and /Widths usually
    // is. Before 3.38.0 (D-1060) an indirect /Widths was read as absent and every
    // glyph taken as half an em wide.
    private static FontWidths BuildSimpleWidths(PdfDictionary fontDict, IPdfObjectResolver resolver)
    {
        PdfPrimitive? Entry(PdfDictionary dictionary, string key) =>
            dictionary.TryGetValue(PdfName.Intern(key), out PdfPrimitive? value) ? resolver.Resolve(value) : null;

        if (Entry(fontDict, "Widths") is not PdfArray widths)
        {
            return new FontWidths(defaultWidth: 500, isComposite: false);
        }

        double missing = Entry(fontDict, "FontDescriptor") is PdfDictionary descriptor
            ? Number(Entry(descriptor, "MissingWidth")) ?? 0
            : 0;
        int first = Entry(fontDict, "FirstChar") is PdfInteger code ? code.Value : 0;
        FontWidths table = new(defaultWidth: missing > 0 ? missing : 500, isComposite: false);
        for (int i = 0; i < widths.Count; i++)
        {
            if (Number(resolver.Resolve(widths[i])) is double width)
            {
                table._widths[first + i] = width;
            }
        }

        return table;
    }

    private static FontWidths BuildCidWidths(PdfDictionary type0Dict, IPdfObjectResolver resolver)
    {
        FontWidths fw = new(defaultWidth: 1000, isComposite: true);
        if (!type0Dict.TryGetValue(PdfName.Intern("DescendantFonts"), out PdfPrimitive? dv))
        {
            return fw;
        }
        if (resolver.Resolve(dv) is not PdfArray descArr || descArr.Count == 0) { return fw; }
        if (resolver.Resolve(descArr[0]) is not PdfDictionary descDict) { return fw; }

        // /DW gives the default width. Item 76: it may be written as an indirect
        // reference (CAD producers do), so resolve it before reading — an
        // unresolved reference left every CID at the 1000 fallback, making Find
        // boxes and redaction extents wrong.
        if (descDict.TryGetValue(PdfName.Intern("DW"), out PdfPrimitive? dwv))
        {
            PdfPrimitive dw = resolver.Resolve(dwv);
            if (dw is PdfInteger dwi) { fw = new FontWidths(dwi.Value, isComposite: true); }
            else if (dw is PdfReal dwr) { fw = new FontWidths(dwr.Value, isComposite: true); }
        }

        // /W is an array of CID-to-width definitions:
        //   c_first [w1 w2 ...]   — widths for cids c_first, c_first+1, ...
        //   c_first c_last w      — uniform width w for cids in [c_first, c_last]
        // Item 76: the array and its elements may be indirect references, so each
        // is resolved before use.
        if (descDict.TryGetValue(PdfName.Intern("W"), out PdfPrimitive? ww)
            && resolver.Resolve(ww) is PdfArray wArr)
        {
            int i = 0;
            while (i < wArr.Count)
            {
                if (resolver.Resolve(wArr[i]) is not PdfInteger first) { i++; continue; }
                if (i + 1 >= wArr.Count) { break; }
                PdfPrimitive second = resolver.Resolve(wArr[i + 1]);
                if (second is PdfArray inner)
                {
                    int cid = first.Value;
                    for (int j = 0; j < inner.Count; j++)
                    {
                        PdfPrimitive element = resolver.Resolve(inner[j]);
                        if (element is PdfInteger pi) { fw._widths[cid + j] = pi.Value; }
                        else if (element is PdfReal pr) { fw._widths[cid + j] = pr.Value; }
                    }
                    i += 2;
                }
                else if (i + 2 < wArr.Count && second is PdfInteger last)
                {
                    PdfPrimitive widthValue = resolver.Resolve(wArr[i + 2]);
                    if (widthValue is PdfInteger or PdfReal)
                    {
                        double width = widthValue is PdfInteger wi ? wi.Value : ((PdfReal)widthValue).Value;
                        for (int c = first.Value; c <= last.Value; c++) { fw._widths[c] = width; }
                    }
                    i += 3;
                }
                else { i++; }
            }
        }
        return fw;
    }
}
