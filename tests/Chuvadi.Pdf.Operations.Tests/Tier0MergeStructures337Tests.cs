// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §12.3 (destinations), §12.4.2 (page labels), §14.9.2 (/Lang)
// PHASE: 3.37.0 (D-434, Tier 0 / 0.10 merge-side) — Merge now carries named
//        destinations, page labels and the document language across sources,
//        remapping page references to the merged page order. A named-destination
//        name used by more than one source resolves first-document-wins.

using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Forms;
using Chuvadi.Pdf.Primitives;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Operations.Tests;

public sealed class Tier0MergeStructures337Tests
{
    [Fact]
    public void Merge_CarriesNamedDestinations_PageLabels_AndLanguage()
    {
        // Doc A: 2 pages, /Lang en-US, dests aDest->A.1 and dup->A.0, roman labels.
        using PdfDocument a = PdfDocument.Open(new MemoryStream(DocA()));
        // Doc B: 1 page, dests bDest->B.0 and dup->B.0, decimal labels.
        using PdfDocument b = PdfDocument.Open(new MemoryStream(DocB()));

        using MemoryStream output = new MemoryStream();
        PageOperations.Merge(output, new[] { a, b }, new MergeOptions());

        using PdfDocument merged = PdfDocument.Open(output, leaveOpen: true);
        merged.PageCount.Should().Be(3);

        // Language: from the first document that has one.
        Language(merged).Should().Be("en-US");

        // Named destinations remapped to the merged page order (A:0-1, B:2),
        // with the clashing "dup" resolving to the first document's page.
        IReadOnlyDictionary<string, PdfDestination> dests = DestinationReader.GetNamedDestinations(merged);
        dests["aDest"].PageIndex.Should().Be(1, "A's page 1 stays at merged 1");
        dests["bDest"].PageIndex.Should().Be(2, "B's page 0 moves to merged 2");
        dests["dup"].PageIndex.Should().Be(0, "first document wins the name clash");

        // Page labels: A's roman i,ii then B's decimal 1, at merged indices.
        Dictionary<int, (string Style, int St)> nums = ReadNums(merged);
        nums[0].Should().Be(("r", 1));
        nums[1].Should().Be(("r", 2));
        nums[2].Should().Be(("D", 1));
    }

    private static string? Language(PdfDocument doc)
    {
        if (doc.Catalog.TryGetValue(PdfName.Intern("Lang"), out PdfPrimitive? lang)
            && doc.Objects.Resolve(lang ?? PdfNull.Value) is PdfString s)
        {
            return Encoding.Latin1.GetString(s.Bytes);
        }

        return null;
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

    private static byte[] DocA() => Assemble(new[]
    {
        "<</Type/Catalog/Pages 2 0 R/Lang(en-US)/Names 5 0 R/PageLabels 6 0 R>>",
        "<</Type/Pages/Kids[3 0 R 4 0 R]/Count 2>>",
        "<</Type/Page/Parent 2 0 R/MediaBox[0 0 612 792]>>",
        "<</Type/Page/Parent 2 0 R/MediaBox[0 0 612 792]>>",
        "<</Dests<</Names[(aDest)[4 0 R/XYZ 10 20 null](dup)[3 0 R/Fit]]>>>>",
        "<</Nums[0<</S/r>>]>>",
    });

    private static byte[] DocB() => Assemble(new[]
    {
        "<</Type/Catalog/Pages 2 0 R/Names 4 0 R/PageLabels 5 0 R>>",
        "<</Type/Pages/Kids[3 0 R]/Count 1>>",
        "<</Type/Page/Parent 2 0 R/MediaBox[0 0 612 792]>>",
        "<</Dests<</Names[(bDest)[3 0 R/Fit](dup)[3 0 R/Fit]]>>>>",
        "<</Nums[0<</S/D>>]>>",
    });

    private static byte[] Assemble(string[] bodies)
    {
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
