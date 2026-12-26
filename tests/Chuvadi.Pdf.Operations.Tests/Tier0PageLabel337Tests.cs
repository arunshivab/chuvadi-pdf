// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §12.4.2 — Page labels
// PHASE: 3.37.0 (D-434, Tier 0 / 0.10) — RotatePages and ReorderPages dropped
//        /PageLabels. A page label is a property of the page, so it now follows
//        the page: each output position carries the label of its source page,
//        with the numeric value stepped from the source range's /St.

using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Primitives;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Operations.Tests;

public sealed class Tier0PageLabel337Tests
{
    // Source labels: page 0 = roman "i", pages 1,2 = decimal "1","2".

    [Fact]
    public void RotatePages_KeepsPageLabels()
    {
        using PdfDocument source = PdfDocument.Open(new MemoryStream(ThreePagesWithLabels()));
        using MemoryStream output = new MemoryStream();
        PageOperations.RotatePages(output, source, 90);

        using PdfDocument result = PdfDocument.Open(output, leaveOpen: true);
        Dictionary<int, (string Style, int St)> nums = ReadNums(result);

        nums[0].Should().Be(("r", 1));
        nums[1].Should().Be(("D", 1));
        nums[2].Should().Be(("D", 2));
    }

    [Fact]
    public void ReorderPages_MovesEachLabelWithItsPage()
    {
        using PdfDocument source = PdfDocument.Open(new MemoryStream(ThreePagesWithLabels()));
        using MemoryStream output = new MemoryStream();

        // [2,0,1]: source page 2 ("2") -> pos 0, source 0 ("i") -> pos 1,
        // source 1 ("1") -> pos 2.
        PageOperations.ReorderPages(output, source, new[] { 2, 0, 1 });

        using PdfDocument result = PdfDocument.Open(output, leaveOpen: true);
        Dictionary<int, (string Style, int St)> nums = ReadNums(result);

        nums[0].Should().Be(("D", 2), "source page 2 was decimal '2'");
        nums[1].Should().Be(("r", 1), "source page 0 was roman 'i'");
        nums[2].Should().Be(("D", 1), "source page 1 was decimal '1'");
    }

    private static Dictionary<int, (string Style, int St)> ReadNums(PdfDocument doc)
    {
        Dictionary<int, (string, int)> result = new Dictionary<int, (string, int)>();
        doc.Catalog.TryGetValue(PdfName.Intern("PageLabels"), out PdfPrimitive? plPrim);
        PdfDictionary labels = (PdfDictionary)doc.Objects.Resolve(plPrim ?? PdfNull.Value);
        labels.TryGetValue(PdfName.Intern("Nums"), out PdfPrimitive? numsPrim);
        PdfArray nums = (PdfArray)doc.Objects.Resolve(numsPrim ?? PdfNull.Value);

        for (int i = 0; i + 1 < nums.Count; i += 2)
        {
            int key = ((PdfInteger)doc.Objects.Resolve(nums[i])).Value;
            PdfDictionary label = (PdfDictionary)doc.Objects.Resolve(nums[i + 1]);
            string style = label.TryGetValue(PdfName.Intern("S"), out PdfPrimitive? s) && s is PdfName name ? name.Value : "";
            int st = label.TryGetValue(PdfName.Intern("St"), out PdfPrimitive? stp) && stp is PdfInteger sti ? sti.Value : 1;
            result[key] = (style, st);
        }

        return result;
    }

    private static byte[] ThreePagesWithLabels()
    {
        string[] bodies =
        {
            "<</Type/Catalog/Pages 2 0 R/PageLabels 6 0 R>>",
            "<</Type/Pages/Kids[3 0 R 4 0 R 5 0 R]/Count 3>>",
            "<</Type/Page/Parent 2 0 R/MediaBox[0 0 612 792]>>",
            "<</Type/Page/Parent 2 0 R/MediaBox[0 0 612 792]>>",
            "<</Type/Page/Parent 2 0 R/MediaBox[0 0 612 792]>>",
            "<</Nums[0<</S/r>>1<</S/D>>]>>",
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
