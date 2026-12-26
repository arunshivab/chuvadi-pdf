// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §9.6 — Simple fonts
//        PDF 32000-1:2008 §9.7 — Composite fonts (Type0)
//        PDF 32000-1:2008 §9.10 — Extraction of text content
// PHASE: Phase 1 — Chuvadi.Pdf.Fonts
//        v2.1.4 — longest-match-first byte consumption against the parsed
//                 ToUnicode map. Previously, simple fonts decoded one byte
//                 at a time and composite fonts decoded two bytes; that
//                 misses ToUnicode entries whose source code is wider
//                 than the font's nominal width — notably Word's
//                 Wingdings export, which encodes the original 0xFC
//                 glyph byte as the three UTF-8 bytes E2 9C 93 paired
//                 with a CMap entry <E29C93> <2713>. The new decoder
//                 derives the maximum window size from the CMap's
//                 codespace ranges and the highest key in the mapping,
//                 then tries widths from longest to shortest at each
//                 byte position. Encoding-based fallback for single
//                 bytes is preserved.
//        v2.1.5 — exposes ToUnicodeMap as a public read-only property so
//                 consumers (notably FontEmbedder when augmenting an
//                 embedded TrueType font's cmap) can inspect the
//                 CID → Unicode mapping that drives glyph-side remapping.
// Maps character codes from PDF text strings to Unicode codepoints.

using System;
using System.Collections.Generic;
using System.Text;
using Chuvadi.Pdf.Filters;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;

namespace Chuvadi.Pdf.Fonts;

/// <summary>
/// Represents a PDF font and provides character code to Unicode mapping
/// for text extraction purposes.
/// </summary>
/// <remarks>
/// Phase 1 supports text extraction only — no glyph rendering or metrics.
///
/// The mapping strategy, in priority order:
/// <list type="number">
///   <item>ToUnicode CMap — present in most modern PDFs, most accurate.</item>
///   <item>Encoding + glyph name lookup — for simple fonts without ToUnicode.</item>
///   <item>Direct code-as-Unicode — last resort for unrecognised configurations.</item>
/// </list>
///
/// PDF 32000-1:2008 §9.10.2 — Mapping character codes to Unicode values.
/// </remarks>
public sealed class PdfFont
{
    private readonly IReadOnlyDictionary<int, string>? _toUnicodeMap;
    private readonly PdfFontEncoding? _encoding;
    private readonly int _maxByteCount;
    private FontWidths? _widths;

    // 3.35.0 (E1): a Type 0 font's predefined CMap and its character
    // collection's ordering, for codes the ToUnicode CMap does not map.
    private PredefinedCMap? _cmap;
    private string? _ordering;

    // PDF codes are conventionally up to 4 bytes; longer windows would
    // overflow a signed 32-bit code anyway. The fallback (when neither a
    // codespace range nor the mapping suggests a wider window) is 2 bytes
    // for composite fonts and 1 byte for simple fonts — matching pre-v2.1.4
    // behaviour for the common cases.
    private const int MaxSupportedByteCount = 4;

    private PdfFont(
        IReadOnlyDictionary<int, string>? toUnicodeMap,
        IReadOnlyList<CodespaceRange>? codespaceRanges,
        PdfFontEncoding? encoding,
        bool isComposite)
    {
        _toUnicodeMap = toUnicodeMap;
        _encoding = encoding;
        _maxByteCount = DeriveMaxByteCount(toUnicodeMap, codespaceRanges, isComposite);
        IsComposite = isComposite;
    }

    /// <summary>
    /// Gets whether this is a composite (Type0) font, whose character codes may
    /// span more than one byte. N-1 (D-495): the redactor must never step a
    /// composite font's codes byte-by-byte; when their lengths are not known it
    /// fails closed instead, so a multi-byte code is never split.
    /// </summary>
    public bool IsComposite { get; }

    // ── Factory ───────────────────────────────────────────────────────────

    /// <summary>
    /// Builds a <see cref="PdfFont"/> from a font dictionary.
    /// </summary>
    /// <param name="fontDict">The font dictionary from the page Resources.</param>
    /// <param name="resolver">Used to resolve indirect objects (e.g. ToUnicode stream).</param>
    public static PdfFont FromDictionary(PdfDictionary fontDict, IPdfObjectResolver resolver)
    {
        if (fontDict is null)
        {
            throw new ArgumentNullException(nameof(fontDict));
        }

        if (resolver is null)
        {
            throw new ArgumentNullException(nameof(resolver));
        }

        PdfName? subtype = fontDict.Subtype;
        bool isComposite = subtype is not null &&
            subtype.Value.Equals("Type0", StringComparison.Ordinal);

        // Try ToUnicode first — most reliable for all font types.
        CMapParseResult? toUnicode = ParseToUnicode(fontDict, resolver);

        // For simple fonts, also parse the encoding as fallback.
        PdfFontEncoding? encoding = isComposite ? null : SimpleEncoding(fontDict, resolver);

        PredefinedCMap? cmap = null;
        string? ordering = null;
        if (isComposite)
        {
            if (fontDict.TryGetValue(PdfName.Intern("Encoding"), out PdfPrimitive? encodingEntry)
                && resolver.Resolve(encodingEntry) is PdfName encodingName)
            {
                cmap = PredefinedCMap.Get(encodingName.Value);
            }

            if (fontDict.TryGetValue(PdfName.Intern("DescendantFonts"), out PdfPrimitive? descendants)
                && resolver.Resolve(descendants) is PdfArray { Count: > 0 } array
                && resolver.Resolve(array[0]) is PdfDictionary cidFont
                && cidFont.TryGetValue(PdfName.Intern("CIDSystemInfo"), out PdfPrimitive? infoEntry)
                && resolver.Resolve(infoEntry) is PdfDictionary info
                && info.TryGetValue(PdfName.Intern("Ordering"), out PdfPrimitive? orderingEntry)
                && resolver.Resolve(orderingEntry) is PdfString orderingText)
            {
                ordering = Encoding.ASCII.GetString(orderingText.Bytes);
            }
        }

        return new PdfFont(
            toUnicode?.Mapping,
            toUnicode?.CodespaceRanges,
            encoding,
            isComposite)
        {
            _widths = FontWidths.FromDictionary(fontDict, resolver),
            _cmap = cmap,
            _ordering = ordering,
        };
    }

    /// <summary>
    /// The encoding of a simple font, as text reading uses it when there is no
    /// ToUnicode map (3.31; shared with the standard-14 embedding engine in
    /// 3.33.0, so a substitute shows exactly the glyphs the original named).
    /// </summary>
    /// <param name="fontDict">The simple font dictionary.</param>
    /// <param name="resolver">Resolves indirect references.</param>
    /// <returns>The font's encoding.</returns>
    internal static PdfFontEncoding SimpleEncoding(PdfDictionary fontDict, IPdfObjectResolver resolver)
    {
        PdfFontEncoding encoding;
        PdfPrimitive? encodingEntry =
            fontDict.TryGetValue(PdfName.Intern("Encoding"), out PdfPrimitive? enc)
                ? enc
                : null;

        if (encodingEntry is PdfReference encRef)
        {
            encodingEntry = resolver.Resolve(encRef);
        }

        // 3.31 (D-172, D-176), PDF 32000-1:2008 §9.6.6.1 and Table 114:
        // a standard 14 font with no /Encoding uses its built-in encoding,
        // and a /Differences dictionary without /BaseEncoding starts from
        // the font's implicit base encoding.
        string? standard14 = PdfFontEncoding.Standard14BuiltIn(fontDict.GetName(PdfName.Intern("BaseFont"))?.Value);
        if (encodingEntry is null && standard14 is not null)
        {
            encoding = PdfFontEncoding.FromTable(standard14);
        }
        else
        {
            string? implicitBase = PdfFontEncoding.HasImplicitBase(encodingEntry)
                ? standard14 ?? ImplicitBaseEncoding(fontDict, resolver)
                : null;
            encoding = PdfFontEncoding.Build(encodingEntry, implicitBase);
        }

        return encoding;
    }

    /// <summary>
    /// Returns a default font that maps codes directly to their Latin-1 equivalents.
    /// Used when no font dictionary is available.
    /// </summary>
    public static PdfFont Default()
    {
        return new PdfFont(
            toUnicodeMap: null,
            codespaceRanges: null,
            PdfFontEncoding.FromNamedEncoding("WinAnsiEncoding"),
            isComposite: false);
    }

    /// <summary>
    /// Constructs a font directly from explicit mappings, bypassing PDF
    /// dictionary parsing. Useful for synthetic PDFs, programmatic font
    /// construction, and unit tests that need deterministic mapping state.
    /// </summary>
    /// <param name="toUnicodeMap">
    /// Source-code-to-Unicode mapping. Keys are 1- to 4-byte codes packed
    /// big-endian into an int (e.g. the byte sequence 0xE2 0x9C 0x93 is the
    /// key 0xE29C93). May be <c>null</c>.
    /// </param>
    /// <param name="codespaceRanges">
    /// Optional codespace declarations from the source CMap. Used (together
    /// with the maximum key in <paramref name="toUnicodeMap"/>) to bound the
    /// byte window the decoder considers. May be <c>null</c>.
    /// </param>
    /// <param name="encoding">
    /// Optional single-byte encoding for fallback when no
    /// <paramref name="toUnicodeMap"/> entry matches a position.
    /// </param>
    /// <param name="isComposite">
    /// Whether this represents a Type0/composite font. Affects the default
    /// byte-window width when neither codespace ranges nor mapping keys
    /// suggest a wider window.
    /// </param>
    public static PdfFont FromMappings(
        IReadOnlyDictionary<int, string>? toUnicodeMap,
        IReadOnlyList<CodespaceRange>? codespaceRanges = null,
        PdfFontEncoding? encoding = null,
        bool isComposite = false)
    {
        return new PdfFont(toUnicodeMap, codespaceRanges, encoding, isComposite);
    }

    // ── Public API ────────────────────────────────────────────────────────

    /// <summary>
    /// The ToUnicode CMap mapping (source code → Unicode string) for this
    /// font, or <c>null</c> when the font has no ToUnicode entry.
    /// </summary>
    /// <remarks>
    /// Keys are character codes (1- to 4-byte source codes packed
    /// big-endian into an integer); values are the corresponding Unicode
    /// strings, which may be one or more <c>char</c> code units. For most
    /// font dictionaries the keys equal the glyph indices (CIDs) used in
    /// text-showing operators; this is the basis for the v2.1.5 cmap
    /// remap path in <c>FontEmbedder</c>.
    /// </remarks>
    public IReadOnlyDictionary<int, string>? ToUnicodeMap => _toUnicodeMap;

    /// <summary>
    /// Measures a shown string with the font's glyph widths (/Widths for a
    /// simple font, /W and /DW for a Type0 font with the Identity-H encoding).
    /// </summary>
    /// <param name="bytes">The raw bytes of a Tj, TJ or similar operand.</param>
    /// <param name="width">The summed glyph width, in thousandths of text space.</param>
    /// <param name="codeCount">The number of character codes (for character spacing).</param>
    /// <param name="spaceCount">The number of single-byte code 32s (for word spacing).</param>
    /// <returns><see langword="true"/> when the font's widths are known.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="bytes"/> is null.</exception>
    public bool TryMeasure(byte[] bytes, out double width, out int codeCount, out int spaceCount)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (_widths is null)
        {
            width = 0;
            codeCount = 0;
            spaceCount = 0;
            return false;
        }

        _widths.Measure(bytes, out width, out codeCount, out spaceCount);
        return true;
    }

    /// <summary>
    /// Steps a show operand's bytes into glyphs, each with its byte length and
    /// advance width (1000-unit glyph space). A composite (Type0) font steps by
    /// code — two bytes for Identity-H, or per its predefined CMap — and a simple
    /// font one byte per glyph. The redactor uses this to locate and remove whole
    /// glyphs without splitting a multi-byte code (3.37.0, D-492 C-1).
    /// </summary>
    /// <param name="bytes">The raw bytes of a <c>Tj</c>/<c>TJ</c> string operand.</param>
    /// <returns>The glyph steps in order, or an empty list when the widths are unknown.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="bytes"/> is null.</exception>
    public IReadOnlyList<GlyphStep> StepGlyphs(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        return _widths is null ? System.Array.Empty<GlyphStep>() : _widths.Steps(bytes);
    }

    /// <summary>
    /// Gets whether the font writes vertically: a Type 0 font whose
    /// <c>/Encoding</c> is a vertical predefined CMap (<c>Identity-V</c>,
    /// <c>UniJIS-UTF16-V</c> and so on). <see cref="TryMeasure"/> then gives
    /// the vertical advance (normally negative). Since 3.35.0.
    /// </summary>
    public bool IsVertical => _cmap?.IsVertical ?? (_widths?.IsVertical ?? false);

    /// <summary>
    /// Gets whether this composite font's writing mode is indeterminate: its
    /// embedded CMap's body <c>/WMode</c> and stream-dictionary <c>/WMode</c>
    /// conflict, or one is present but unreadable. Viewers then lay the text
    /// out differently, so a redactor must fail closed on any run that touches
    /// a redaction box rather than trust one orientation (D-502 N-1a).
    /// </summary>
    public bool IsVerticalIndeterminate => _widths?.VerticalIndeterminate ?? false;

    /// <summary>
    /// Converts a sequence of bytes from a PDF text string operator to Unicode text.
    /// </summary>
    /// <param name="bytes">The raw bytes from a Tj, TJ, or similar operator.</param>
    /// <returns>The decoded Unicode string.</returns>
    /// <remarks>
    /// v2.1.4: at each byte position the decoder tries widths from
    /// <see cref="MaxSupportedByteCount"/> down to 1 against the ToUnicode
    /// mapping; the first width whose packed code is present in the map
    /// consumes that many bytes. If no width matches, the byte falls
    /// through to the single-byte encoding fallback and the cursor advances
    /// by one. This correctly handles 1-byte simple-font CMaps, 2-byte
    /// composite CMaps, and 3-byte CMaps emitted by Word for
    /// non-Latin/symbol fonts (UTF-8 encoding of the semantic Unicode
    /// codepoint as the source code).
    /// </remarks>
    public string Decode(byte[] bytes)
    {
        if (bytes is null)
        {
            throw new ArgumentNullException(nameof(bytes));
        }

        if (bytes.Length == 0)
        {
            return string.Empty;
        }

        StringBuilder sb = new StringBuilder(bytes.Length);

        // 3.35.0 (E1): a Type 0 font with a predefined CMap other than
        // Identity, or with Identity and no ToUnicode CMap, is read code by
        // code through the CMap (§9.7.6.2). Each code's text comes from the
        // ToUnicode CMap, else from the code itself for a Unicode CMap, else
        // from its CID through the character collection (§9.10.2).
        if (_cmap is not null
            && (!_cmap.Name.StartsWith("Identity-", StringComparison.Ordinal)
                || (_toUnicodeMap is null && _ordering is "GB1" or "CNS1" or "Japan1" or "Korea1")))
        {
            int at = 0;
            while (at < bytes.Length)
            {
                int length = _cmap.Next(bytes.AsSpan(at), out int code, out int cid);
                string? text = null;
                if (_toUnicodeMap is not null && _toUnicodeMap.TryGetValue(code, out string? mapped))
                {
                    text = mapped;
                }
                else if (_cmap.IsUnicode)
                {
                    text = _cmap.CodeToUnicode(bytes.AsSpan(at, length));
                }
                else if (_ordering is not null)
                {
                    text = PredefinedCMap.CidToUnicode(_ordering, cid);
                }

                sb.Append(text);
                at += length;
            }

            return sb.ToString();
        }

        int i = 0;

        while (i < bytes.Length)
        {
            int matched = TryMatchLongest(bytes, i, sb);

            if (matched > 0)
            {
                i += matched;
            }
            else
            {
                // No multi-byte hit; fall through to the single-byte
                // encoding/fallback decode and advance one byte.
                sb.Append(DecodeCode(bytes[i]));
                i++;
            }
        }

        return sb.ToString();
    }

    /// <summary>
    /// The character a simple font's encoding gives a 1-byte code (3.31,
    /// D-175): its <c>/Encoding</c> (named, or a base with <c>/Differences</c>)
    /// through the Adobe Glyph List, without the ToUnicode CMap. This is what
    /// selects a glyph in a TrueType font's Unicode cmap (PDF 32000-1:2008
    /// §9.6.6.4); the ToUnicode CMap is for extraction only.
    /// </summary>
    /// <param name="code">The character code, 0 to 255.</param>
    /// <returns>The character, or '\0' for a composite font, a code outside 0 to 255, or a code the encoding does not map.</returns>
    public char GetEncodingCharacter(int code) =>
        _encoding is not null && code >= 0 && code <= 255 ? _encoding.GetCharacter((byte)code) : '\0';

    /// <summary>
    /// Converts a single character code to a Unicode string.
    /// Returns an empty string when the code cannot be mapped.
    /// </summary>
    public string DecodeCode(int code)
    {
        // ToUnicode CMap takes priority.
        if (_toUnicodeMap is not null && _toUnicodeMap.TryGetValue(code, out string? unicode))
        {
            return unicode;
        }

        // Encoding fallback for simple fonts.
        if (_encoding is not null && code >= 0 && code <= 255)
        {
            char c = _encoding.GetCharacter((byte)code);

            if (c != '\0')
            {
                return c.ToString();
            }
        }

        // Last resort: direct code-point interpretation.
        if (code >= 0x20 && code <= 0x7E)
        {
            return ((char)code).ToString();
        }

        return string.Empty;
    }

    // ── Private decoding ──────────────────────────────────────────────────

    /// <summary>
    /// Attempts to match the longest ToUnicode entry starting at
    /// <paramref name="start"/>. Appends the matched Unicode string to
    /// <paramref name="sb"/> and returns the number of bytes consumed,
    /// or 0 if no width matches.
    /// </summary>
    private int TryMatchLongest(byte[] bytes, int start, StringBuilder sb)
    {
        if (_toUnicodeMap is null)
        {
            return 0;
        }

        int available = bytes.Length - start;
        int tryCount = _maxByteCount < available ? _maxByteCount : available;

        for (int n = tryCount; n >= 1; n--)
        {
            int code = 0;

            for (int k = 0; k < n; k++)
            {
                code = (code << 8) | bytes[start + k];
            }

            if (_toUnicodeMap.TryGetValue(code, out string? unicode))
            {
                sb.Append(unicode);
                return n;
            }
        }

        return 0;
    }

    /// <summary>
    /// Computes the maximum byte width the decoder should consider when
    /// matching ToUnicode entries. The result is the maximum of: the
    /// largest <see cref="CodespaceRange.ByteCount"/>, the byte width
    /// implied by the highest key in <paramref name="map"/>, and the
    /// minimum implied by the font subtype (2 for composite, 1 for
    /// simple). Capped at <see cref="MaxSupportedByteCount"/>.
    /// </summary>
    private static int DeriveMaxByteCount(
        IReadOnlyDictionary<int, string>? map,
        IReadOnlyList<CodespaceRange>? ranges,
        bool isComposite)
    {
        int maxFromRanges = 0;

        if (ranges is not null)
        {
            foreach (CodespaceRange r in ranges)
            {
                if (r.ByteCount > maxFromRanges)
                {
                    maxFromRanges = r.ByteCount;
                }
            }
        }

        int maxFromKeys = 0;

        if (map is not null)
        {
            int maxKey = 0;

            foreach (int key in map.Keys)
            {
                if (key > maxKey)
                {
                    maxKey = key;
                }
            }

            if (maxKey > 0xFFFFFF) { maxFromKeys = 4; }
            else if (maxKey > 0xFFFF) { maxFromKeys = 3; }
            else if (maxKey > 0xFF) { maxFromKeys = 2; }
            else { maxFromKeys = 1; }
        }

        int floor = isComposite ? 2 : 1;
        int result = floor;

        if (maxFromRanges > result) { result = maxFromRanges; }
        if (maxFromKeys > result) { result = maxFromKeys; }

        if (result > MaxSupportedByteCount) { result = MaxSupportedByteCount; }

        return result;
    }

    // ── ToUnicode parsing ─────────────────────────────────────────────────

    internal static byte[] DecodeFilterChain(PdfStream stream, IPdfObjectResolver resolver)
    {
        byte[] current = stream.RawBytes;
        PdfPrimitive? filter = stream.Dictionary.TryGetValue(PdfName.Filter, out PdfPrimitive? fv)
            ? resolver.Resolve(fv)
            : null;
        PdfPrimitive? parms = stream.Dictionary.TryGetValue(PdfName.Intern("DecodeParms"), out PdfPrimitive? pv)
            ? resolver.Resolve(pv)
            : null;
        FilterPipeline pipeline = FilterRegistry.CreateDefaultPipeline();

        if (filter is PdfName single)
        {
            return pipeline.Decode(
                FilterRegistry.ResolveAlias(single.Value), current, FilterParameters.FromDictionary(parms, 0));
        }

        if (filter is PdfArray chain)
        {
            for (int i = 0; i < chain.Count; i++)
            {
                if (resolver.Resolve(chain[i]) is PdfName name)
                {
                    current = pipeline.Decode(
                        FilterRegistry.ResolveAlias(name.Value), current, FilterParameters.FromDictionary(parms, i));
                }
            }
        }

        return current;
    }

    // The implicit base encoding of a font that is not standard 14 (Table
    // 114): an embedded program's built-in encoding (a Type 1 program's
    // /Encoding, a CFF program's Encoding; StandardEncoding for a
    // non-symbolic TrueType or OpenType program, §9.6.6.4), otherwise
    // StandardEncoding for a non-symbolic font. Null for a symbolic font
    // whose built-in encoding cannot be read; WinAnsiEncoding is then the
    // base, as before 3.31.
    private static string? ImplicitBaseEncoding(PdfDictionary fontDict, IPdfObjectResolver resolver)
    {
        PdfDictionary? descriptor = fontDict.TryGetValue(PdfName.Intern("FontDescriptor"), out PdfPrimitive? fdp)
            ? resolver.Resolve(fdp) as PdfDictionary
            : null;
        bool symbolic = descriptor is not null
            && descriptor.TryGetValue(PdfName.Intern("Flags"), out PdfPrimitive? flagsPrim)
            && resolver.Resolve(flagsPrim) is PdfInteger flags
            && (flags.Value & 4) != 0;
        string? standard = symbolic ? null : BuiltInEncodings.Standard;
        if (descriptor is null)
        {
            return standard;
        }

        try
        {
            if (descriptor.TryGetValue(PdfName.Intern("FontFile"), out PdfPrimitive? ff) && resolver.Resolve(ff) is PdfStream type1)
            {
                char[]? builtIn = FontProgramEncoding.FromType1(DecodeFilterChain(type1, resolver));
                return builtIn is null ? standard : new string(builtIn);
            }

            if (descriptor.TryGetValue(PdfName.Intern("FontFile3"), out PdfPrimitive? ff3) && resolver.Resolve(ff3) is PdfStream program
                && program.Dictionary.GetName(PdfName.Intern("Subtype"))?.Value == "Type1C")
            {
                char[]? builtIn = FontProgramEncoding.FromCff(DecodeFilterChain(program, resolver));
                return builtIn is null ? standard : new string(builtIn);
            }
        }
        catch (Exception ex) when (!PdfWorkScope.IsAbort(ex))
        {
            return standard;
        }

        return standard;
    }

    private static CMapParseResult? ParseToUnicode(
        PdfDictionary fontDict,
        IPdfObjectResolver resolver)
    {
        if (!fontDict.TryGetValue(PdfName.Intern("ToUnicode"), out PdfPrimitive? toUnicodeRef))
        {
            return null;
        }

        PdfPrimitive resolved = resolver.Resolve(toUnicodeRef);

        if (resolved is not PdfStream stream)
        {
            return null;
        }

        // Decode the stream through its whole /Filter chain (a single name or
        // an array), with the matching /DecodeParms for each filter.
        byte[] rawBytes;
        try
        {
            rawBytes = DecodeFilterChain(stream, resolver);
        }
        catch (FilterException ex)
        {
            // 3.34.0 (#52c): a damaged ToUnicode stream gives the mappings
            // decoded before the damage (a single filter), or none, and the
            // font's encoding maps the rest, instead of failing the page.
            bool chain = stream.Dictionary.TryGetValue(PdfName.Filter, out PdfPrimitive? f) && resolver.Resolve(f) is PdfArray { Count: > 1 };
            if (chain || ex.PartialOutput is not { Length: > 0 } partial)
            {
                return null;
            }

            rawBytes = partial;
        }

        CMapParser parser = new CMapParser(rawBytes);
        return parser.ParseFull();
    }
}

/// <summary>
/// One glyph step over a text show operand (3.37.0, D-492 C-1): the number of
/// bytes the code occupies, its advance <see cref="Width"/> in 1000-unit glyph
/// space, and whether it is a single-byte space (code 32) subject to word
/// spacing. Produced by <see cref="PdfFont.StepGlyphs(byte[])"/>.
/// </summary>
/// <param name="ByteLength">Bytes the code occupies: 1 for a simple font, 2 for Identity-H.</param>
/// <param name="Width">Advance width in 1000-unit glyph space.</param>
/// <param name="WordSpaceByte">True for a single-byte space (code 32) that takes word spacing.</param>
public readonly record struct GlyphStep(int ByteLength, double Width, bool WordSpaceByte);
