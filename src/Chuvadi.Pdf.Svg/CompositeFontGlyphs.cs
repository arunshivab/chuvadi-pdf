// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §9.7.4.2 (CIDToGIDMap), §9.10.3 (ToUnicode)
// PHASE: 3.38.0 (D-1050) — which glyphs of a composite font an SVG text element
//        cannot draw.

using System;
using System.Collections.Generic;
using System.Linq;
using Chuvadi.Pdf.Fonts.Rendering;
using Chuvadi.Pdf.Rendering.DisplayList;

namespace Chuvadi.Pdf.Svg;

/// <summary>
/// The glyphs of an embedded font, by CID for a composite (Type 0) font and by code
/// for a simple one. An SVG text element finds glyphs by character, which cannot tell
/// apart two glyphs for one character, nor reach a glyph for several; and browsers
/// rearrange combining marks and vowel signs that the PDF has already placed. Such
/// glyphs are drawn by their outlines.
/// </summary>
internal sealed class CompositeFontGlyphs
{
    private readonly Func<int, GlyphOutline> _outline;
    private readonly IReadOnlyDictionary<int, int>? _glyphByCid;
    private readonly IReadOnlyDictionary<int, int> _glyphByCharacter;
    private readonly Func<int, int>? _ligatureLetters;

    /// <param name="outline">Gives the outline of a glyph id of the font program.</param>
    /// <param name="glyphByCid">The glyph id of each CID; null when they are the same.</param>
    /// <param name="glyphByCharacter">The glyph each character finds in the SVG's font.</param>
    /// <param name="ligatureLetters">
    /// Gives the glyph of a letter in the SVG's font, when a Latin ligature may be shown
    /// as its letters; null when every glyph for several characters is drawn.
    /// </param>
    internal CompositeFontGlyphs(
        Func<int, GlyphOutline> outline,
        IReadOnlyDictionary<int, int>? glyphByCid,
        IReadOnlyDictionary<int, int> glyphByCharacter,
        Func<int, int>? ligatureLetters = null)
    {
        _outline = outline;
        _glyphByCid = glyphByCid;
        _glyphByCharacter = glyphByCharacter;
        _ligatureLetters = ligatureLetters;
    }

    /// <summary>The outline of a CID, or null when it has none.</summary>
    internal GlyphOutline? Outline(int cid)
    {
        if (GlyphOf(cid) is not int gid)
        {
            return null;
        }

        try
        {
            GlyphOutline outline = _outline(gid);
            return outline.IsEmpty ? null : outline;
        }
        catch (Exception ex) when (!Chuvadi.Pdf.Primitives.PdfWorkScope.IsAbort(ex))
        {
            return null;
        }
    }

    /// <summary>Whether a text element would show something else than the glyph.</summary>
    internal bool NeedsOutline(DisplayListGlyph glyph)
    {
        if (IsAddedSpace(glyph))
        {
            return false;
        }

        // Text that SVG cannot carry is left out, and that glyph alone is drawn.
        string text = glyph.Unicode;
        if (text.Length == 0 || SvgWriter.IsForbidden(text[0]) || GlyphOf(glyph.GlyphId) is not int gid)
        {
            return false;
        }

        int character = char.IsHighSurrogate(text[0]) && text.Length > 1 ? char.ConvertToUtf32(text, 0) : text[0];
        bool drawn = text.Length == (character > 0xFFFF ? 2 : 1)
            && _glyphByCharacter.TryGetValue(character, out int reached) && reached == gid
            && !IsMark(text);
        return !drawn && !IsLatinLigature(text) && Outline(glyph.GlyphId) is not null;
    }

    /// <summary>
    /// Whether this is the space the display list adds for a gap: no code of the PDF
    /// draws it, so its glyph number means nothing in the font.
    /// </summary>
    internal static bool IsAddedSpace(DisplayListGlyph glyph) => glyph.CodeLength == 0 && glyph.Unicode == " ";

    // "ffi" and the like, whose letters the text element shows in the same place.
    private bool IsLatinLigature(string text) =>
        _ligatureLetters is Func<int, int> glyphOf && text.Length > 1 && text.All(c => c < 0x0300 && char.IsLetter(c) && glyphOf(c) > 0);

    private int? GlyphOf(int cid) =>
        _glyphByCid is null ? cid : _glyphByCid.TryGetValue(cid, out int gid) ? gid : null;

    private static bool IsMark(string text) => char.GetUnicodeCategory(text, 0)
        is System.Globalization.UnicodeCategory.NonSpacingMark
        or System.Globalization.UnicodeCategory.SpacingCombiningMark
        or System.Globalization.UnicodeCategory.EnclosingMark;
}
