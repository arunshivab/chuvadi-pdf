// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// D-495 N-1 / D-496 N-1a: the C-1 Type0 redaction fix must cover a Type0 font
// whose /Encoding is an EMBEDDED CMap stream (legal, common in real files),
// horizontal AND vertical (/WMode 1). Before the fix the redactor fell back to
// the per-byte model (horizontal), or treated a vertical embedded CMap as
// horizontal (N-1a), re-opening the C-1 leak.
//
// The oracle is the library's own TextExtractor, INDEPENDENT of the redaction
// glyph model and of RedactionVerifier: it decodes the redacted output through
// the font's ToUnicode CMap, exactly as copy/paste or search would. The test
// asserts the EXACT surviving text — the source minus EVERY covered glyph — so a
// single covered glyph left behind (D-496's "ECRETWORD" vertical leak) fails it.
// It fails on the D-490, D-494 and interim builds and passes only when fixed.

using System.IO;
using System.Linq;
using IoPath = System.IO.Path;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Graphics;
using Chuvadi.Pdf.Text;
using FluentAssertions;
using Xunit;

// RedactionVerifier / RedactionSurvivorKind live in Chuvadi.Pdf.Redaction, the
// namespace this test is in.

namespace Chuvadi.Pdf.Redaction.Tests;

public sealed class D495EmbeddedCMapLeakTests
{
    private static readonly string FixtureDir = IoPath.Combine(System.AppContext.BaseDirectory, "Fixtures", "D495");

    // The same box the D-492 C-1 tests use. For the horizontal probes it covers
    // the leading glyphs S,E,C,R,E (survivors "TWORD"); for the vertical probe it
    // covers the whole 10-glyph column (no survivor).
    private static readonly RectangleF Box = new RectangleF(40, 40, 60, 120);

    private static string Redacted(string fixture)
    {
        byte[] bytes;
        using (PdfDocument doc = PdfDocument.Open(IoPath.Combine(FixtureDir, fixture)))
        using (MemoryStream ms = new MemoryStream())
        {
            Redactor.Apply(ms, doc, new RedactionOptions { Rectangles = { new RedactionRect(0, Box) } });
            bytes = ms.ToArray();
        }

        using PdfDocument result = PdfDocument.Open(new MemoryStream(bytes), leaveOpen: true);
        string text = new TextExtractor(result.Objects).ExtractText(result.Pages[0]);
        // Normalise to the bare letters, so the comparison is about which glyphs
        // survived, not layout whitespace.
        return new string(text.Where(char.IsLetter).ToArray()).ToUpperInvariant();
    }

    [Theory]
    [InlineData("c1b_embcmap_h_x52.pdf", "TWORD")]
    [InlineData("c1b_embcmap_h_x60.pdf", "TWORD")]
    [InlineData("c1b_embcmap_v.pdf", "")]
    // D-502: /WMode must be read as a token, not by substring. These cover the
    // legal spellings the old "/WMode 1" substring missed or mis-hit:
    [InlineData("c1d_v_ws2.pdf", "")]        // "/WMode  1" (two spaces) — vertical
    [InlineData("c1d_v_tab.pdf", "")]        // "/WMode\t1" (tab) — vertical
    [InlineData("c1d_v_newline.pdf", "")]    // "/WMode\n1" (newline) — vertical
    [InlineData("c1d_v_dictonly.pdf", "")]   // /WMode only in the CMap stream dict — indeterminate → fail closed
    [InlineData("c1d_h_comment.pdf", "TWORD")] // horizontal "/WMode 0" + a comment "% /WMode 1" — horizontal
    public void EmbeddedCMapType0_OnlyUncoveredGlyphsSurvive(string fixture, string expectedSurvivors)
    {
        // Exactly the uncovered glyphs survive — no covered glyph is left behind,
        // whole or split. The source word is SECRETWORD; the box covers the
        // leading glyphs (whole column for the vertical probes). On the old builds
        // a covered glyph leaked (horizontal "RETWORD"/"D…", vertical "ECRETWORD"),
        // so the extracted letters differed from the expected survivors. The c1d
        // rows also leaked on the delta-d499 build, whose substring /WMode check
        // missed a tab/newline/second space and the dictionary-only form, and
        // mis-fired on a /WMode 1 inside a comment. The survivors read the same
        // through Poppler, MuPDF and the library's own TextExtractor.
        Redacted(fixture).Should().Be(expectedSurvivors,
            "only the uncovered glyphs may survive a Type0 embedded-CMap redaction (N-1 / N-1a / D-502 WMode)");
    }

    // D-496 N-1a, verifier half: "make the verifier catch this case too."
    // RedactionVerifier walks the same display list the renderers draw. Before
    // the fix the display list resolved vertical writing ONLY from a predefined
    // /Encoding CMap name, so a vertical font whose /Encoding is an embedded
    // CMap stream (/WMode 1) was laid out horizontally: the column's glyphs
    // marched off to the right, clear of the narrow column box, and the
    // verifier reported the box clean though every glyph sits inside it. With
    // IsVerticalFont consulting the embedded CMap, the verifier now sees the
    // whole covered column, so a residual vertical leak can no longer pass as
    // clean. The box is the whole 10-glyph column (the same one the redaction
    // Theory above reduces to no survivor).
    [Fact]
    public void Verifier_SeesVerticalEmbeddedCMapColumn_NotSilentlyClean()
    {
        using PdfDocument doc = PdfDocument.Open(IoPath.Combine(FixtureDir, "c1b_embcmap_v.pdf"));
        RedactionVerification result = RedactionVerifier.Verify(doc, new[] { new RedactionRect(0, Box) });

        result.IsClean.Should().BeFalse(
            "the unredacted vertical column sits inside the box; the verifier must not report it clean");
        string letters = new string(result.SurvivingText.Where(char.IsLetter).ToArray()).ToUpperInvariant();
        letters.Should().Be("SECRETWORD",
            "the verifier must see every glyph of the vertical embedded-CMap column, not a horizontally mislaid subset");
    }

    // D-508 F-2: the verifier must apply the SAME /WMode rule as the redactor to
    // a font whose /WMode lives ONLY in the CMap stream dictionary (indeterminate
    // — the embedded CMap body is silent). The redactor fails closed on such a
    // font; the verifier must too, testing a vertical column as well as the
    // horizontal band, so the unredacted indeterminate column is not reported
    // clean. Before F-2 the verifier used the horizontal band alone and could
    // miss the column. (Do-nothing proof: with the vertical-column test removed
    // from InspectText, this fails — the column is not seen.)
    [Fact]
    public void Verifier_SeesIndeterminateDictOnlyColumn_NotSilentlyClean()
    {
        using PdfDocument doc = PdfDocument.Open(IoPath.Combine(FixtureDir, "c1d_v_dictonly.pdf"));
        RedactionVerification result = RedactionVerifier.Verify(doc, new[] { new RedactionRect(0, Box) });

        string letters = new string(result.SurvivingText.Where(char.IsLetter).ToArray()).ToUpperInvariant();
        result.IsClean.Should().BeFalse(
            "an indeterminate (/WMode in the dictionary only) vertical column inside the box must be caught "
            + "by the fail-closed verifier, not reported clean; survivors seen: '" + letters + "'");

        // Do-nothing proof: the horizontal band alone catches only "S" (its band
        // reaches the box); the fail-closed vertical column is what also catches
        // the "E". Requiring "E" makes this fail without the F-2 column test, so
        // the test cannot pass vacuously on the pre-F-2 verifier.
        letters.Should().Contain("E",
            "the vertical-column (fail-closed) cell must catch a glyph the horizontal band misses on an "
            + "indeterminate /WMode font, matching the redactor's rule (F-2)");
    }

    // D-502, the direct "catches a leak" assertion. leaking_v_final.red.pdf is
    // the FINAL build's redacted output of c1b_embcmap_v — it still reads
    // "ECRETWORD" in Poppler and MuPDF (the N-1a leak). The fixed verifier,
    // run on that leaking output with the same redaction rectangle, must report
    // it NOT clean and name the survivors, rather than passing it as clean the
    // way the pre-fix display-list layout did.
    [Fact]
    public void Verifier_FlagsAKnownLeakingVerticalOutput_AsNotClean()
    {
        using PdfDocument doc = PdfDocument.Open(IoPath.Combine(FixtureDir, "leaking_v_final.red.pdf"));
        RedactionVerification result = RedactionVerifier.Verify(doc, new[] { new RedactionRect(0, Box) });

        result.IsClean.Should().BeFalse(
            "a redacted output that still shows the vertical column must be reported as a leak, not clean (N-1a)");
        string letters = new string(result.SurvivingText.Where(char.IsLetter).ToArray()).ToUpperInvariant();
        letters.Should().Contain("ECRETWORD",
            "the verifier must surface the glyphs the leaking output still paints inside the box");
    }
}
