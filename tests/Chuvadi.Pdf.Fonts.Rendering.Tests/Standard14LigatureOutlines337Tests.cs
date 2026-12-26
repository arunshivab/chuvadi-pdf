// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 Annex D (StandardEncoding 0xAE=fi, 0xAF=fl;
//        MacRomanEncoding 0xDE/0xDF); Adobe Glyph List (fi=U+FB01, fl=U+FB02).
// PHASE: 3.37.0 — D-450 #63. The Standard 14 outline bundle was keyed by Unicode
//        scalar but only carried 0x20..0xFF, so the f-ligatures (U+FB01 "fi",
//        U+FB02 "fl") decoded from a ligature code resolved to an empty path and
//        drew blank. build_standard14_bundle.py now also bundles U+FB00..U+FB04
//        when the substitute font carries them (Liberation has fi and fl).

using FluentAssertions;
using Xunit;
using GraphicsPath = Chuvadi.Pdf.Graphics.Path;

namespace Chuvadi.Pdf.Fonts.Rendering.Tests;

public sealed class Standard14LigatureOutlines337Tests
{
    private const char Fi = 'ﬁ';
    private const char Fl = 'ﬂ';

    [Theory]
    [InlineData("Helvetica")]
    [InlineData("Helvetica-Bold")]
    [InlineData("Helvetica-Oblique")]
    [InlineData("Helvetica-BoldOblique")]
    [InlineData("Times-Roman")]
    [InlineData("Times-Bold")]
    [InlineData("Times-Italic")]
    [InlineData("Times-BoldItalic")]
    [InlineData("Courier")]
    [InlineData("Courier-Bold")]
    [InlineData("Courier-Oblique")]
    [InlineData("Courier-BoldOblique")]
    public void FiAndFl_HaveOutlines_InEveryTextFont(string fontName)
    {
        if (!Standard14Outlines.BundleAvailable)
        {
            return;  // Outline bundle not built in this environment — skip.
        }

        GraphicsPath fi = Standard14Outlines.GetGlyphPath(fontName, Fi);
        GraphicsPath fl = Standard14Outlines.GetGlyphPath(fontName, Fl);

        fi.IsEmpty.Should().BeFalse($"the fi ligature (U+FB01) must have an outline in {fontName}");
        fl.IsEmpty.Should().BeFalse($"the fl ligature (U+FB02) must have an outline in {fontName}");
    }

    [Fact]
    public void FiLigature_DiffersFromPlainF()
    {
        if (!Standard14Outlines.BundleAvailable)
        {
            return;
        }

        GraphicsPath plainF = Standard14Outlines.GetGlyphPath("Helvetica", 'f');
        GraphicsPath fi = Standard14Outlines.GetGlyphPath("Helvetica", Fi);

        plainF.IsEmpty.Should().BeFalse("'f' is a control glyph that was always present");
        fi.IsEmpty.Should().BeFalse("the fi ligature must now be present");

        // The ligature is a distinct glyph (f + dotless i), not a re-skinned 'f':
        // it carries more contour segments than a lone 'f'.
        fi.Count.Should().BeGreaterThan(
            plainF.Count,
            "the fi ligature combines two letterforms and so has more path segments than 'f' alone");
    }

    [Fact]
    public void SymbolFonts_DoNotCarryLatinLigatures()
    {
        if (!Standard14Outlines.BundleAvailable)
        {
            return;
        }

        // Symbol and ZapfDingbats have no Latin f-ligatures; the extra-codepoint
        // pass must not have fabricated one for them.
        Standard14Outlines.GetGlyphPath("Symbol", Fi).IsEmpty.Should().BeTrue();
        Standard14Outlines.GetGlyphPath("ZapfDingbats", Fl).IsEmpty.Should().BeTrue();
    }
}
