// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// D-490 SVG-path regressions.
//   H-8:  text drawn with glyphs that map to no Unicode is still inked (as the
//         replacement character U+FFFD), not silently dropped.
//   H-10: a form XObject whose content stream cannot be decoded is reported on
//         the SVG/text path, as the raster path already did.

using System.Collections.Generic;
using IoPath = System.IO.Path;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Primitives;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Svg.Tests;

public sealed class D490SvgTests
{
    private static readonly string FixtureDir = IoPath.Combine(System.AppContext.BaseDirectory, "fixtures");

    [Fact]
    public void UnmappedGlyphs_AreDrawnAsOutlines_NotReplacementCharacters()
    {
        // text_type0_cidtt_notounicode is a Type0 CID TrueType font with no
        // ToUnicode, so its glyphs carry no Unicode. H-8/N-3 (D-495): such glyphs
        // are now drawn by their OUTLINE (<path>) from the embedded font program,
        // as the raster sink does — NOT as the U+FFFD replacement character, which
        // the D-490 build drew (locking the wrong, lost text in). A Playwright
        // render of this output places the ten glyph outlines at the same pixel
        // box Poppler draws the text (verified during development).
        using PdfDocument doc = PdfDocument.Open(IoPath.Combine(FixtureDir, "text_type0_cidtt_notounicode.pdf"));

        string svg = new SvgRenderer().RenderPage(doc, 0);

        svg.Should().NotContain("�",
            "unmapped glyphs must not be drawn as the replacement character (N-3)");
        svg.Should().Contain("<path",
            "unmapped glyphs must be drawn as outline <path>s from the embedded font (N-3)");
    }

    [Fact]
    public void FormWithUndecodableStream_IsReported()
    {
        // dmg_form_truncated_flate has a form XObject whose Flate stream is
        // truncated and cannot be decoded. Before H-10 the SVG/text sink dropped
        // it silently; it now reports it once (the raster sink already did).
        List<PdfWarning> warnings = new List<PdfWarning>();
        using PdfDocument doc = PdfDocument.Open(
            IoPath.Combine(FixtureDir, "dmg_form_truncated_flate.pdf"),
            new PdfOpenOptions { OnWarning = warnings.Add });

        string svg = new SvgRenderer().RenderPage(doc, 0);

        svg.Should().Contain("<svg");
        warnings.Should().Contain(
            w => w.Kind == PdfWarningKind.StreamDamaged && w.Subject == "form XObject",
            "an undecodable form stream must be reported on the SVG path (H-10)");
    }

    [Fact]
    public void FormNestedPastTheLimit_IsReportedOnTheSvgPath()
    {
        // H-9 (D-495): deep_forms_40 nests forms 40 levels deep; the display-list
        // builder's limit is 32. Before, only the raster sink warned — SVG dropped
        // the over-deep form silently. It now reports it, like the raster sink.
        List<PdfWarning> warnings = new List<PdfWarning>();
        using PdfDocument doc = PdfDocument.Open(
            IoPath.Combine(FixtureDir, "deep_forms_40.pdf"),
            new PdfOpenOptions { OnWarning = warnings.Add });

        new SvgRenderer().RenderPage(doc, 0);

        warnings.Should().Contain(
            w => w.Kind == PdfWarningKind.ContentOperatorSkipped
                 && w.Subject == "form XObject"
                 && w.Reason.Contains("nested deeper than"),
            "a form nested past the limit must be reported on the SVG path, not dropped silently (H-9)");
    }
}
