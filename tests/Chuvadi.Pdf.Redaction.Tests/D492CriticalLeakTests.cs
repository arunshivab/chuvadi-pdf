// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// D-492 critical redaction-leak regressions (from the D-490 probe kit). Each
// test redacts a probe and asserts on the OUTPUT that the covered content is
// gone — not merely that the call did not throw.
//   C-1: Type0/CID (Identity-H and Identity-V) covered glyphs are removed, not
//        moved out of the box or split across a 2-byte code boundary.
//   C-2: a form nested deeper than the safe depth is blanked (fail-closed), so
//        its text does not survive — at the BYTE level, not just to a viewer.
//   C-3: pattern redaction reaches text nested below the old depth-12 limit.
//
// D-501/D-499 T-1: the byte-level checks go through PdfFileOracle, which walks
// the WHOLE file (merged xref + object streams + superseded raw objects), not
// the lazily-loaded object set that earlier made these assertions vacuous.
// Every negative check is paired with a POSITIVE CONTROL on the input, so a
// blind oracle can no longer pass the test by seeing nothing.

using System.IO;
using System.Linq;
using IoPath = System.IO.Path;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Graphics;
using Chuvadi.Pdf.TestSupport;
using Chuvadi.Pdf.Text;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Redaction.Tests;

public sealed class D492CriticalLeakTests
{
    private static readonly string FixtureDir = IoPath.Combine(System.AppContext.BaseDirectory, "Fixtures", "D492");

    private static readonly RectangleF Box = new RectangleF(40, 40, 60, 120);

    private static byte[] Original(string fixture) => File.ReadAllBytes(IoPath.Combine(FixtureDir, fixture));

    private static byte[] RectRedact(string fixture)
    {
        using PdfDocument doc = PdfDocument.Open(IoPath.Combine(FixtureDir, fixture));
        using MemoryStream ms = new MemoryStream();
        Redactor.Apply(ms, doc, new RedactionOptions { Rectangles = { new RedactionRect(0, Box) } });
        return ms.ToArray();
    }

    private static byte[] PatternRedact(string fixture, string pattern)
    {
        using PdfDocument doc = PdfDocument.Open(IoPath.Combine(FixtureDir, fixture));
        using MemoryStream ms = new MemoryStream();
        Redactor.Apply(ms, doc, new RedactionOptions { Patterns = { new PatternRule(pattern) }, DrawOverlay = false });
        return ms.ToArray();
    }

    // Verifier-INDEPENDENT oracle: extract the redacted output through the font's
    // ToUnicode CMap, as copy/paste or search would. Normalised to bare
    // upper-case letters so the comparison is about which glyphs survived.
    private static string ExtractLetters(byte[] pdf)
    {
        using PdfDocument doc = PdfDocument.Open(new MemoryStream(pdf), leaveOpen: true);
        string text = new TextExtractor(doc.Objects).ExtractText(doc.Pages[0]);
        return new string(text.Where(char.IsLetter).ToArray()).ToUpperInvariant();
    }

    [Fact]
    public void Oracle_SeesSecretInUnredactedFixtures()
    {
        // Guards the oracle itself (D-501 §E self-check as a test): if it cannot
        // see the secret in the UNREDACTED files, every byte-level assertion
        // below is vacuous. deep_text_40/13 carry SECRETWORD as literal content.
        PdfFileOracle.Read(Original("deep_text_40.pdf")).Contains("SECRETWORD").Should().BeTrue(
            "the oracle must see content-stream text in the deep-form fixture");
        PdfFileOracle.Read(Original("deep_text_13.pdf")).Contains("SECRET").Should().BeTrue(
            "the oracle must see content-stream text in the pattern fixture");
    }

    [Fact]
    public void C2_FormNestedDeeperThan32_TextDoesNotSurvive()
    {
        PdfFileOracle.Read(Original("deep_text_40.pdf")).Contains("SECRETWORD").Should().BeTrue("positive control");

        byte[] redacted = RectRedact("deep_text_40.pdf");
        PdfFileOracle.Read(redacted).Contains("SECRETWORD").Should().BeFalse(
            "a form nested past the safe depth — and every form reachable only through it — must be blanked, "
            + "so no plaintext survives anywhere in the file (C-2, D-499 transitive blank)");
    }

    [Fact]
    public void C3_PatternBelowOldDepth12_TextDoesNotSurvive()
    {
        PdfFileOracle.Read(Original("deep_text_13.pdf")).Contains("SECRET").Should().BeTrue("positive control");

        byte[] redacted = PatternRedact("deep_text_13.pdf", "SECRET");
        PdfFileOracle.Read(redacted).Contains("SECRET").Should().BeFalse(
            "pattern redaction must reach text nested below the old depth-12 locator limit (C-3)");
    }

    [Fact]
    public void C1_Type0IdentityH_CoveredCodesRemoved_NotMovedOutOfBox()
    {
        ExtractLetters(Original("t0h_x52.pdf")).Should().Be("SECRETWORD", "positive control: the input reads the whole word");

        byte[] redacted = RectRedact("t0h_x52.pdf");
        // Exact survivor (D-501 B1): the D-490 leak moved one covered "R" out of
        // the box, giving RETWORD — which NotContain("SECRET") could not catch.
        // The whole covered run (S,E,C,R,E) must be gone, leaving exactly TWORD.
        ExtractLetters(redacted).Should().Be("TWORD",
            "the covered Identity-H glyphs must be removed, not shifted outside the box (C-1)");
    }

    [Fact]
    public void C1_Type0IdentityH_OddByteSplit_WholeCodeRemoved()
    {
        ExtractLetters(Original("t0h_x60.pdf")).Should().Be("SECRETWORD", "positive control");

        byte[] redacted = RectRedact("t0h_x60.pdf");
        ExtractLetters(redacted).Should().Be("TWORD",
            "a code straddling the box edge must be dropped whole, leaving exactly the uncovered glyphs (C-1)");
    }

    [Fact]
    public void C1_Type0IdentityV_Vertical_CoveredGlyphsRemoved()
    {
        ExtractLetters(Original("text_type0_vertical.pdf")).Should().NotBeEmpty("positive control");

        byte[] redacted = RectRedact("text_type0_vertical.pdf");
        // D-501 B3: the verifier shares the redactor's glyph model, so assert on
        // the independent extractor too — the covered vertical column is gone.
        ExtractLetters(redacted).Should().BeEmpty(
            "vertical (Identity-V) covered glyphs must be unrecoverable as text (C-1)");
    }
}
