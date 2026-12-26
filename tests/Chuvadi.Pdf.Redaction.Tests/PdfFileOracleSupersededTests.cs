// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// D-508 F-3: the whole-file oracle must surface SUPERSEDED revisions in an
// incremental update. When an object is rewritten, the old bytes stay in the
// file; the merged xref points only at the new copy, so a by-number skip of
// raw objects (the pre-F-3 behaviour) hid the old copy — and a redaction leak
// through a superseded revision would pass unnoticed. The oracle now skips only
// the LIVE copy (the raw occurrence at the xref's byte offset) and searches all
// the rest.
//
// Do-nothing proof: with the pre-F-3 oracle (skip every raw object whose number
// is in the xref), Sees_SupersededRevision fails — SUPERSEDEDSECRET is invisible.

using System.IO;
using IoPath = System.IO.Path;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.TestSupport;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Redaction.Tests;

public sealed class PdfFileOracleSupersededTests
{
    private static readonly string FixtureDir = IoPath.Combine(System.AppContext.BaseDirectory, "Fixtures", "D506");

    private static byte[] Fixture() => File.ReadAllBytes(IoPath.Combine(FixtureDir, "superseded.pdf"));

    [Fact]
    public void Sees_SupersededRevision()
    {
        byte[] pdf = Fixture();

        // The live reader resolves object 4 to its NEW revision only: the secret
        // is genuinely superseded, not the current content.
        using (PdfDocument doc = PdfDocument.Open(new MemoryStream(pdf), leaveOpen: true))
        {
            string live = Encoding_Latin1(doc.Objects.ResolveById(new Chuvadi.Pdf.Primitives.PdfObjectId(4, 0)));
            live.Should().Contain("clean").And.NotContain("SUPERSEDEDSECRET",
                "the merged xref must point at the rewritten object, not the old one");
        }

        PdfFileOracle oracle = PdfFileOracle.Read(pdf);
        oracle.RevisionCount.Should().BeGreaterThanOrEqualTo(2, "the file has a base revision and an incremental update");
        oracle.Contains("clean").Should().BeTrue("the live revision's content must be present");
        oracle.Contains("SUPERSEDEDSECRET").Should().BeTrue(
            "the oracle must surface the superseded revision's bytes; a redaction leak through an old "
            + "revision left in the file would otherwise pass unnoticed (F-3)");
    }

    // Reads a content stream object's raw stream body as Latin-1 text.
    private static string Encoding_Latin1(Chuvadi.Pdf.Primitives.PdfPrimitive value)
    {
        if (value is Chuvadi.Pdf.Primitives.PdfStream stream)
        {
            return System.Text.Encoding.Latin1.GetString(stream.RawBytes);
        }

        return string.Empty;
    }
}
