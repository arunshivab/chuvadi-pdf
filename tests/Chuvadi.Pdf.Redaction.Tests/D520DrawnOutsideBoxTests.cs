// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// D-520 D-1: the D-516 N-1 pass (DropUndrawnDrawables) must never delete a form
// that is DRAWN outside the redaction box. Its first cut decided "drawn" with a
// scan that saw only three scopes (streams with their own /Resources, dicts with
// /Type /Page, Type 3 fonts with their own /Resources); a form painted through
// any other valid scope counted as undrawn and was deleted — silently removing
// visible content nobody asked to redact (Arun's never-alter rule). The fix
// narrows the pass to the forms the over-deep blank path actually spared this
// run (run.OverDeepSparedChildren), so a form drawn through any other scope, or
// merely unused on a page nobody redacted, is categorically never a candidate.
//
// Each probe draws a blue block OUTSIDE the box through a scope the old scan
// missed; the block's draw op must survive redaction. Proven to FAIL on d518
// (the block is deleted) and pass with the fix. R7 (drawn on another page) is a
// non-regression control that must survive on both.

using System.IO;
using IoPath = System.IO.Path;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Graphics;
using Chuvadi.Pdf.TestSupport;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Redaction.Tests;

public sealed class D520DrawnOutsideBoxTests
{
    private static readonly string FixtureDir = IoPath.Combine(System.AppContext.BaseDirectory, "Fixtures", "D520");

    private static readonly RectangleF Box = new RectangleF(40, 40, 120, 120);

    private static byte[] Original(string fixture) => File.ReadAllBytes(IoPath.Combine(FixtureDir, fixture));

    private static byte[] RectRedactPage0(string fixture)
    {
        using PdfDocument doc = PdfDocument.Open(IoPath.Combine(FixtureDir, fixture));
        using MemoryStream ms = new MemoryStream();
        Redactor.Apply(ms, doc, new RedactionOptions { Rectangles = { new RedactionRect(0, Box) } });
        return ms.ToArray();
    }

    // Each case: the fixture, and the distinctive draw op of its off-box block.
    [Theory]
    [InlineData("R1_type3_glyph_uses_page_resources.pdf", "50 50 120 60 re")]
    [InlineData("R2_page_without_type.pdf", "300 300 120 60 re")]
    [InlineData("R5_annot_ap_without_resources.pdf", "300 300 120 60 re")]
    [InlineData("R6_page2_unused_form.pdf", "300 300 120 60 re")]
    [InlineData("R7_drawn_on_page2_listed_page1.pdf", "300 300 120 60 re")]
    public void FormDrawnOutsideTheBox_SurvivesRedaction(string fixture, string blockOp)
    {
        // Positive control: the off-box block is in the input.
        PdfFileOracle.Read(Original(fixture)).Contains(blockOp).Should().BeTrue(
            "positive control: the off-box block must be present before redaction");

        byte[] redacted = RectRedactPage0(fixture);

        // The block is drawn outside the redaction box, so it must survive. On
        // d518 the over-broad undrawn-sweep deletes it (the scan misses the
        // scope that draws it); the narrowed pass leaves it alone.
        PdfFileOracle.Read(redacted).Contains(blockOp).Should().BeTrue(
            "a form drawn outside the box must never be removed by redaction (D-520 D-1)");
    }
}
