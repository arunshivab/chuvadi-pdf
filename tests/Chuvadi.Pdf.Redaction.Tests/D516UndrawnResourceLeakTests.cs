// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// D-516 N-1: over-deep form redaction blanks a copy of the shared leaf and
// orphans the original. The D-508 trailer sweep removes that orphan only when
// nothing else reaches it. Two shapes keep it alive, so its plaintext survives:
//   c2f — the same leaf is also listed in the page's /XObject under a name
//         (/Hid) that no content invokes; the chain draws a blanked copy, but
//         /Hid still reaches the original.
//   c2g — the same leaf is listed, undrawn, in a SECOND page's resources; only
//         the first page is redacted, so that page-2 entry keeps the original.
// The fix (Redactor.DropUndrawnDrawables) drops, before the sweep, every
// resource entry that points at a FORM the over-deep blank path spared this run
// and that the output draws nowhere and uses for nothing else, so the sweep then
// removes the orphan. (Forms only; D-520 D-1 narrowed the candidates to the
// over-deep spared children.)
//
// The positive control c2d proves the fix does not over-redact: a leaf DRAWN
// outside the redaction box (and also listed undrawn under /Hid) is drawn
// somewhere, so it is kept, and its visible text survives.
//
// Do-nothing proof: with the DropUndrawnDrawables call removed from
// Redactor.ApplyCore, c2f and c2g leak SECRETWORD again (both negative
// assertions fail). Verified 2026-12-14.

using System.IO;
using IoPath = System.IO.Path;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Graphics;
using Chuvadi.Pdf.TestSupport;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Redaction.Tests;

public sealed class D516UndrawnResourceLeakTests
{
    private static readonly string FixtureDir = IoPath.Combine(System.AppContext.BaseDirectory, "Fixtures", "D516");

    private static readonly RectangleF Box = new RectangleF(40, 40, 120, 120);

    private static readonly byte[] SecretWord = System.Text.Encoding.ASCII.GetBytes("SECRETWORD");

    private static byte[] Original(string fixture) => File.ReadAllBytes(IoPath.Combine(FixtureDir, fixture));

    private static byte[] RectRedact(string fixture)
    {
        using PdfDocument doc = PdfDocument.Open(IoPath.Combine(FixtureDir, fixture));
        using MemoryStream ms = new MemoryStream();
        Redactor.Apply(ms, doc, new RedactionOptions { Rectangles = { new RedactionRect(0, Box) } });
        return ms.ToArray();
    }

    [Fact]
    public void Oracle_SeesSecretInUnredactedProbes()
    {
        // Self-check: if the oracle cannot see the secret in the inputs, the
        // negative assertions below are vacuous.
        PdfFileOracle.Read(Original("c2f_deep_plus_undrawn_name.pdf")).ContainsBytes(SecretWord).Should().BeTrue(
            "the oracle must see the secret in the deep-plus-undrawn probe's input");
        PdfFileOracle.Read(Original("c2g_leaf_in_page2_resources.pdf")).ContainsBytes(SecretWord).Should().BeTrue(
            "the oracle must see the secret in the page-2-resources probe's input");
        PdfFileOracle.Read(Original("c2d_drawn_plus_undrawn_name.pdf")).ContainsBytes(SecretWord).Should().BeTrue(
            "the oracle must see the secret in the drawn-survives probe's input");
    }

    [Fact]
    public void C2f_DeepChainPlusUndrawnName_DoesNotLeak()
    {
        PdfFileOracle.Read(Original("c2f_deep_plus_undrawn_name.pdf")).ContainsBytes(SecretWord).Should().BeTrue(
            "positive control");

        byte[] redacted = RectRedact("c2f_deep_plus_undrawn_name.pdf");
        PdfFileOracle.Read(redacted).ContainsBytes(SecretWord).Should().BeFalse(
            "the leaf is drawn nowhere once the over-deep chain is blanked, and is kept alive only by an "
            + "undrawn /Hid entry; dropping that entry orphans it so the trailer sweep removes it (D-516 N-1)");
    }

    [Fact]
    public void C2g_LeafInPage2Resources_DoesNotLeak()
    {
        PdfFileOracle.Read(Original("c2g_leaf_in_page2_resources.pdf")).ContainsBytes(SecretWord).Should().BeTrue(
            "positive control");

        byte[] redacted = RectRedact("c2g_leaf_in_page2_resources.pdf");
        PdfFileOracle.Read(redacted).ContainsBytes(SecretWord).Should().BeFalse(
            "the leaf is kept alive only by an undrawn entry in a page that was not redacted; dropping that "
            + "entry orphans it so the trailer sweep removes it (D-516 N-1)");
    }

    [Fact]
    public void C2d_VisibleLeafDrawnOutsideBox_Survives()
    {
        byte[] redacted = RectRedact("c2d_drawn_plus_undrawn_name.pdf");

        PdfFileOracle.Read(redacted).ContainsBytes(SecretWord).Should().BeFalse(
            "the secret leaf drawn inside the box through an over-deep chain is removed");
        PdfFileOracle.Read(redacted).Contains("VISIBLETEXT").Should().BeTrue(
            "a leaf drawn outside the redaction box must be kept even when it is also listed under an undrawn "
            + "name: the fix drops only drawables the output paints nowhere (D-516 N-1)");
    }
}
