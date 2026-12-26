// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// D-506/D-508 F-1: over-deep form redaction must not leak plaintext through
// ORPHANED objects. The D-499 transitive blank walk empties every over-deep
// FORM, but three shapes escape it:
//   c2a_image  — a deepest form draws an IMAGE XObject; the blank walk only
//                rewrites form children, so the image is never touched. When
//                its parent form is blanked (Resources removed) the image is
//                left orphaned.
//   c2b_shared — one secret-bearing form is reached by TWO over-deep forms, so
//                OnlyInvokerOf is false and it is never blanked; it orphans once
//                both parents are blanked.
//   c2c_cycle  — a secret-bearing form has a self-loop, so OnlyInvokerOf fails
//                (parent + itself); it escapes blanking and survives as an
//                isolated cycle once its parent blanks.
// In every case the fix is the generic write-time sweep
// (PdfWriter.KeepReachableFromTrailer): an object the final trailer graph does
// not reach is never written, so its bytes cannot leak. Each test pairs a
// POSITIVE CONTROL on the input (the oracle must see the secret unredacted)
// with the negative check on the output, through the whole-file PdfFileOracle.
//
// Do-nothing proof: with the sweep removed from Redactor.ApplyCore, every
// negative assertion here fails (the orphan's SECRETWORD bytes remain). Run
// verified 2026-12-14.

using System.IO;
using IoPath = System.IO.Path;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Graphics;
using Chuvadi.Pdf.TestSupport;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Redaction.Tests;

public sealed class D506OverDeepOrphanLeakTests
{
    private static readonly string FixtureDir = IoPath.Combine(System.AppContext.BaseDirectory, "Fixtures", "D506");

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
        // Self-check: if the oracle cannot see the secret in the inputs, every
        // negative assertion below is vacuous.
        PdfFileOracle.Read(Original("c2a_image.pdf")).ContainsBytes(SecretWord).Should().BeTrue(
            "the oracle must see the secret in the image probe's input");
        PdfFileOracle.Read(Original("c2b_shared.pdf")).Contains("SECRETWORD").Should().BeTrue(
            "the oracle must see the secret in the shared-form probe's input");
        PdfFileOracle.Read(Original("c2c_cycle.pdf")).Contains("SECRETWORD").Should().BeTrue(
            "the oracle must see the secret in the cyclic-form probe's input");
    }

    [Fact]
    public void C2a_ImageUnderOverDeepForm_DoesNotLeak()
    {
        PdfFileOracle.Read(Original("c2a_image.pdf")).ContainsBytes(SecretWord).Should().BeTrue("positive control");

        byte[] redacted = RectRedact("c2a_image.pdf");
        PdfFileOracle.Read(redacted).ContainsBytes(SecretWord).Should().BeFalse(
            "an image reachable only through an over-deep form that was blanked must be dropped as an "
            + "orphan, not carried into the output (D-508 F-1, write-time trailer sweep)");
    }

    [Fact]
    public void C2b_FormSharedByTwoOverDeepChains_DoesNotLeak()
    {
        PdfFileOracle.Read(Original("c2b_shared.pdf")).Contains("SECRETWORD").Should().BeTrue("positive control");

        byte[] redacted = RectRedact("c2b_shared.pdf");
        PdfFileOracle.Read(redacted).Contains("SECRETWORD").Should().BeFalse(
            "a form shared by two over-deep chains (never blanked, because OnlyInvokerOf is false) must be "
            + "dropped once both invokers are blanked, so no plaintext survives (D-508 F-1)");
    }

    [Fact]
    public void C2c_SelfReferencingOverDeepForm_DoesNotLeak()
    {
        PdfFileOracle.Read(Original("c2c_cycle.pdf")).Contains("SECRETWORD").Should().BeTrue("positive control");

        byte[] redacted = RectRedact("c2c_cycle.pdf");
        PdfFileOracle.Read(redacted).Contains("SECRETWORD").Should().BeFalse(
            "a self-referencing over-deep form (escaping the blank walk as an isolated cycle) must be dropped "
            + "as an orphan once its parent is blanked (D-508 F-1)");
    }
}
