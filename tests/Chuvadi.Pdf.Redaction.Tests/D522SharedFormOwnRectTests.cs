// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// D-522 P-1: copy-on-write must decide per form, not per page. In d520, any page
// that had ANY redaction rectangle of its own was treated as "redacted" and
// excluded from the restore, so a page that draws a shared form AND has an
// unrelated rectangle elsewhere lost the form's content — outside the area it
// asked to redact — with no warning (d516 used to warn). That breaks the
// never-alter / no-silent-drop rules.
//
// Probe f (reusing the s6 fixture: one form draws SECRETWORD at the same spot on
// pages 1 and 2): page 1 is redacted over the form, page 2 has a rectangle far
// from the form. Page 1's region must be clean; page 2 must keep the form's
// content (its own rectangle never touched it); nothing is reported, because
// both placements are isolated. The per-page copy-on-write redacts each page's
// copy with only its own rectangles.
//
// Do-nothing proof: with the copy-on-write pass disabled (CHUVADI_DISABLE_N2),
// page 2 is blanked too and the "page 2 keeps its content" assertion fails.

using System.Collections.Generic;
using System.IO;
using IoPath = System.IO.Path;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Graphics;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Redaction.Tests;

public sealed class D522SharedFormOwnRectTests
{
    private static readonly string FixtureDir = IoPath.Combine(System.AppContext.BaseDirectory, "Fixtures", "D516");

    private static readonly RectangleF Box = new RectangleF(40, 40, 120, 120);

    // Far from the form's text at (52, 95): page 2's own rectangle touches nothing on the form.
    private static readonly RectangleF FarRect = new RectangleF(400, 600, 80, 20);

    private static string TextWithin(PdfDocument document, int pageIndex, RectangleF region)
    {
        System.Text.StringBuilder sb = new System.Text.StringBuilder();
        foreach (RedactionSurvivor survivor in RedactionVerifier.ExtractWithin(document, pageIndex, region))
        {
            sb.Append(survivor.Text);
        }

        return sb.ToString();
    }

    [Fact]
    public void SharedForm_SecondPageHasItsOwnUnrelatedRectangle_KeepsTheFormContent()
    {
        using PdfDocument doc = PdfDocument.Open(IoPath.Combine(FixtureDir, "s6_leaf_page2_drawn.pdf"));
        using MemoryStream output = new MemoryStream();

        // Page 0 redacted over the form; page 1 has a rectangle far from the form.
        RedactionReport report = Redactor.ApplyWithReport(output, doc, new RedactionOptions
        {
            Rectangles = new List<RedactionRect>
            {
                new RedactionRect(0, Box),
                new RedactionRect(1, FarRect),
            },
        });

        using PdfDocument outDoc = PdfDocument.Open(new MemoryStream(output.ToArray()));

        // Page 0 (redacted over the form): the region is clean.
        RedactionVerifier.Verify(outDoc, new[] { new RedactionRect(0, Box) }).IsClean.Should().BeTrue(
            "the redacted page's region must carry no surviving text");

        // Page 1's own rectangle is far from the form, so the form's content on
        // page 1 must survive (D-522 P-1); d520 wrongly blanked it.
        TextWithin(outDoc, 1, Box).Should().Contain("SECRETWORD",
            "page 1's own rectangle never touched the shared form, so its content must be kept");

        // Both placements are isolated, so nothing is over-redacted and nothing
        // is reported.
        report.SharedFormsRedactedAcrossPages.Should().BeEmpty(
            "both pages reference the form through their own /XObject entry, so each is isolated");
    }
}
