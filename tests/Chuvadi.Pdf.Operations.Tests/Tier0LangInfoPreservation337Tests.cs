// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §14.3.3 (document info), §14.9.2 (/Lang)
// PHASE: 3.37.0 (D-434, Tier 0 / 0.10) — RotatePages and ReorderPages rebuild
//        the document and previously dropped the catalog /Lang and the /Info
//        dictionary (title and the rest of the metadata). Both are now carried
//        through verbatim.

using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Primitives;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Operations.Tests;

public sealed class Tier0LangInfoPreservation337Tests
{
    [Fact]
    public void RotatePages_KeepsLanguageAndInfo()
    {
        using PdfDocument source = PdfDocument.Open(new MemoryStream(TwoPagesWithLangAndInfo()));
        using MemoryStream output = new MemoryStream();
        PageOperations.RotatePages(output, source, 90);

        using PdfDocument result = PdfDocument.Open(output, leaveOpen: true);
        result.Title.Should().Be("My Doc");
        Language(result).Should().Be("en-US");
    }

    [Fact]
    public void ReorderPages_KeepsLanguageAndInfo()
    {
        using PdfDocument source = PdfDocument.Open(new MemoryStream(TwoPagesWithLangAndInfo()));
        using MemoryStream output = new MemoryStream();
        PageOperations.ReorderPages(output, source, new[] { 1, 0 });

        using PdfDocument result = PdfDocument.Open(output, leaveOpen: true);
        result.Title.Should().Be("My Doc");
        result.Author.Should().Be("Arun");
        Language(result).Should().Be("en-US");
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

    private static byte[] TwoPagesWithLangAndInfo()
    {
        string[] bodies =
        {
            "<</Type/Catalog/Pages 2 0 R/Lang(en-US)>>",
            "<</Type/Pages/Kids[3 0 R 4 0 R]/Count 2>>",
            "<</Type/Page/Parent 2 0 R/MediaBox[0 0 612 792]>>",
            "<</Type/Page/Parent 2 0 R/MediaBox[0 0 612 792]>>",
            "<</Title(My Doc)/Author(Arun)>>",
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
            .Append("/Root 1 0 R/Info 5 0 R>>\nstartxref\n").Append(xref.ToString(CultureInfo.InvariantCulture)).Append("\n%%EOF\n");
        return Encoding.Latin1.GetBytes(sb.ToString());
    }
}
