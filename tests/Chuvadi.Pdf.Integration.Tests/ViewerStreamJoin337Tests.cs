// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §7.8.2 — content stream concatenation
// PHASE: 3.37.0 (backlog #73, D-437) — a string literal split across two content
//        streams gets a whitespace separator by default (spec-correct), and none
//        under the viewer-style option (matching Poppler).

using System.Collections.Generic;
using System.IO;
using System.Text;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.IO;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;
using Chuvadi.Pdf.Svg;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Integration.Tests;

public sealed class ViewerStreamJoin337Tests
{
    [Fact]
    public void Default_SpecCorrect_KeepsSeparator()
    {
        using PdfDocument doc = PdfDocument.Open(new MemoryStream(SplitLiteralPdf()), leaveOpen: true);

        string svg = new SvgRenderer(new SvgExportOptions()).RenderPage(doc, 0);

        svg.Should().Contain("Hel lo", "the spec-correct default inserts a whitespace separator at the stream join");
    }

    [Fact]
    public void ViewerStyle_OmitsSeparator()
    {
        using PdfDocument doc = PdfDocument.Open(new MemoryStream(SplitLiteralPdf()), leaveOpen: true);

        string svg = new SvgRenderer(new SvgExportOptions { ViewerStyleStreamJoin = true }).RenderPage(doc, 0);

        svg.Should().Contain("Hello", "viewer-style joins the split literal without a gap");
        svg.Should().NotContain("Hel lo", "the separator is omitted");
    }

    // One page whose /Contents is an array of two streams; a text string literal
    // "(Hello)" is split across the boundary as "(Hel" + "lo)".
    private static byte[] SplitLiteralPdf()
    {
        PdfObjectId catalogId = new(1, 0);
        PdfObjectId pagesId = new(2, 0);
        PdfObjectId pageId = new(3, 0);
        PdfObjectId fontId = new(4, 0);
        PdfObjectId content1Id = new(5, 0);
        PdfObjectId content2Id = new(6, 0);

        byte[] c1 = Encoding.ASCII.GetBytes("BT /F1 24 Tf 72 700 Td (Hel");
        byte[] c2 = Encoding.ASCII.GetBytes("lo) Tj ET");

        PdfDictionary c1d = new();
        c1d.Set(PdfName.Length, c1.Length);
        PdfDictionary c2d = new();
        c2d.Set(PdfName.Length, c2.Length);

        PdfDictionary font = new();
        font.Set(PdfName.Type, PdfName.Intern("Font"));
        font.Set(PdfName.Intern("Subtype"), PdfName.Intern("Type1"));
        font.Set(PdfName.Intern("BaseFont"), PdfName.Intern("Helvetica"));

        PdfDictionary resources = new();
        PdfDictionary fonts = new();
        fonts.Set(PdfName.Intern("F1"), new PdfReference(fontId));
        resources.Set(PdfName.Intern("Font"), fonts);

        PdfDictionary pageDict = new();
        pageDict.Set(PdfName.Type, PdfName.Page);
        pageDict.Set(PdfName.Parent, new PdfReference(pagesId));
        pageDict.Set(PdfName.MediaBox, new PdfArray([
            new PdfInteger(0), new PdfInteger(0), new PdfInteger(612), new PdfInteger(792),
        ]));
        pageDict.Set(PdfName.Intern("Resources"), resources);
        pageDict.Set(PdfName.Contents, new PdfArray([
            new PdfReference(content1Id), new PdfReference(content2Id),
        ]));

        PdfDictionary pagesDict = new();
        pagesDict.Set(PdfName.Type, PdfName.Pages);
        pagesDict.Set(PdfName.Kids, new PdfArray([new PdfReference(pageId)]));
        pagesDict.Set(PdfName.Count, 1);

        PdfDictionary catalogDict = new();
        catalogDict.Set(PdfName.Type, PdfName.Catalog);
        catalogDict.Set(PdfName.Pages, new PdfReference(pagesId));

        List<PdfIndirectObject> objects = [
            new PdfIndirectObject(catalogId, catalogDict),
            new PdfIndirectObject(pagesId, pagesDict),
            new PdfIndirectObject(pageId, pageDict),
            new PdfIndirectObject(fontId, font),
            new PdfIndirectObject(content1Id, new PdfStream(c1d, c1)),
            new PdfIndirectObject(content2Id, new PdfStream(c2d, c2)),
        ];

        PdfDictionary trailer = new();
        trailer.Set(PdfName.Root, new PdfReference(catalogId));

        using MemoryStream ms = new MemoryStream();
        PdfWriter.Write(ms, objects, trailer);
        return ms.ToArray();
    }
}
