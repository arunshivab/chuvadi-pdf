// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.37.0 — #69 cp1. A caller-supplied fallback face: when a PDF uses a
//        non-embedded font that yields no glyph for a code point (e.g. a CJK Type 0
//        font relying on a predefined CMap, with no CJK glyph source in the
//        library), the renderer draws the glyph from this face instead of nothing.
//        The face is untrusted input — it is parsed through the same TrueType/CFF
//        loaders (and their limits) as embedded fonts, and any glyph that cannot be
//        produced yields an empty path (.notdef) rather than failing the page.

using System;
using System.IO;
using Path = Chuvadi.Pdf.Graphics.Path;

namespace Chuvadi.Pdf.Fonts.Rendering;

/// <summary>
/// A caller-supplied fallback face, consulted for code points the resolved PDF
/// font has no glyph for (3.37.0, #69). Opt-in: with no fallback face the renderer
/// behaves as before (the missing glyph draws nothing). Build one with
/// <see cref="FromBytes"/> or <see cref="FromStream"/> and set it on the render
/// options; a caller reading a font file from disk does so itself (viewing
/// assemblies never touch disk) and passes the bytes or stream. The library
/// bundles no CJK face of its own.
/// </summary>
public sealed class FallbackFont
{
    private readonly FontFace _face;
    private readonly FontRenderer _renderer;

    private FallbackFont(FontFace face, FontRenderer renderer)
    {
        _face = face;
        _renderer = renderer;
    }

    /// <summary>
    /// Loads a fallback face from TrueType/OpenType font bytes. The bytes are
    /// parsed through the standard font loaders and their limits; a malformed face
    /// throws, exactly as an embedded font would.
    /// </summary>
    /// <param name="fontData">The TrueType/OpenType font data.</param>
    /// <returns>The fallback face.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="fontData"/> is null.</exception>
    public static FallbackFont FromBytes(byte[] fontData)
    {
        ArgumentNullException.ThrowIfNull(fontData);
        FontFace face = FontFace.Load(fontData);
        FontRenderer renderer = new FontRenderer(fontData);
        return new FallbackFont(face, renderer);
    }

    /// <summary>Loads a fallback face from a stream of font bytes.</summary>
    /// <param name="stream">The stream to read the font from.</param>
    /// <returns>The fallback face.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="stream"/> is null.</exception>
    public static FallbackFont FromStream(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using MemoryStream buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return FromBytes(buffer.ToArray());
    }

    /// <summary>True when the face has a glyph for <paramref name="codePoint"/>.</summary>
    /// <param name="codePoint">The Unicode code point.</param>
    /// <returns>Whether a glyph other than .notdef is present.</returns>
    public bool HasGlyph(int codePoint)
    {
        try
        {
            return _face.GetGlyphIndex(codePoint) != 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Returns the glyph outline for <paramref name="codePoint"/> scaled to
    /// <paramref name="pointSize"/> points (glyph space, Y up), or an empty path
    /// when the face has no glyph for it or the outline cannot be produced.
    /// </summary>
    /// <param name="codePoint">The Unicode code point.</param>
    /// <param name="pointSize">The font size in points.</param>
    /// <returns>The scaled glyph outline, or an empty path.</returns>
    public Path GetGlyphPath(int codePoint, double pointSize)
    {
        if (pointSize <= 0)
        {
            return new Path();
        }

        try
        {
            int gid = _face.GetGlyphIndex(codePoint);
            if (gid == 0)
            {
                return new Path();
            }

            GlyphOutline outline = _renderer.GetGlyphOutline(gid);
            return outline.IsEmpty ? new Path() : outline.Scale(pointSize).Outline;
        }
        catch (Exception)
        {
            return new Path();
        }
    }
}
