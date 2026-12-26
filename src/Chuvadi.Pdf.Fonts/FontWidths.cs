// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §9.6.2 (simple font /FirstChar /Widths /MissingWidth),
//        §9.7.4.3 (CIDFont /DW /W), §9.7.5.2 (Identity-H)
// PHASE: 3.26 — glyph widths for text extraction, so fragment positions and
//        extents come from the font instead of a per-character estimate.

using System;
using System.Collections.Generic;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;

namespace Chuvadi.Pdf.Fonts;

/// <summary>Glyph widths of a font dictionary, in thousandths of text space.</summary>
internal sealed class FontWidths
{
    private readonly Dictionary<int, double> _widths;
    private readonly double _missing;
    private readonly bool _twoByte;
    private readonly PredefinedCMap? _cmap;

    // N-1 (D-495): an embedded /Encoding CMap stream. Its codespace ranges give
    // each code's byte length (so a composite font's codes are never split by the
    // redactor); its cidrange/cidchar entries map code → CID for the /W widths.
    private readonly IReadOnlyList<CodespaceRange>? _codespaces;
    private readonly IReadOnlyList<CidRange>? _cidRanges;

    private FontWidths(Dictionary<int, double> widths, double missing, bool twoByte, PredefinedCMap? cmap = null)
    {
        _widths = widths;
        _missing = missing;
        _twoByte = twoByte;
        _cmap = cmap;
    }

    private FontWidths(
        Dictionary<int, double> widths, double missing,
        IReadOnlyList<CodespaceRange> codespaces, IReadOnlyList<CidRange> cidRanges, bool vertical,
        bool verticalIndeterminate = false)
    {
        _widths = widths;
        _missing = missing;
        _twoByte = false;
        _cmap = null;
        _codespaces = codespaces;
        _cidRanges = cidRanges;
        _embeddedVertical = vertical;
        _embeddedVerticalIndeterminate = verticalIndeterminate;
    }

    private readonly bool _embeddedVertical;

    // D-502 N-1a: an embedded CMap whose writing mode cannot be settled — its
    // body /WMode and its stream-dictionary /WMode disagree, or a present
    // /WMode cannot be read. Real viewers then lay the run out differently
    // (Poppler reads the body default, MuPDF honours the dictionary), so the
    // redactor cannot know where a glyph lands and must fail closed.
    private readonly bool _embeddedVerticalIndeterminate;

    /// <summary>
    /// Gets whether the font writes vertically (3.35.0, E2): <see cref="Measure"/>
    /// then sums the vertical advances (w1 of /W2, else of /DW2, normally
    /// negative: down the page).
    /// </summary>
    internal bool IsVertical => _cmap?.IsVertical ?? _embeddedVertical;

    /// <summary>
    /// Gets whether this embedded-CMap font's writing mode is indeterminate —
    /// its body <c>/WMode</c> and stream-dictionary <c>/WMode</c> conflict (or
    /// one cannot be read) — so viewers may lay it out differently and the
    /// redactor must fail closed on any run that touches a box (D-502 N-1a).
    /// </summary>
    internal bool VerticalIndeterminate => _embeddedVerticalIndeterminate;

    /// <summary>
    /// Reads the widths of a simple font with /Widths, or of a Type0 font
    /// with the Identity-H encoding or (3.35.0) another predefined CMap (for a
    /// vertical one, the vertical advances). Returns null when the widths are
    /// not known (standard 14 fonts without /Widths, Type3, embedded CMaps).
    /// </summary>
    internal static FontWidths? FromDictionary(PdfDictionary font, IPdfObjectResolver resolver)
    {
        string subtype = font.Subtype?.Value ?? string.Empty;
        if (subtype == "Type0")
        {
            return Composite(font, resolver);
        }

        if (subtype == "Type3")
        {
            return null;
        }

        if (R(resolver, Get(font, "Widths")) is not PdfArray widths)
        {
            return null;
        }

        int first = Number(R(resolver, Get(font, "FirstChar"))) is double f ? (int)f : 0;
        Dictionary<int, double> map = new Dictionary<int, double>();
        for (int i = 0; i < widths.Count; i++)
        {
            if (Number(resolver.Resolve(widths[i])) is double w)
            {
                map[first + i] = w;
            }
        }

        double missing = 0;
        if (R(resolver, Get(font, "FontDescriptor")) is PdfDictionary descriptor &&
            Number(R(resolver, Get(descriptor, "MissingWidth"))) is double m)
        {
            missing = m;
        }

        return new FontWidths(map, missing, twoByte: false);
    }

    /// <summary>
    /// Measures a shown string: total width (thousandths of text space),
    /// the number of character codes and the number of single-byte code 32s.
    /// </summary>
    internal void Measure(byte[] bytes, out double width, out int codes, out int spaces)
    {
        width = 0;
        codes = 0;
        spaces = 0;
        if (_codespaces is not null)
        {
            int p = 0;
            while (p < bytes.Length)
            {
                int n = CodeLength(bytes, p);
                if (n <= 0 || p + n > bytes.Length)
                {
                    n = 1;
                }

                int code = 0;
                for (int k = 0; k < n; k++)
                {
                    code = (code << 8) | bytes[p + k];
                }

                width += _widths.TryGetValue(CidOf(code), out double cw) ? cw : _missing;
                codes++;
                if (n == 1 && code == 32)
                {
                    spaces++;
                }

                p += n;
            }

            return;
        }

        if (_cmap is not null)
        {
            int at = 0;
            while (at < bytes.Length)
            {
                int length = _cmap.Next(new ReadOnlySpan<byte>(bytes, at, bytes.Length - at), out int code, out int cid);
                width += _widths.TryGetValue(cid, out double w) ? w : _missing;
                codes++;
                if (length == 1 && code == 32)
                {
                    spaces++;
                }

                at += length;
            }

            return;
        }

        if (_twoByte)
        {
            for (int i = 0; i + 1 < bytes.Length; i += 2)
            {
                int code = (bytes[i] << 8) | bytes[i + 1];
                width += _widths.TryGetValue(code, out double w) ? w : _missing;
                codes++;
            }

            return;
        }

        foreach (byte b in bytes)
        {
            width += _widths.TryGetValue(b, out double w) ? w : _missing;
            codes++;
            if (b == 32)
            {
                spaces++;
            }
        }
    }

    // Per-code steps over a show operand: each code's byte length, advance width
    // (1000-unit glyph space) and whether it is a single-byte space (code 32)
    // that takes word spacing. A composite font steps by code (two bytes for
    // Identity-H, or per its CMap); a simple font one byte per glyph. The
    // redactor uses this to locate and remove whole glyphs without splitting a
    // multi-byte code (D-492 C-1).
    internal List<GlyphStep> Steps(byte[] bytes)
    {
        List<GlyphStep> steps = new List<GlyphStep>();
        if (_codespaces is not null)
        {
            int at = 0;
            while (at < bytes.Length)
            {
                int n = CodeLength(bytes, at);
                if (n <= 0 || at + n > bytes.Length)
                {
                    // No codespace range matches: the code length is indeterminate.
                    // Return no steps so the redactor fails closed (N-1) rather than
                    // guess a split that could leave half of a covered code behind.
                    return new List<GlyphStep>();
                }

                int code = 0;
                for (int k = 0; k < n; k++)
                {
                    code = (code << 8) | bytes[at + k];
                }

                int cid = CidOf(code);
                double wv = _widths.TryGetValue(cid, out double w) ? w : _missing;
                steps.Add(new GlyphStep(n, wv, n == 1 && code == 32));
                at += n;
            }

            return steps;
        }

        if (_cmap is not null)
        {
            int at = 0;
            while (at < bytes.Length)
            {
                int length = _cmap.Next(new ReadOnlySpan<byte>(bytes, at, bytes.Length - at), out int code, out int cid);
                if (length <= 0)
                {
                    length = 1;
                }

                if (at + length > bytes.Length)
                {
                    length = bytes.Length - at;
                }

                double w = _widths.TryGetValue(cid, out double wv) ? wv : _missing;
                steps.Add(new GlyphStep(length, w, length == 1 && code == 32));
                at += length;
            }

            return steps;
        }

        if (_twoByte)
        {
            int i = 0;
            for (; i + 1 < bytes.Length; i += 2)
            {
                int code = (bytes[i] << 8) | bytes[i + 1];
                double w = _widths.TryGetValue(code, out double wv) ? wv : _missing;
                steps.Add(new GlyphStep(2, w, false));
            }

            if (i < bytes.Length)
            {
                // A trailing odd byte in a two-byte-coded string: keep it as its
                // own step so no byte is lost when the operand is reassembled.
                steps.Add(new GlyphStep(1, _missing, false));
            }

            return steps;
        }

        foreach (byte b in bytes)
        {
            double w = _widths.TryGetValue(b, out double wv) ? wv : _missing;
            steps.Add(new GlyphStep(1, w, b == 32));
        }

        return steps;
    }

    private static FontWidths? Composite(PdfDictionary font, IPdfObjectResolver resolver)
    {
        // N-1 (D-495): an /Encoding that is an embedded CMap stream (legal, and
        // found in real files). Parse its codespace ranges (for code byte lengths)
        // and cidrange/cidchar entries (code → CID), so a composite font's codes
        // are stepped whole and its /W widths are honoured — the redactor no longer
        // falls back to the per-byte model, which re-opened the C-1 leak.
        PdfPrimitive? encodingValue = R(resolver, Get(font, "Encoding"));
        if (encodingValue is PdfStream encodingStream)
        {
            return CompositeEmbeddedCMap(font, encodingStream, resolver);
        }

        // Horizontal writing only: vertical advances come from /W2 and /DW2.
        if (encodingValue is not PdfName encoding)
        {
            return null;
        }

        PredefinedCMap? cmap = null;
        if (encoding.Value != "Identity-H")
        {
            cmap = PredefinedCMap.Get(encoding.Value);
            if (cmap is null)
            {
                return null;
            }
        }

        if (R(resolver, Get(font, "DescendantFonts")) is not PdfArray descendants || descendants.Count == 0 ||
            resolver.Resolve(descendants[0]) is not PdfDictionary cidFont)
        {
            return null;
        }

        double dw = Number(R(resolver, Get(cidFont, "DW"))) ?? 1000;
        Dictionary<int, double> map = new Dictionary<int, double>();
        if (cmap is not null && cmap.IsVertical)
        {
            // Vertical advances (§9.7.4.3): w1 from /W2, else /DW2's second number.
            double dw1 = R(resolver, Get(cidFont, "DW2")) is PdfArray { Count: >= 2 } dw2 && Number(resolver.Resolve(dw2[1])) is double d ? d : -1000;
            if (R(resolver, Get(cidFont, "W2")) is PdfArray w2)
            {
                int j = 0;
                while (j + 1 < w2.Count && Number(resolver.Resolve(w2[j])) is double first)
                {
                    PdfPrimitive? next = resolver.Resolve(w2[j + 1]);
                    if (next is PdfArray list)
                    {
                        for (int k = 0; k + 2 < list.Count; k += 3)
                        {
                            if (Number(resolver.Resolve(list[k])) is double w1)
                            {
                                map[(int)first + (k / 3)] = w1;
                            }
                        }

                        j += 2;
                    }
                    else if (Number(next) is double last && j + 4 < w2.Count && Number(resolver.Resolve(w2[j + 2])) is double w1)
                    {
                        for (int c = (int)first; c <= (int)last && c - (int)first < 65536; c++)
                        {
                            map[c] = w1;
                        }

                        j += 5;
                    }
                    else
                    {
                        break;
                    }
                }
            }

            return new FontWidths(map, dw1, twoByte: true, cmap);
        }

        if (R(resolver, Get(cidFont, "W")) is PdfArray w)
        {
            int i = 0;
            while (i < w.Count)
            {
                if (Number(resolver.Resolve(w[i])) is not double first)
                {
                    break;
                }

                PdfPrimitive? next = i + 1 < w.Count ? resolver.Resolve(w[i + 1]) : null;
                if (next is PdfArray list)
                {
                    for (int k = 0; k < list.Count; k++)
                    {
                        if (Number(resolver.Resolve(list[k])) is double width)
                        {
                            map[(int)first + k] = width;
                        }
                    }

                    i += 2;
                }
                else if (Number(next) is double last && i + 2 < w.Count && Number(resolver.Resolve(w[i + 2])) is double width)
                {
                    for (int c = (int)first; c <= (int)last && c - (int)first < 65536; c++)
                    {
                        map[c] = width;
                    }

                    i += 3;
                }
                else
                {
                    break;
                }
            }
        }

        return new FontWidths(map, dw, twoByte: true, cmap);
    }

    // N-1 (D-495): builds widths for a Type0 font whose /Encoding is an embedded
    // CMap stream. Returns null when the stream cannot be read or declares no
    // codespace ranges — the font is then treated as indeterminate, and the
    // redactor fails closed rather than stepping byte-by-byte.
    private static FontWidths? CompositeEmbeddedCMap(PdfDictionary font, PdfStream encodingStream, IPdfObjectResolver resolver)
    {
        byte[] bytes;
        try
        {
            bytes = PdfFont.DecodeFilterChain(encodingStream, resolver);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            return null;
        }

        CMapParseResult parsed = new CMapParser(bytes).ParseFull();
        if (parsed.CodespaceRanges.Count == 0)
        {
            return null;
        }

        // D-502 N-1a: settle the writing mode from TWO sources — the CMap body's
        // /WMode token (comment-aware, any whitespace) and the CMap stream
        // dictionary's /WMode (ISO 32000 Table 118) — instead of a substring
        // search that missed a tab/newline/second space and matched inside a
        // comment. The body default is 0 (horizontal) when unset.
        //  - sources agree, or only the body sets it → that value;
        //  - a present dictionary /WMode differs from the body's effective
        //    value, or cannot be read as an integer → INDETERMINATE: real
        //    viewers disagree, so the redactor fails closed on any touched run.
        int? bodyWMode = parsed.WMode;
        int effectiveBody = bodyWMode ?? 0;
        (int? dictWMode, bool dictUnreadable) = ReadDictWMode(encodingStream.Dictionary, resolver);
        bool indeterminate = dictUnreadable || (dictWMode.HasValue && dictWMode.Value != effectiveBody);
        bool vertical = !indeterminate && effectiveBody == 1;

        if (R(resolver, Get(font, "DescendantFonts")) is not PdfArray descendants || descendants.Count == 0 ||
            resolver.Resolve(descendants[0]) is not PdfDictionary cidFont)
        {
            return null;
        }

        Dictionary<int, double> map = new Dictionary<int, double>();
        double dw = ReadCidWidths(cidFont, resolver, vertical, map);
        return new FontWidths(map, dw, parsed.CodespaceRanges, parsed.CidRanges, vertical, indeterminate);
    }

    // Reads a CMap stream dictionary's /WMode (ISO 32000 Table 118). Returns
    // the integer value when present and readable, (null, false) when absent,
    // and (null, true) when present but not a readable integer.
    private static (int? Value, bool Unreadable) ReadDictWMode(PdfDictionary dict, IPdfObjectResolver resolver)
    {
        if (Get(dict, "WMode") is not PdfPrimitive raw)
        {
            return (null, false);
        }

        PdfPrimitive resolved = resolver.Resolve(raw);
        if (Number(resolved) is double n && n >= 0 && n == System.Math.Floor(n))
        {
            return ((int)n, false);
        }

        return (null, true);
    }

    // Reads a CIDFont's width map (keyed by CID). Horizontal: /W over /DW.
    // Vertical: the w1 advances of /W2 over /DW2's second number.
    private static double ReadCidWidths(PdfDictionary cidFont, IPdfObjectResolver resolver, bool vertical, Dictionary<int, double> map)
    {
        if (vertical)
        {
            double dw1 = R(resolver, Get(cidFont, "DW2")) is PdfArray { Count: >= 2 } dw2 && Number(resolver.Resolve(dw2[1])) is double d ? d : -1000;
            if (R(resolver, Get(cidFont, "W2")) is PdfArray w2)
            {
                int j = 0;
                while (j + 1 < w2.Count && Number(resolver.Resolve(w2[j])) is double first)
                {
                    PdfPrimitive? next = resolver.Resolve(w2[j + 1]);
                    if (next is PdfArray list)
                    {
                        for (int k = 0; k + 2 < list.Count; k += 3)
                        {
                            if (Number(resolver.Resolve(list[k])) is double w1)
                            {
                                map[(int)first + (k / 3)] = w1;
                            }
                        }

                        j += 2;
                    }
                    else if (Number(next) is double last && j + 4 < w2.Count && Number(resolver.Resolve(w2[j + 2])) is double w1)
                    {
                        for (int c = (int)first; c <= (int)last && c - (int)first < 65536; c++)
                        {
                            map[c] = w1;
                        }

                        j += 5;
                    }
                    else
                    {
                        break;
                    }
                }
            }

            return dw1;
        }

        double dw = Number(R(resolver, Get(cidFont, "DW"))) ?? 1000;
        if (R(resolver, Get(cidFont, "W")) is PdfArray w)
        {
            int i = 0;
            while (i < w.Count)
            {
                if (Number(resolver.Resolve(w[i])) is not double first)
                {
                    break;
                }

                PdfPrimitive? next = i + 1 < w.Count ? resolver.Resolve(w[i + 1]) : null;
                if (next is PdfArray list)
                {
                    for (int k = 0; k < list.Count; k++)
                    {
                        if (Number(resolver.Resolve(list[k])) is double width)
                        {
                            map[(int)first + k] = width;
                        }
                    }

                    i += 2;
                }
                else if (Number(next) is double last && i + 2 < w.Count && Number(resolver.Resolve(w[i + 2])) is double width)
                {
                    for (int c = (int)first; c <= (int)last && c - (int)first < 65536; c++)
                    {
                        map[c] = width;
                    }

                    i += 3;
                }
                else
                {
                    break;
                }
            }
        }

        return dw;
    }

    // Maps a character code to its CID through the embedded CMap's cidrange/
    // cidchar entries; identity (CID == code) when none matches.
    private int CidOf(int code)
    {
        if (_cidRanges is not null)
        {
            foreach (CidRange r in _cidRanges)
            {
                if (code >= r.Lo && code <= r.Hi)
                {
                    return r.StartCid + (code - r.Lo);
                }
            }
        }

        return code;
    }

    // Length of the code starting at bytes[at], from the codespace ranges
    // (first-byte prefix match). Returns 0 when no range matches — the caller
    // then fails closed rather than guess a split.
    private int CodeLength(byte[] bytes, int at)
    {
        if (_codespaces is null)
        {
            return 0;
        }

        for (int n = 1; n <= 4; n++)
        {
            if (at + n > bytes.Length)
            {
                break;
            }

            byte first = bytes[at];
            foreach (CodespaceRange r in _codespaces)
            {
                if (r.ByteCount != n)
                {
                    continue;
                }

                int shift = 8 * (n - 1);
                int flo = (r.Lo >> shift) & 0xFF;
                int fhi = (r.Hi >> shift) & 0xFF;
                if (first >= flo && first <= fhi)
                {
                    return n;
                }
            }
        }

        return 0;
    }

    private static PdfPrimitive? R(IPdfObjectResolver resolver, PdfPrimitive? p) => p is null ? null : resolver.Resolve(p);

    private static PdfPrimitive? Get(PdfDictionary d, string key) =>
        d.TryGetValue(PdfName.Intern(key), out PdfPrimitive? v) ? v : null;

    private static double? Number(PdfPrimitive? p) => p switch
    {
        PdfInteger i => i.Value,
        PdfReal r => r.Value,
        _ => null,
    };
}
