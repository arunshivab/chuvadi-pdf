// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §12.3.3 — Document outline (bookmarks)
// PHASE: 3.37.0 (D-434, Tier 0 / 0.10 ANN-01) — AnnotationWriter.Add rebuilt the
//        document from the loaded object graph, but preloaded only the page
//        graph, so a lazily-read document's catalog-side structures (bookmarks)
//        were never loaded and the carried-over catalog kept an /Outlines
//        reference to objects that were not written — dangling refs, dropped
//        bookmarks. Add now preloads the whole catalog-reachable graph.

using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Graphics;
using Chuvadi.Pdf.Primitives;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Annotations.Tests;

public sealed class AnnotationOutlinePreservation337Tests
{
    [Fact]
    public void Add_KeepsTheDocumentOutline()
    {
        using MemoryStream source = new MemoryStream(OnePageWithTwoBookmarks());
        using PdfDocument doc = PdfDocument.Open(source, leaveOpen: true);
        using MemoryStream output = new MemoryStream();

        // Add an annotation without ever having touched the outline on the
        // source document, so only the catalog-graph preload can have loaded it.
        TextAnnotation note = new(0, new RectangleF(100, 100, 20, 20), "note");
        AnnotationWriter.Add(output, doc, new[] { note });

        output.Seek(0, SeekOrigin.Begin);
        using PdfDocument result = PdfDocument.Open(output, leaveOpen: true);

        // The annotation landed (Add did its job) ...
        AnnotationReader.GetAnnotations(result, 0).Should().ContainSingle();

        // ... and the outline survived, with its items resolvable (not dangling).
        PdfDictionary outlines = Resolve<PdfDictionary>(result, result.Catalog, "Outlines");
        PdfDictionary first = Resolve<PdfDictionary>(result, outlines, "First");
        Title(first).Should().Be("B0");
        PdfDictionary second = Resolve<PdfDictionary>(result, first, "Next");
        Title(second).Should().Be("B1");
    }

    private static T Resolve<T>(PdfDocument doc, PdfDictionary from, string key)
        where T : PdfPrimitive
    {
        from.TryGetValue(PdfName.Intern(key), out PdfPrimitive? value).Should().BeTrue($"/{key} should be present");
        PdfPrimitive resolved = doc.Objects.Resolve(value ?? PdfNull.Value);
        resolved.Should().BeOfType<T>($"/{key} should resolve to a live object, not a dangling reference");
        return (T)resolved;
    }

    private static string Title(PdfDictionary item)
    {
        item.TryGetValue(PdfName.Intern("Title"), out PdfPrimitive? title);
        return Encoding.Latin1.GetString(((PdfString)title!).Bytes);
    }

    private static byte[] OnePageWithTwoBookmarks()
    {
        string[] bodies =
        {
            "<</Type/Catalog/Pages 2 0 R/Outlines 4 0 R>>",
            "<</Type/Pages/Kids[3 0 R]/Count 1>>",
            "<</Type/Page/Parent 2 0 R/MediaBox[0 0 612 792]>>",
            "<</Type/Outlines/First 5 0 R/Last 6 0 R/Count 2>>",
            "<</Title(B0)/Parent 4 0 R/Next 6 0 R/Dest[3 0 R/Fit]>>",
            "<</Title(B1)/Parent 4 0 R/Prev 5 0 R/Dest[3 0 R/Fit]>>",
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
