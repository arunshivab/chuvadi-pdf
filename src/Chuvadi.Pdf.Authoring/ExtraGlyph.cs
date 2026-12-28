// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §9.7.4.2 (CIDToGIDMap), §9.10.3 (ToUnicode)
// PHASE: 3.38.0 (D-1050) — codes beyond a font's own glyph ids.

using System.Collections.Generic;

namespace Chuvadi.Pdf.Authoring;

/// <summary>
/// What an extra code of an embedded font draws, and the text it stands for: one
/// glyph again, for text other than its own, or several glyphs that together
/// draw one cluster of characters.
/// </summary>
/// <param name="Parts">The glyphs drawn, with their offsets in font units.</param>
/// <param name="Advance">The advance width in font units.</param>
/// <param name="Text">The text; may be empty.</param>
internal sealed record ExtraGlyph(IReadOnlyList<ExtraGlyphPart> Parts, int Advance, string Text);

/// <summary>One glyph of an <see cref="ExtraGlyph"/>.</summary>
/// <param name="Glyph">The glyph id in the source font.</param>
/// <param name="X">The horizontal offset in font units.</param>
/// <param name="Y">The vertical offset in font units.</param>
internal readonly record struct ExtraGlyphPart(int Glyph, int X, int Y);
