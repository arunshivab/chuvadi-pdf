// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §12.3.2.3 — Named destinations
// PHASE: 3.37.0 (D-434, Tier 0 / 0.10) — RotatePages and ReorderPages rebuild
//        the document and dropped the catalog /Names /Dests name tree. The named
//        destinations are now re-emitted with each target page remapped to its
//        new output position, so links that reference a destination by name keep
//        resolving to the right page.

using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Forms;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Operations.Tests;

public sealed class Tier0NamedDestination337Tests
{
    [Fact]
    public void RotatePages_KeepsNamedDestination_OnTheSamePage()
    {
        using PdfDocument source = PdfDocument.Open(new MemoryStream(TwoPagesWithNamedDest()));
        using MemoryStream output = new MemoryStream();
        PageOperations.RotatePages(output, source, 90);

        using PdfDocument result = PdfDocument.Open(output, leaveOpen: true);
        IReadOnlyDictionary<string, PdfDestination> dests = DestinationReader.GetNamedDestinations(result);

        dests.Should().ContainKey("chap2");
        dests["chap2"].PageIndex.Should().Be(1);
        dests["chap2"].Kind.Should().Be(PdfDestinationKind.XYZ);
        dests["chap2"].Left.Should().Be(10);
        dests["chap2"].Top.Should().Be(20);
    }

    [Fact]
    public void ReorderPages_RemapsNamedDestination_ToTheNewPosition()
    {
        using PdfDocument source = PdfDocument.Open(new MemoryStream(TwoPagesWithNamedDest()));
        using MemoryStream output = new MemoryStream();

        // chap2 targets source page 1; [1,0] moves source page 1 to position 0.
        PageOperations.ReorderPages(output, source, new[] { 1, 0 });

        using PdfDocument result = PdfDocument.Open(output, leaveOpen: true);
        IReadOnlyDictionary<string, PdfDestination> dests = DestinationReader.GetNamedDestinations(result);

        dests.Should().ContainKey("chap2");
        dests["chap2"].PageIndex.Should().Be(0, "source page 1 moved to position 0");
        dests["chap2"].Kind.Should().Be(PdfDestinationKind.XYZ);
    }

    private static byte[] TwoPagesWithNamedDest()
    {
        string[] bodies =
        {
            "<</Type/Catalog/Pages 2 0 R/Names 5 0 R>>",
            "<</Type/Pages/Kids[3 0 R 4 0 R]/Count 2>>",
            "<</Type/Page/Parent 2 0 R/MediaBox[0 0 612 792]>>",
            "<</Type/Page/Parent 2 0 R/MediaBox[0 0 612 792]>>",
            "<</Dests 6 0 R>>",
            "<</Names[(chap2)[4 0 R/XYZ 10 20 null]]>>",
        };

        StringBuilder sb = new StringBuilder("%PDF-1.7\n");
        List<int> offsets = new List<int>();
        for (int i = 0; i < bodies.Length; i++)
        {
            offsets.Add(sb.Length);
            sb.Append((i + 1).ToString(CultureInfo.InvariantCulture)).Append(" 0 obj\n").Append(bodies[i]).Append("\nendobj\n");
        }

        int xref = sb.Length;
        sb.Append("xref\n0 ").Append((bodies.Length + 1).ToString(CultureInfo.InvariantCulture)).Append("\n0000000000 65535 f \n");
        foreach (int off in offsets)
        {
            sb.Append(off.ToString("D10", CultureInfo.InvariantCulture)).Append(" 00000 n \n");
        }

        sb.Append("trailer\n<</Size ").Append((bodies.Length + 1).ToString(CultureInfo.InvariantCulture))
            .Append("/Root 1 0 R>>\nstartxref\n").Append(xref.ToString(CultureInfo.InvariantCulture)).Append("\n%%EOF\n");
        return Encoding.Latin1.GetBytes(sb.ToString());
    }
}
