// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §9.7.4   — CIDFontType2 (TrueType-based CID fonts)
//                          §9.7.4.2 — CIDToGIDMap entry
//                          §9.8     — Font descriptors
//                          §9.9     — Embedded font programs
// PHASE: Phase 2.0 — SVG export
//        v2.1.2 — hoisted from TextDispatcher so the display-list-based
//                 SvgRenderer pipeline can embed font programs as well.
//                 Without this, browsers substitute the PDF's embedded
//                 subsetted fonts with system Times/Arial, whose glyph
//                 advance widths differ from the PDF's, producing visible
//                 inter-character drift (the "Developed India's First..."
//                 splayed bold-italic symptom).
//        v2.1.5 — for Type0 TrueType (FontFile2 / CIDFontType2) fonts with
//                 a ToUnicode CMap, rewrites the embedded font program's
//                 cmap table so the browser can locate each glyph by its
//                 semantic Unicode code point. Without this rewrite,
//                 symbol fonts like Wingdings (which carry glyphs at
//                 legacy Windows code points such as 0xFC for the
//                 checkmark) fall back to a generic system glyph when the
//                 SVG text element asks for U+2713 ✓. Mirrors pdf2htmlEX's
//                 font remapping strategy.
//        v2.1.6 — for /FontFile3 subtypes /Type1C and /CIDFontType0C
//                 (bare CFF programs), wraps the CFF in an OpenType (OTTO)
//                 envelope with a synthesised cmap, so browsers can
//                 address each glyph by semantic Unicode code point.
//                 The /OpenType subtype is already a complete OpenType
//                 font and is passed through unchanged. CID fonts compose
//                 the ToUnicode CMap with CffLoader's charset CID→GID;
//                 simple fonts compose CffLoader's charset name→GID with
//                 the Adobe Glyph List name→Unicode resolver.

using System;
using System.Collections.Generic;
using System.Text;
using Chuvadi.Pdf.Fonts;
using Chuvadi.Pdf.Fonts.Rendering;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;
using Chuvadi.Pdf.Rendering.DisplayList;

namespace Chuvadi.Pdf.Svg;

/// <summary>
/// Extracts a PDF font's embedded program (TrueType or CFF/OpenType) and
/// emits it into an SVG document as a CSS <c>@font-face</c> rule. For
/// Type0 TrueType fonts with a ToUnicode CMap, the embedded program's
/// cmap table is rewritten so the browser can locate each glyph by its
/// semantic Unicode code point. For CFF fonts (/FontFile3 subtypes
/// /Type1C and /CIDFontType0C), the bare CFF program is wrapped in an
/// OpenType (OTTO) envelope with a synthesised cmap (v2.1.6).
/// </summary>
/// <remarks>
/// <para>
/// PDF 32000-1 §9.9 defines three embedded-font-program streams:
/// </para>
/// <list type="bullet">
///   <item><c>/FontFile</c> — Type 1 (PostScript). Browsers cannot read it, so
///   its glyphs are written into an OpenType font (3.38.0).</item>
///   <item><c>/FontFile2</c> — TrueType. Browsers consume this directly with
///   <c>format("truetype")</c>. The v2.1.5 cmap remap path runs here.</item>
///   <item><c>/FontFile3</c> — CFF (Compact Font Format) or OpenType. The
///   stream's <c>/Subtype</c> distinguishes the three cases (/Type1C,
///   /CIDFontType0C, /OpenType). The first two are bare CFF programs and
///   are wrapped in an OTTO envelope (v2.1.6); the third is already a
///   complete OpenType font and is passed through unchanged. All three
///   are consumed by browsers with <c>format("opentype")</c>.</item>
/// </list>
/// <para>
/// For composite (Type0) fonts the FontDescriptor lives on the descendant
/// font, not the top-level font dictionary. <see cref="ResolveDescendant"/>
/// and <see cref="ResolveFontDescriptor"/> handle the indirection.
/// </para>
/// </remarks>
internal static class FontEmbedder
{
    // N-3 (D-495): returns the decoded sfnt (TrueType or OpenType) font program
    // for fontDict, or null when there is none or it is a bare CFF (/Type1C,
    // /CIDFontType0C) the glyph-outline renderer cannot open directly. Used to
    // draw an unmapped glyph by its outline rather than as a replacement char.
    internal static byte[]? TryGetSfntProgram(PdfDictionary fontDict, IPdfObjectResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(fontDict);
        ArgumentNullException.ThrowIfNull(resolver);

        PdfDictionary? descendant = ResolveDescendant(fontDict, resolver);
        PdfDictionary? descriptor = ResolveFontDescriptor(fontDict, descendant, resolver);
        if (descriptor is null)
        {
            return null;
        }

        PdfStream? program = null;
        if (descriptor.TryGetValue(PdfName.Intern("FontFile2"), out PdfPrimitive? ff2)
            && resolver.Resolve(ff2) is PdfStream ff2Stream)
        {
            program = ff2Stream;
        }
        else if (descriptor.TryGetValue(PdfName.Intern("FontFile3"), out PdfPrimitive? ff3)
            && resolver.Resolve(ff3) is PdfStream ff3Stream
            && ff3Stream.Dictionary.TryGetValue(PdfName.Intern("Subtype"), out PdfPrimitive? sub)
            && sub is PdfName subName && subName.Value == "OpenType")
        {
            program = ff3Stream;
        }

        if (program is null)
        {
            return null;
        }

        try
        {
            byte[] bytes = StreamDecoder.Decode(program);
            return bytes.Length > 0 ? bytes : null;
        }
        catch (Exception abortCheck) when (!Chuvadi.Pdf.Primitives.PdfWorkScope.IsAbort(abortCheck))
        {
            return null;
        }
    }

    /// <summary>
    /// The glyphs of an embedded font: for a Type 0 font with a ToUnicode CMap and for a
    /// Type 1 font, mapped as <see cref="TryEmbed"/> maps them; for any other simple font,
    /// as the raster renderer picks them, next to what a browser finds in
    /// <paramref name="embedded"/>, the program the SVG has. Null for any other font.
    /// </summary>
    internal static CompositeFontGlyphs? TryGetGlyphs(PdfDictionary fontDict, PdfFont? pdfFont, IPdfObjectResolver resolver, byte[]? embedded)
    {
        PdfDictionary? descendant = ResolveDescendant(fontDict, resolver);
        if (descendant is null && TryConvertType1(fontDict, pdfFont, resolver) is (Type1Converter type1, Dictionary<int, int> type1Cmap))
        {
            return new CompositeFontGlyphs(type1.GetGlyphOutline, type1.GlyphByCode, type1Cmap);
        }

        if (descendant is null && pdfFont is not null)
        {
            return TryGetSimpleGlyphs(fontDict, pdfFont, resolver, embedded);
        }

        if (descendant is null || pdfFont?.ToUnicodeMap is not { Count: > 0 } toUnicode
            || ResolveFontDescriptor(fontDict, descendant, resolver) is not PdfDictionary descriptor)
        {
            return null;
        }

        try
        {
            if (descriptor.TryGetValue(PdfName.Intern("FontFile2"), out PdfPrimitive? trueType)
                && resolver.Resolve(trueType) is PdfStream)
            {
                if (TryGetSfntProgram(fontDict, resolver) is not byte[] program)
                {
                    return null;
                }

                IReadOnlyDictionary<int, int>? map = ParseCidToGidMap(descendant, resolver);
                return new CompositeFontGlyphs(new FontRenderer(program).GetGlyphOutline, map, BuildUnicodeToGid(toUnicode, map));
            }

            if (descriptor.TryGetValue(PdfName.Intern("FontFile3"), out PdfPrimitive? cff)
                && resolver.Resolve(cff) is PdfStream stream
                && stream.Dictionary.Subtype?.Value == "CIDFontType0C")
            {
                CffLoader loader = new CffLoader(StreamDecoder.Decode(stream));
                IReadOnlyDictionary<int, int>? map = loader.CidToGid.Count > 0 ? loader.CidToGid : ParseCidToGidMap(descendant, resolver);
                return new CompositeFontGlyphs(loader.GetGlyphOutline, map, BuildUnicodeToGid(toUnicode, map));
            }
        }
        catch (Exception ex) when (!Chuvadi.Pdf.Primitives.PdfWorkScope.IsAbort(ex))
        {
            // A program that cannot be read is left to the text elements.
        }

        return null;
    }

    /// <summary>
    /// Attempts to extract <paramref name="fontDict"/>'s embedded font program
    /// and register it as a CSS <c>@font-face</c> rule on
    /// <paramref name="writer"/>. Returns the assigned unique CSS family name
    /// on success, or <c>null</c> when the font is not embeddable (no
    /// FontFile2/FontFile3 stream, or stream decode failed).
    /// </summary>
    /// <param name="fontDict">The PDF font dictionary to embed.</param>
    /// <param name="baseFont">
    /// The font's BaseFont name with any subset prefix already stripped
    /// (e.g. <c>"TimesNewRomanPS-BoldMT"</c>, not <c>"ABCDEF+TimesNewRomanPS-BoldMT"</c>).
    /// </param>
    /// <param name="writer">The SVG writer to register the @font-face on.</param>
    /// <param name="resolver">Resolver for indirect object references.</param>
    /// <param name="emittedFamilies">
    /// The families already registered on this writer, with their programs. Used to
    /// avoid emitting duplicate <c>@font-face</c> rules when the same font
    /// program is referenced multiple times.
    /// </param>
    /// <param name="pdfFont">
    /// Optional. When provided and the embedded program is a TrueType font
    /// belonging to a Type0 font dictionary, the program's cmap table is
    /// rewritten to map semantic Unicode code points (derived from the
    /// font's ToUnicode CMap) to glyph indices. Also consulted by the
    /// v2.1.6 CFF wrap path for CIDFontType0C fonts. Pass <c>null</c> to
    /// skip the cmap remap step, falling back to v2.1.4 behaviour.
    /// </param>
    internal static string? TryEmbed(
        PdfDictionary fontDict,
        string baseFont,
        SvgWriter writer,
        IPdfObjectResolver resolver,
        Dictionary<string, byte[]> emittedFamilies,
        PdfFont? pdfFont = null)
    {
        ArgumentNullException.ThrowIfNull(fontDict);
        ArgumentNullException.ThrowIfNull(baseFont);
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentNullException.ThrowIfNull(emittedFamilies);

        PdfDictionary? descendant = ResolveDescendant(fontDict, resolver);
        PdfDictionary? descriptor = ResolveFontDescriptor(fontDict, descendant, resolver);
        if (descriptor is null) { return null; }

        // 3.38.0 (D-1074): a Type 1 program (FontFile) is not a font a browser can
        // read; its glyphs are written into an OpenType font.
        if (descendant is null && TryConvertType1(fontDict, pdfFont, resolver) is (Type1Converter type1, Dictionary<int, int> type1Cmap))
        {
            if (type1Cmap.Count == 0)
            {
                return null;    // no character finds a glyph: all are drawn by their outlines
            }

            FontStyle style = TextStyle(baseFont, descriptor, resolver);
            try
            {
                return Register(
                    type1.ToOpenType(type1Cmap, ResolveFontName(descriptor), style.IsBold, style.IsItalic),
                    "opentype", baseFont, writer, emittedFamilies);
            }
            catch (FontRenderingException)
            {
                return null;
            }
        }

        // Prefer FontFile2 (TrueType) over FontFile3 (CFF/OpenType).
        PdfStream? fontProgram = null;
        string? format = null;
        string? fontFile3Subtype = null;
        if (descriptor.TryGetValue(PdfName.Intern("FontFile2"), out PdfPrimitive? ff2)
            && resolver.Resolve(ff2) is PdfStream ff2Stream)
        {
            fontProgram = ff2Stream;
            format = "truetype";
        }
        else if (descriptor.TryGetValue(PdfName.Intern("FontFile3"), out PdfPrimitive? ff3)
            && resolver.Resolve(ff3) is PdfStream ff3Stream)
        {
            fontProgram = ff3Stream;
            // PDF 32000-1 §9.9 Table 126: /FontFile3 Subtype is one of
            // /Type1C, /CIDFontType0C, /OpenType. The first two are CFF
            // programs that we wrap in an OpenType envelope (v2.1.6); the
            // third is already a complete OpenType font and is passed
            // through unchanged. Browsers accept all three under
            // format("opentype").
            if (ff3Stream.Dictionary.TryGetValue(PdfName.Intern("Subtype"), out PdfPrimitive? sub)
                && sub is PdfName subName)
            {
                fontFile3Subtype = subName.Value;
            }
            format = "opentype";
        }
        if (fontProgram is null || format is null) { return null; }

        byte[] fontBytes;
        try { fontBytes = StreamDecoder.Decode(fontProgram); }
        catch (Exception abortCheck) when (!Chuvadi.Pdf.Primitives.PdfWorkScope.IsAbort(abortCheck)) { return null; }
        if (fontBytes.Length == 0) { return null; }

        // v2.1.5 — cmap remap for Type0 TrueType fonts.
        //
        // Eligibility (all must hold):
        //   * pdfFont is non-null and exposes a non-empty ToUnicodeMap
        //   * embedded program is TrueType (FontFile2, format == "truetype")
        //   * font dictionary is Type0 (descendant is non-null)
        //
        // For simple fonts (descendant is null) we don't remap: the
        // existing font cmap already maps the encoding code points the
        // browser will use, and we don't have a CIDToGIDMap layer to invert.
        // CFF font remapping is handled by the v2.1.6 wrap path below.
        if (pdfFont is not null
            && format == "truetype"
            && descendant is not null
            && pdfFont.ToUnicodeMap is { Count: > 0 } toUnicode)
        {
            IReadOnlyDictionary<int, int>? cidToGid = ParseCidToGidMap(descendant, resolver);
            Dictionary<int, int> unicodeToGid = BuildUnicodeToGid(toUnicode, cidToGid);

            if (unicodeToGid.Count > 0)
            {
                try
                {
                    fontBytes = TrueTypeFontPatch.WithAugmentedCmap(fontBytes, unicodeToGid);
                }
                catch (FontRenderingException)
                {
                    // Patch failed (corrupt font program); fall through with
                    // the original bytes. Browser will render with the
                    // legacy fallback as in v2.1.4.
                }
            }
        }

        // 3.30 (D-105): a simple TrueType font whose cmap has only Macintosh
        // subtables is rejected by browsers ("no supported subtables"). It
        // gets a Unicode cmap mapping each character the SVG text uses to the
        // glyph the raster renderer draws for that code.
        if (pdfFont is not null && format == "truetype" && descendant is null && !HasWindowsOrUnicodeCmap(fontBytes))
        {
            Dictionary<int, int> byCode = new Dictionary<int, int>();
            AddCodeMappings(byCode, fontBytes, pdfFont, IsSymbolic(descriptor));
            if (byCode.Count > 0)
            {
                try
                {
                    fontBytes = TrueTypeFontPatch.WithAugmentedCmap(fontBytes, byCode);
                }
                catch (FontRenderingException)
                {
                    // Corrupt font program: embed it as it is.
                }
            }
        }
        else if (pdfFont is not null && format == "truetype" && descendant is null)
        {
            // 3.34.0 (#36): a simple TrueType font whose own Windows or
            // Unicode cmap would lead the browser to another glyph than the
            // one the raster renderer draws for a code (its ToUnicode
            // contradicts its encoding: 6 of 1,092 pdf.js test files, none of
            // the 417-file corpus) gets the same Unicode cmap as above, so the
            // SVG shows the raster renderer's glyphs. A font whose cmap
            // already agrees is embedded unchanged.
            Dictionary<int, int>? remap = RasterCmapIfBrowserDiffers(fontBytes, pdfFont, IsSymbolic(descriptor), fontDict, resolver);
            if (remap is not null)
            {
                try
                {
                    fontBytes = TrueTypeFontPatch.WithAugmentedCmap(fontBytes, remap);
                }
                catch (FontRenderingException)
                {
                    // Corrupt font program: embed it as it is.
                }
            }
        }

        // v2.1.6 — wrap CFF font programs in an OpenType (OTTO) envelope.
        //
        // /FontFile3 with subtype /Type1C (simple CFF) or /CIDFontType0C
        // (CID-keyed CFF) is a bare CFF program; browsers cannot consume it
        // directly and silently fall back to a system font. We wrap it in an
        // OpenType envelope with a synthesised cmap that maps semantic Unicode
        // code points to glyph indices, so the browser can locate each glyph.
        //
        // /OpenType is already a complete OpenType/SFNT font and is passed
        // through unchanged — wrapping it would double-wrap a finished font.
        if (fontFile3Subtype is "Type1C" or "CIDFontType0C")
        {
            byte[]? wrapped = TryWrapCff(
                fontDict,
                baseFont,
                fontBytes, fontFile3Subtype, descriptor, descendant, pdfFont, resolver);
            if (wrapped is null)
            {
                // A bare CFF program is not a font a browser can load (3.30):
                // leave the text to the fallback font instead of embedding
                // data that fails to decode.
                return null;
            }

            fontBytes = wrapped;
        }

        // 3.30 (D-105): browsers reject a font without OS/2, name and post
        // tables ("OTS parsing error") and draw the text in a fallback font.
        // PDF subsets often omit them, so the missing ones are added.
        if (IsSfnt(fontBytes))
        {
            try
            {
                FontStyle style = TextStyle(baseFont, descriptor, resolver);
                fontBytes = TrueTypeFontPatch.WithRequiredTables(fontBytes, ResolveFontName(descriptor), style.IsBold, style.IsItalic);
            }
            catch (FontRenderingException)
            {
                // A damaged table directory: embed the bytes as they are.
            }
        }

        return Register(fontBytes, format, baseFont, writer, emittedFamilies);
    }

    // Adds the @font-face rule, unless the same program has one, and returns its family.
    private static string Register(
        byte[] fontBytes, string format, string baseFont, SvgWriter writer, Dictionary<string, byte[]> emittedFamilies)
    {
        // The family-name format encodes the sanitized BaseFont and the byte
        // length so that two same-named subsets with different contents
        // produce different family names. Two with the same length too are told
        // apart by a number (3.38.0).
        string name = $"chuvadi_{SanitizeFontName(baseFont)}_{fontBytes.Length:X}";
        string family = name;
        for (int n = 2; emittedFamilies.TryGetValue(family, out byte[]? known) && !known.AsSpan().SequenceEqual(fontBytes); n++)
        {
            family = name + "_" + n.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        if (emittedFamilies.TryAdd(family, fontBytes))
        {
            string dataUrl = $"data:font/{format};base64,{Convert.ToBase64String(fontBytes)}";
            writer.AddFontFace(family, dataUrl, format);
        }
        return family;
    }

    // The glyphs of a simple font's TrueType or CFF program. Producers such as
    // LibreOffice give Indic text in such fonts: one code for a conjunct or a vowel sign
    // that is already in its place, which a browser would arrange once more.
    private static CompositeFontGlyphs? TryGetSimpleGlyphs(
        PdfDictionary fontDict, PdfFont pdfFont, IPdfObjectResolver resolver, byte[]? embedded)
    {
        if (ResolveFontDescriptor(fontDict, null, resolver) is not PdfDictionary descriptor)
        {
            return null;
        }

        PdfStream? stream = null;
        foreach (string key in new[] { "FontFile2", "FontFile3" })
        {
            if (stream is null && descriptor.TryGetValue(PdfName.Intern(key), out PdfPrimitive? entry))
            {
                stream = resolver.Resolve(entry) as PdfStream;
            }
        }

        if (stream is null)
        {
            return null;
        }

        try
        {
            FontRenderer program = new FontRenderer(StreamDecoder.Decode(stream));
            Func<int, int> browser = embedded is null ? _ => 0 : BrowserLookup(embedded, new FontRenderer(embedded));
            bool symbolic = IsSymbolic(descriptor);
            Dictionary<int, int> byCode = new Dictionary<int, int>();
            Dictionary<int, int> byCharacter = new Dictionary<int, int>();
            for (int code = 0; code < 256; code++)
            {
                int glyph = EmbeddedGlyphs.ForSimpleCode(program, pdfFont, code, symbolic);
                if (glyph > 0)
                {
                    byCode[code] = glyph;
                }

                int character = SingleCodePoint(pdfFont.DecodeCode(code));
                if (character >= 0)
                {
                    byCharacter[character] = browser(character);
                }
            }

            return new CompositeFontGlyphs(program.GetGlyphOutline, byCode, byCharacter, browser);
        }
        catch (Exception ex) when (!Chuvadi.Pdf.Primitives.PdfWorkScope.IsAbort(ex))
        {
            // A program that cannot be read is left to the text elements.
            return null;
        }
    }

    // The glyph a browser finds for a character: through a Unicode subtable when there
    // is one, otherwise through a (3,0) symbol subtable at U+F000 plus the character.
    private static Func<int, int> BrowserLookup(byte[] program, FontRenderer renderer)
    {
        bool unicodeCmap = HasCmapSubtable(program, unicode: true);
        bool symbolCmap = HasCmapSubtable(program, unicode: false);
        return character =>
            unicodeCmap ? renderer.GetGlyphIndexUnicode(character)
            : symbolCmap && character <= 0xFF ? renderer.GetGlyphIndexForCode(character, symbolic: true)
            : 0;
    }

    // The glyphs of an embedded Type 1 program, and the glyph each character of the
    // text finds: the one its code draws. Null when the font has no such program or
    // it cannot be read.
    private static (Type1Converter Glyphs, Dictionary<int, int> CharacterToGlyph)? TryConvertType1(
        PdfDictionary fontDict, PdfFont? pdfFont, IPdfObjectResolver resolver)
    {
        if (pdfFont is null
            || ResolveFontDescriptor(fontDict, null, resolver) is not PdfDictionary descriptor
            || !descriptor.TryGetValue(PdfName.Intern("FontFile"), out PdfPrimitive? entry)
            || resolver.Resolve(entry) is not PdfStream program)
        {
            return null;
        }

        try
        {
            if (Type1FontRenderer.Create(StreamDecoder.Decode(program), fontDict, resolver) is not Type1FontRenderer font)
            {
                return null;
            }

            Type1Converter glyphs = new Type1Converter(font);
            Dictionary<int, int> characterToGlyph = new Dictionary<int, int>();
            for (int code = 0; code < 256; code++)
            {
                int character = SingleCodePoint(pdfFont.DecodeCode(code));
                if (character >= 0x20 && !SvgWriter.IsForbidden(character) && glyphs.GlyphByCode.TryGetValue(code, out int glyph) && glyph > 0)
                {
                    characterToGlyph.TryAdd(character, glyph);
                }
            }

            return glyphs.GlyphByCode.Count > 0 ? (glyphs, characterToGlyph) : null;
        }
        catch (Exception ex) when (!Chuvadi.Pdf.Primitives.PdfWorkScope.IsAbort(ex))
        {
            // A program that cannot be read is left to the fallback font.
            return null;
        }
    }

    // TrueType (0x00010000, 'true') or OpenType ('OTTO') font data.
    private static bool IsSfnt(byte[] data)
    {
        if (data.Length < 12)
        {
            return false;
        }

        uint v = ((uint)data[0] << 24) | ((uint)data[1] << 16) | ((uint)data[2] << 8) | data[3];
        return v is 0x00010000u or 0x4F54544Fu or 0x74727565u;
    }

    // ── Resolution helpers ───────────────────────────────────────────────

    /// <summary>
    /// Returns the descendant CIDFont dictionary for a Type0 font, or
    /// <c>null</c> for simple fonts and malformed dictionaries.
    /// </summary>
    private static PdfDictionary? ResolveDescendant(
        PdfDictionary fontDict, IPdfObjectResolver resolver)
    {
        if (!fontDict.TryGetValue(PdfName.Intern("Subtype"), out PdfPrimitive? sub)
            || sub is not PdfName subName
            || subName.Value != "Type0")
        {
            return null;
        }

        if (!fontDict.TryGetValue(PdfName.Intern("DescendantFonts"), out PdfPrimitive? descVal))
        {
            return null;
        }

        if (resolver.Resolve(descVal) is not PdfArray descArr || descArr.Count == 0)
        {
            return null;
        }

        return resolver.Resolve(descArr[0]) as PdfDictionary;
    }

    /// <summary>
    /// Resolves a font dictionary's FontDescriptor. For Type0 (composite)
    /// fonts the descriptor lives on the descendant font passed in
    /// <paramref name="descendant"/>; for simple fonts it is direct on
    /// <paramref name="fontDict"/>.
    /// </summary>
    private static PdfDictionary? ResolveFontDescriptor(
        PdfDictionary fontDict, PdfDictionary? descendant, IPdfObjectResolver resolver)
    {
        if (descendant is not null
            && descendant.TryGetValue(PdfName.Intern("FontDescriptor"), out PdfPrimitive? dV))
        {
            return resolver.Resolve(dV) as PdfDictionary;
        }
        if (fontDict.TryGetValue(PdfName.Intern("FontDescriptor"), out PdfPrimitive? fdVal))
        {
            return resolver.Resolve(fdVal) as PdfDictionary;
        }
        return null;
    }

    // ── CIDToGIDMap ──────────────────────────────────────────────────────

    /// <summary>
    /// Reads the descendant font's <c>/CIDToGIDMap</c> entry. Returns
    /// <c>null</c> when the map is identity (the value is the name
    /// <c>/Identity</c>, or the entry is absent), in which case callers
    /// should treat CID equal to GID. Returns a dictionary when the entry
    /// is a stream containing an explicit map.
    /// </summary>
    /// <remarks>
    /// Per PDF 32000-1 §9.7.4.2 the CIDToGIDMap stream contains two bytes
    /// per CID, big-endian, giving the GID at that CID position. CIDs not
    /// covered by the stream length default to GID 0. Stream decoding
    /// failure is treated as identity to preserve renderability.
    /// </remarks>
    private static IReadOnlyDictionary<int, int>? ParseCidToGidMap(
        PdfDictionary descendant, IPdfObjectResolver resolver)
    {
        if (!descendant.TryGetValue(PdfName.Intern("CIDToGIDMap"), out PdfPrimitive? mapEntry))
        {
            // Per spec, default is /Identity when absent.
            return null;
        }

        PdfPrimitive resolved = resolver.Resolve(mapEntry);

        if (resolved is PdfName nm && nm.Value == "Identity")
        {
            return null;
        }

        if (resolved is not PdfStream mapStream)
        {
            // Unknown shape — fall back to identity rather than throwing.
            return null;
        }

        byte[] bytes;
        try { bytes = StreamDecoder.Decode(mapStream); }
        catch (Exception abortCheck) when (!Chuvadi.Pdf.Primitives.PdfWorkScope.IsAbort(abortCheck)) { return null; }

        if (bytes.Length < 2) { return null; }

        Dictionary<int, int> result = new(bytes.Length / 2);
        for (int cid = 0; cid * 2 + 1 < bytes.Length; cid++)
        {
            int gid = (bytes[cid * 2] << 8) | bytes[cid * 2 + 1];
            if (gid != 0)
            {
                result[cid] = gid;
            }
        }

        return result;
    }

    // ── Unicode → GID derivation ─────────────────────────────────────────

    /// <summary>
    /// Builds a Unicode-code-point-to-glyph-index map suitable for
    /// <see cref="TrueTypeFontPatch.WithAugmentedCmap"/>.
    /// </summary>
    /// <param name="toUnicode">
    /// Source-code (CID) to Unicode-string mapping from the font's ToUnicode CMap.
    /// </param>
    /// <param name="cidToGid">
    /// CID-to-GID mapping from the descendant font's CIDToGIDMap. Pass
    /// <c>null</c> for identity (CID = GID).
    /// </param>
    /// <remarks>
    /// For each <c>(cid, unicodeString)</c> entry, the GID is resolved
    /// from <paramref name="cidToGid"/> (or treated as equal to the CID
    /// when null). Then the unicode string's first code point is used as
    /// the map key. Ligature-style ToUnicode entries (multi-code-point
    /// strings) contribute their first code point only, so a ligature
    /// glyph remains reachable at the first character's code point and
    /// will render as an approximation rather than a system-font fallback.
    /// </remarks>
    private static Dictionary<int, int> BuildUnicodeToGid(
        IReadOnlyDictionary<int, string> toUnicode,
        IReadOnlyDictionary<int, int>? cidToGid)
    {
        Dictionary<int, int> result = new(toUnicode.Count);

        foreach (KeyValuePair<int, string> kv in toUnicode)
        {
            int cid = kv.Key;
            string str = kv.Value;
            if (str.Length == 0) { continue; }

            // Take the first complete code point. Handles UTF-16 surrogate
            // pairs so non-BMP destinations (very rare in PDFs but legal)
            // are addressed correctly.
            int codePoint;
            if (char.IsHighSurrogate(str[0]) && str.Length >= 2 && char.IsLowSurrogate(str[1]))
            {
                codePoint = char.ConvertToUtf32(str, 0);
            }
            else
            {
                codePoint = str[0];
            }

            // Skip control characters: the browser would not request them
            // via the cmap path anyway, and they pollute the cmap table.
            if (codePoint < 0x20) { continue; }

            int gid;
            if (cidToGid is null)
            {
                gid = cid;
            }
            else if (!cidToGid.TryGetValue(cid, out gid))
            {
                continue;
            }

            if (gid <= 0 || gid > 0xFFFF) { continue; }

            // First-writer wins. ToUnicode iteration order in a Dictionary
            // is implementation-defined, but the only way to get duplicate
            // codePoint keys is for the source font to map multiple CIDs
            // to the same Unicode (rare but possible — e.g. presentation
            // forms of the same letter). The browser only needs ONE
            // reachable glyph at the codepoint for rendering to succeed.
            result.TryAdd(codePoint, gid);
        }

        return result;
    }

    // ── CFF → OpenType wrapping (v2.1.6) ──────────────────────────────────

    /// <summary>
    /// Wraps a bare CFF font program (<paramref name="cffBytes"/>) in an
    /// OpenType (OTTO) envelope with a synthesised cmap. Returns the wrapped
    /// bytes, or <c>null</c> when the CFF cannot be parsed, no usable
    /// Unicode→glyph mapping can be built, or the OTTO assembly throws
    /// (in which case the caller emits the original bytes, matching
    /// pre-v2.1.6 behaviour).
    /// </summary>
    /// <param name="fontDict">The font dictionary (for a simple font's /Encoding /Differences).</param>
    /// <param name="baseFont">The font's name without its subset prefix (for its style).</param>
    /// <param name="cffBytes">The decoded CFF program.</param>
    /// <param name="subtype">The /FontFile3 subtype (Type1C or CIDFontType0C).</param>
    /// <param name="descriptor">The resolved FontDescriptor (for style flags).</param>
    /// <param name="descendant">The descendant CIDFont dictionary, or null for simple fonts.</param>
    /// <param name="pdfFont">The PdfFont, used for the CID font's ToUnicode map.</param>
    /// <param name="resolver">Resolver for indirect object references.</param>
    private static byte[]? TryWrapCff(
        PdfDictionary? fontDict,
        string baseFont,
        byte[] cffBytes,
        string subtype,
        PdfDictionary descriptor,
        PdfDictionary? descendant,
        PdfFont? pdfFont,
        IPdfObjectResolver resolver)
    {
        CffLoader loader;
        try
        {
            loader = new CffLoader(cffBytes);
        }
        catch (FontRenderingException)
        {
            return null;
        }

        Dictionary<int, int> unicodeToGid;
        if (subtype == "CIDFontType0C")
        {
            // CID-keyed: ToUnicode (code→Unicode) composed with the charset's
            // CID→GID. For CIDFontType0C the charset's CID→GID is authoritative;
            // we fall back to the descendant's explicit /CIDToGIDMap only when
            // the charset yielded nothing AND a descendant is present.
            if (pdfFont?.ToUnicodeMap is not { Count: > 0 } toUnicode)
            {
                return null;
            }

            IReadOnlyDictionary<int, int>? cidToGid;
            if (loader.CidToGid.Count > 0)
            {
                cidToGid = loader.CidToGid;
            }
            else if (descendant is not null)
            {
                // Guarded: ParseCidToGidMap requires a non-null descendant.
                cidToGid = ParseCidToGidMap(descendant, resolver);
            }
            else
            {
                // No charset, no descendant — let BuildUnicodeToGid use
                // identity (cidToGid == null → gid = cid).
                cidToGid = null;
            }

            unicodeToGid = BuildUnicodeToGid(toUnicode, cidToGid);
        }
        else
        {
            // Simple CFF (Type1C): the charset maps glyph name → GID, and the
            // Adobe Glyph List resolves glyph name → Unicode. Compose them.
            unicodeToGid = BuildUnicodeToGidFromNames(loader.GlyphNameToGid);

            // Glyph names outside the Adobe Glyph List (TeX math fonts, for
            // example) give no Unicode; the characters the text actually
            // uses are added from the font's codes (3.30).
            if (pdfFont is not null && fontDict is not null)
            {
                AddDifferencesMappings(unicodeToGid, fontDict, resolver, loader, pdfFont);
            }
        }

        if (unicodeToGid.Count == 0)
        {
            return null;
        }

        FontStyle style = TextStyle(baseFont, descriptor, resolver);

        // The PostScript name passed to OpenTypeFontBuilder is for the OTTO
        // /name table; it is sanitised by the builder. We pass the FontName
        // from the descriptor when present, otherwise an empty placeholder.
        string psName = ResolveFontName(descriptor);

        try
        {
            return OpenTypeFontBuilder.Build(
                cffBytes, loader, unicodeToGid, psName, style.IsBold, style.IsItalic);
        }
        catch (FontRenderingException)
        {
            return null;
        }
    }

    /// <summary>
    /// Builds a Unicode→GID map for a simple CFF by resolving each charset
    /// glyph name to a Unicode scalar via the Adobe Glyph List and pairing it
    /// with the name's glyph index. Names that decompose to multiple
    /// scalars (e.g. the <c>ffi</c> ligature) yield <c>null</c> from
    /// <see cref="GlyphNameToUnicode.ResolveSingle"/> and are skipped —
    /// they are unreachable via a single-char cmap entry by design.
    /// </summary>
    private static Dictionary<int, int> BuildUnicodeToGidFromNames(
        IReadOnlyDictionary<string, int> glyphNameToGid)
    {
        Dictionary<int, int> result = new(glyphNameToGid.Count);

        foreach (KeyValuePair<string, int> kv in glyphNameToGid)
        {
            int gid = kv.Value;
            if (gid <= 0 || gid > 0xFFFF) { continue; }

            int? codePoint = GlyphNameToUnicode.ResolveSingle(kv.Key);
            if (codePoint is null) { continue; }
            if (codePoint.Value < 0x20) { continue; }

            result.TryAdd(codePoint.Value, gid);
        }

        return result;
    }

    // For each single-byte code of a simple font: the character the text
    // shows for it (the PDF's encoding or ToUnicode) mapped to the glyph the
    // raster renderer draws for that code. Characters already mapped are kept.
    private static void AddCodeMappings(Dictionary<int, int> unicodeToGid, byte[] program, PdfFont pdfFont, bool symbolic)
    {
        FontRenderer renderer;
        try
        {
            renderer = new FontRenderer(program);
        }
        catch (Exception ex) when (!Chuvadi.Pdf.Primitives.PdfWorkScope.IsAbort(ex))
        {
            return;
        }

        for (int code = 0; code < 256; code++)
        {
            int cp = SingleCodePoint(pdfFont.DecodeCode(code));
            if (cp < 0x20 || unicodeToGid.ContainsKey(cp))
            {
                continue;
            }

            int gid = 0;
            if (!symbolic)
            {
                gid = renderer.GetGlyphIndexUnicode(cp);
            }

            if (gid == 0)
            {
                gid = renderer.GetGlyphIndexForCode(code, symbolic);
            }

            if (gid == 0 && symbolic)
            {
                gid = renderer.GetGlyphIndexUnicode(cp);
            }

            if (gid > 0 && gid <= 0xFFFF)
            {
                unicodeToGid[cp] = gid;
            }
        }
    }

    // 3.34.0 (#36): for a font whose ToUnicode contradicts its encoding on a
    // code it uses (FirstChar to LastChar, a non-zero width), and where the
    // browser, looking that code's SVG character up in the font's own cmap,
    // would reach another glyph than the raster renderer draws for the code
    // (EmbeddedGlyphs: the encoding's character first): a Unicode cmap mapping
    // the character of each code the font uses to the raster glyph, the rest
    // of the font's own Unicode mappings kept. Null when no such code exists,
    // and the font is embedded unchanged. The browser uses a Unicode subtable
    // when there is one, otherwise a (3,0) symbol subtable at U+F000 plus the
    // character.
    private static Dictionary<int, int>? RasterCmapIfBrowserDiffers(
        byte[] program, PdfFont pdfFont, bool symbolic, PdfDictionary fontDict, IPdfObjectResolver resolver)
    {
        FontRenderer renderer;
        try
        {
            renderer = new FontRenderer(program);
        }
        catch (Exception ex) when (!Chuvadi.Pdf.Primitives.PdfWorkScope.IsAbort(ex))
        {
            return null;
        }

        Func<int, int> browser = BrowserLookup(program, renderer);

        int first = resolver.Resolve(fontDict.TryGetValue(PdfName.Intern("FirstChar"), out PdfPrimitive? fc) ? fc : PdfNull.Value) is PdfInteger fi ? fi.Value : 0;
        PdfPrimitive widthsValue = resolver.Resolve(fontDict.TryGetValue(PdfName.Intern("Widths"), out PdfPrimitive? w) ? w : PdfNull.Value);
        bool Used(int code)
        {
            if (widthsValue is not PdfArray widths)
            {
                return true;
            }

            int at = code - first;
            return at >= 0 && at < widths.Count && resolver.Resolve(widths[at]) is not PdfInteger { Value: 0 };
        }

        Dictionary<int, int> map = new Dictionary<int, int>();
        bool differs = false;
        for (int code = 0; code < 256; code++)
        {
            int cp = SingleCodePoint(pdfFont.DecodeCode(code));
            if (cp < 0x20 || !Used(code) || map.ContainsKey(cp))
            {
                continue;
            }

            int gid = EmbeddedGlyphs.ForSimpleCode(renderer, pdfFont, code, symbolic);
            if (gid <= 0 || gid > 0xFFFF)
            {
                continue;
            }

            map[cp] = gid;
            char byEncoding = pdfFont.GetEncodingCharacter(code);
            differs |= byEncoding != '\0' && byEncoding != cp && browser(cp) != gid;
        }

        if (!differs)
        {
            return null;
        }

        // Keep the font's own mappings for the other characters of the text
        // (ligature decodes and anything else it maps).
        for (int cp = 0x20; cp <= 0xFFFF; cp++)
        {
            if (!map.ContainsKey(cp) && !char.IsSurrogate((char)cp))
            {
                int gid = browser(cp);
                if (gid > 0)
                {
                    map[cp] = gid;
                }
            }
        }

        return map;
    }

    // Whether the font's cmap has a Unicode subtable (platform 0, or 3 with
    // encoding 1 or 10), or with `unicode` false a (3,0) symbol subtable.
    private static bool HasCmapSubtable(byte[] data, bool unicode)
    {
        if (!IsSfnt(data))
        {
            return false;
        }

        int numTables = (data[4] << 8) | data[5];
        for (int i = 0; i < numTables; i++)
        {
            int entry = 12 + (i * 16);
            if (entry + 16 > data.Length)
            {
                return false;
            }

            if (data[entry] == 'c' && data[entry + 1] == 'm' && data[entry + 2] == 'a' && data[entry + 3] == 'p')
            {
                long offset = ((long)data[entry + 8] << 24) | ((long)data[entry + 9] << 16) | ((long)data[entry + 10] << 8) | data[entry + 11];
                if (offset + 4 > data.Length)
                {
                    return false;
                }

                int count = (data[offset + 2] << 8) | data[offset + 3];
                for (int k = 0; k < count; k++)
                {
                    long record = offset + 4 + (k * 8);
                    if (record + 4 > data.Length)
                    {
                        return false;
                    }

                    int platform = (data[record] << 8) | data[record + 1];
                    int encoding = (data[record + 2] << 8) | data[record + 3];
                    bool isUnicode = platform == 0 || (platform == 3 && (encoding == 1 || encoding == 10));
                    bool isSymbol = platform == 3 && encoding == 0;
                    if (unicode ? isUnicode : isSymbol)
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        return false;
    }

    // For a simple CFF font: each code the /Encoding /Differences array
    // names, mapped from the character the text shows for that code to the
    // glyph of that name.
    private static void AddDifferencesMappings(
        Dictionary<int, int> unicodeToGid, PdfDictionary fontDict, IPdfObjectResolver resolver, CffLoader loader, PdfFont pdfFont)
    {
        if (!fontDict.TryGetValue(PdfName.Intern("Encoding"), out PdfPrimitive? encoding)
            || resolver.Resolve(encoding) is not PdfDictionary encodingDict
            || !encodingDict.TryGetValue(PdfName.Intern("Differences"), out PdfPrimitive? differences)
            || resolver.Resolve(differences) is not PdfArray array)
        {
            return;
        }

        int code = 0;
        for (int i = 0; i < array.Count; i++)
        {
            PdfPrimitive item = resolver.Resolve(array[i]);
            if (item is PdfInteger start)
            {
                code = start.Value;
                continue;
            }

            if (item is not PdfName name)
            {
                continue;
            }

            if (code >= 0 && code < 256
                && loader.GlyphNameToGid.TryGetValue(name.Value, out int gid) && gid > 0 && gid <= 0xFFFF)
            {
                int cp = SingleCodePoint(pdfFont.DecodeCode(code));
                if (cp >= 0x20)
                {
                    unicodeToGid.TryAdd(cp, gid);
                }
            }

            code++;
        }
    }

    // The one code point a decoded string holds: a BMP character or, since
    // 3.31 (D-169), a surrogate pair (the cmap builder writes format 12 for
    // these). -1 for an empty string, a lone surrogate or several characters.
    private static int SingleCodePoint(string text) =>
        text.Length == 1 && !char.IsSurrogate(text[0]) ? text[0]
        : text.Length == 2 && char.IsSurrogatePair(text[0], text[1]) ? char.ConvertToUtf32(text[0], text[1])
        : -1;

    // The descriptor's /Flags symbolic bit (bit 3).
    private static bool IsSymbolic(PdfDictionary descriptor) =>
        descriptor.TryGetValue(PdfName.Intern("Flags"), out PdfPrimitive? flags)
        && flags is PdfInteger value
        && (value.Value & 4) != 0;

    // True when the font's cmap has a Windows (platform 3) or Unicode
    // (platform 0) subtable, which browsers use; false when it has only
    // Macintosh subtables or no cmap.
    private static bool HasWindowsOrUnicodeCmap(byte[] data)
    {
        if (!IsSfnt(data))
        {
            return true;
        }

        int numTables = (data[4] << 8) | data[5];
        for (int i = 0; i < numTables; i++)
        {
            int entry = 12 + (i * 16);
            if (entry + 16 > data.Length)
            {
                return true;
            }

            if (data[entry] == 'c' && data[entry + 1] == 'm' && data[entry + 2] == 'a' && data[entry + 3] == 'p')
            {
                long offset = ((long)data[entry + 8] << 24) | ((long)data[entry + 9] << 16) | ((long)data[entry + 10] << 8) | data[entry + 11];
                if (offset + 4 > data.Length)
                {
                    return true;
                }

                int count = (data[offset + 2] << 8) | data[offset + 3];
                for (int k = 0; k < count; k++)
                {
                    long record = offset + 4 + (k * 8);
                    if (record + 2 > data.Length)
                    {
                        return true;
                    }

                    int platform = (data[record] << 8) | data[record + 1];
                    if (platform == 0 || platform == 3)
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        // No cmap at all: browsers need one.
        return false;
    }

    // The style the text elements are given, as the display list decides it. A bold
    // font has to say that it is bold, or the browser makes it bolder still.
    private static FontStyle TextStyle(string baseFont, PdfDictionary descriptor, IPdfObjectResolver resolver)
    {
        double? Number(string key) => descriptor.TryGetValue(PdfName.Intern(key), out PdfPrimitive? value)
            ? resolver.Resolve(value) switch
            {
                PdfInteger i => i.Value,
                PdfReal real => real.Value,
                _ => null,
            }
            : null;

        return FontStyleClassifier.Classify(baseFont, (int?)Number("Flags"), Number("ItalicAngle"), (int?)Number("StemV"));
    }

    /// <summary>
    /// Reads the FontName from a FontDescriptor for use as the OTTO name-table
    /// PostScript name. Returns an empty string when absent; the builder
    /// sanitises and defaults the value.
    /// </summary>
    private static string ResolveFontName(PdfDictionary descriptor)
    {
        if (descriptor.TryGetValue(PdfName.Intern("FontName"), out PdfPrimitive? fn)
            && fn is PdfName name)
        {
            return name.Value;
        }
        return string.Empty;
    }

    // ── Misc ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Replaces every character of <paramref name="name"/> that is not a
    /// letter or digit with an underscore, so the result is safe to embed
    /// in a CSS identifier.
    /// </summary>
    private static string SanitizeFontName(string name)
    {
        StringBuilder sb = new(name.Length);
        foreach (char ch in name)
        {
            sb.Append(char.IsLetterOrDigit(ch) ? ch : '_');
        }
        return sb.ToString();
    }
}
