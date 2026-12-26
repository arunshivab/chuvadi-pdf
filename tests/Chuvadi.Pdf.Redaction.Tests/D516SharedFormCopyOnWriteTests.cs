// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// D-516 N-2: a form XObject drawn on more than one page is rewritten in place,
// so redacting one page that draws it also blanks it on pages the user did not
// redact — altering content nobody asked to change. The copy-on-write fix
// (Redactor.RestoreSharedFormsForUnredactedPages) gives each un-redacted page
// that draws a changed form its own reference to an unchanged copy; the
// redacted pages keep pointing at the blanked form, so nothing leaks there.
//
// s6: one form draws SECRETWORD at the same spot on page 1 and page 2; only
// page 1 is redacted. After the fix, page 1's region is clean and page 2 still
// shows the text. s5: the form is drawn only on page 1 and merely listed
// (undrawn) on page 2 — nothing to preserve there, and no leak.
//
// Do-nothing proof: with the copy-on-write pass disabled, page 2 is blanked too
// and the "page 2 preserved" assertion fails. Verified 2026-12-14.

using System.IO;
using IoPath = System.IO.Path;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Graphics;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Redaction.Tests;

public sealed class D516SharedFormCopyOnWriteTests
{
    private static readonly string FixtureDir = IoPath.Combine(System.AppContext.BaseDirectory, "Fixtures", "D516");

    private static readonly RectangleF Box = new RectangleF(40, 40, 120, 120);

    private static byte[] RectRedactPage0(string fixture)
    {
        using PdfDocument doc = PdfDocument.Open(IoPath.Combine(FixtureDir, fixture));
        using MemoryStream ms = new MemoryStream();
        Redactor.Apply(ms, doc, new RedactionOptions { Rectangles = { new RedactionRect(0, Box) } });
        return ms.ToArray();
    }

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
    public void SharedForm_RedactingOnePage_PreservesTheUnredactedPage()
    {
        byte[] redacted = RectRedactPage0("s6_leaf_page2_drawn.pdf");
        using PdfDocument outDoc = PdfDocument.Open(new MemoryStream(redacted));

        // Page 0 (redacted): nothing survives in the region.
        RedactionVerifier.Verify(outDoc, new[] { new RedactionRect(0, Box) }).IsClean.Should().BeTrue(
            "the redacted page's region must carry no surviving text");

        // Page 1 (NOT redacted): copy-on-write keeps the shared form's content.
        TextWithin(outDoc, 1, Box).Should().Contain("SECRETWORD",
            "a form shared with an un-redacted page must keep its content there (D-516 N-2); the in-place "
            + "rewrite would wrongly blank page 2");
    }

    [Fact]
    public void SharedForm_ListedUndrawnOnSecondPage_StaysRedactedAndLeakFree()
    {
        // The form is drawn only on page 1; page 2 merely lists it (never draws
        // it). There is nothing to preserve on page 2, and page 1 is redacted.
        byte[] redacted = RectRedactPage0("s5_leaf_page2_undrawn.pdf");
        using PdfDocument outDoc = PdfDocument.Open(new MemoryStream(redacted));

        RedactionVerifier.Verify(outDoc, new[] { new RedactionRect(0, Box) }).IsClean.Should().BeTrue(
            "the redacted page's region must carry no surviving text");
        TextWithin(outDoc, 1, Box).Should().NotContain("SECRETWORD",
            "page 2 never draws the form, so nothing is shown there");
    }
}
