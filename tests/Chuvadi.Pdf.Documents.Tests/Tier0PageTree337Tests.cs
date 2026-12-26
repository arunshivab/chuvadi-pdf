// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §7.7.3 — Page tree
// PHASE: 3.37.0 (D-434, Tier 0 / 0.12)
//        IO-02: a /Count larger than the objects the file declares (trailer
//        /Size) is provably false; the real count comes from walking the tree
//        instead of reporting the fabricated number.
//        DOC-03: a page tree node with no /Type is classified by structure
//        (a node with /Kids is intermediate, otherwise a leaf) instead of
//        being dropped, so the page remains reachable.

using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Documents.Tests;

public sealed class Tier0PageTree337Tests
{
    [Fact]
    public void LyingCount_IsCorrected_ToTheRealPageCount()
    {
        // Root claims five million pages; the file holds three. The trailer
        // /Size is 6 objects, so the claim is provably false.
        using PdfDocument doc = Build(
            "<</Type/Catalog/Pages 2 0 R>>",
            "<</Type/Pages/Kids[3 0 R 4 0 R 5 0 R]/Count 5000000>>",
            "<</Type/Page/Parent 2 0 R/MediaBox[0 0 300 200]>>",
            "<</Type/Page/Parent 2 0 R/MediaBox[0 0 300 200]>>",
            "<</Type/Page/Parent 2 0 R/MediaBox[0 0 300 200]>>");

        doc.PageCount.Should().Be(3);
        doc.Warnings.Should().Contain(w => w.Contains("/Count") && w.Contains("exceeds"));
    }

    [Fact]
    public void HonestCount_WithinTheCeiling_IsTrustedAndEveryPageReachable()
    {
        using PdfDocument doc = Build(
            "<</Type/Catalog/Pages 2 0 R>>",
            "<</Type/Pages/Kids[3 0 R 4 0 R 5 0 R]/Count 3>>",
            "<</Type/Page/Parent 2 0 R/MediaBox[0 0 300 200]>>",
            "<</Type/Page/Parent 2 0 R/MediaBox[0 0 300 200]>>",
            "<</Type/Page/Parent 2 0 R/MediaBox[0 0 300 200]>>");

        doc.PageCount.Should().Be(3);
        doc.Pages[2].MediaBox.Width.Should().Be(300);
        doc.Warnings.Should().NotContain(w => w.Contains("exceeds"));
    }

    [Fact]
    public void LeafWithNoType_IsStillReachable()
    {
        // Page 4 omits /Type. Before 3.37.0 its index was consumed but the page
        // could not be returned, so Pages[1] threw.
        using PdfDocument doc = Build(
            "<</Type/Catalog/Pages 2 0 R>>",
            "<</Type/Pages/Kids[3 0 R 4 0 R]/Count 2>>",
            "<</Type/Page/Parent 2 0 R/MediaBox[0 0 300 200]>>",
            "<</Parent 2 0 R/MediaBox[0 0 400 500]>>");

        doc.PageCount.Should().Be(2);
        doc.Pages[1].MediaBox.Width.Should().Be(400);
        doc.Pages.EnumerateStreaming().Should().HaveCount(2);
    }

    [Fact]
    public void IntermediateNodeWithNoType_IsDescendedInto()
    {
        // Node 3 omits /Type but carries /Kids, so it is an intermediate node.
        // Before 3.37.0 it was neither leaf nor /Pages, so the page below it was
        // unreachable.
        using PdfDocument doc = Build(
            "<</Type/Catalog/Pages 2 0 R>>",
            "<</Type/Pages/Kids[3 0 R]/Count 1>>",
            "<</Kids[4 0 R]/Count 1>>",
            "<</Type/Page/Parent 3 0 R/MediaBox[0 0 321 200]>>");

        doc.PageCount.Should().Be(1);
        doc.Pages[0].MediaBox.Width.Should().Be(321);
        doc.Pages.EnumerateStreaming().Should().ContainSingle();
    }

    // Writes a minimal PDF from the given object bodies (object 1..N), with a
    // classic xref and a trailer whose /Size is N + 1 — the object ceiling the
    // page collection reads for IO-02.
    private static PdfDocument Build(params string[] bodies)
    {
        List<string> list = bodies.ToList();
        StringBuilder sb = new StringBuilder("%PDF-1.7\n");
        List<int> offsets = new List<int>();
        for (int i = 0; i < list.Count; i++)
        {
            offsets.Add(sb.Length);
            sb.Append((i + 1).ToString(CultureInfo.InvariantCulture)).Append(" 0 obj\n").Append(list[i]).Append("\nendobj\n");
        }

        int xref = sb.Length;
        sb.Append("xref\n0 ").Append((list.Count + 1).ToString(CultureInfo.InvariantCulture)).Append("\n0000000000 65535 f \n");
        foreach (int off in offsets)
        {
            sb.Append(off.ToString("D10", CultureInfo.InvariantCulture)).Append(" 00000 n \n");
        }

        sb.Append("trailer <</Size ").Append((list.Count + 1).ToString(CultureInfo.InvariantCulture))
            .Append("/Root 1 0 R>>\nstartxref\n").Append(xref.ToString(CultureInfo.InvariantCulture)).Append("\n%%EOF");
        return PdfDocument.Open(new MemoryStream(Encoding.Latin1.GetBytes(sb.ToString())), leaveOpen: false);
    }
}
