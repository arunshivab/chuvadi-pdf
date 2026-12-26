// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §7.8.3 (resources), §14 (page content)
// PHASE: 3.37.0 — HeaderFooter (and PageStamper) must not blank a page whose
//        resource sub-dictionary (/Font) is an indirect object. Routed from the
//        Reader (serious; header/footer held in the Reader until fixed).

using System.Collections.Generic;
using System.IO;
using System.Text;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.IO;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Operations.Tests;

public sealed class HeaderFooterIndirectFont337Tests
{
    [Fact]
    public void Apply_Overlay_PageFontIsIndirect_KeepsOriginalFont()
    {
        using PdfDocument doc = PdfDocument.Open(new MemoryStream(PdfWithIndirectFont()), leaveOpen: true);

        using MemoryStream output = new MemoryStream();
        HeaderFooter.Apply(output, doc, new HeaderFooterOptions
        {
            Footer = new BandText(center: "Page {page}"),
            Fit = PageContentFit.Overlay,
        });

        using PdfDocument result = PdfDocument.Open(new MemoryStream(output.ToArray()), leaveOpen: true);
        PdfDictionary fonts = ResolvePageFonts(result);

        fonts.ContainsKey(PdfName.Intern("F1"))
            .Should().BeTrue("the page's original /Font (an indirect object) must be preserved, not replaced by the footer font");
        // The overlay also adds its own face, so the merged dict holds more than one.
        CountKeys(fonts).Should().BeGreaterThan(1, "the footer font is merged in alongside the original");
    }

    private static PdfDictionary ResolvePageFonts(PdfDocument doc)
    {
        PdfDictionary resources = (PdfDictionary)doc.Objects.Resolve(doc.Pages[0].Resources!);
        resources.TryGetValue(PdfName.Font, out PdfPrimitive? fontsPrim).Should().BeTrue();
        return (PdfDictionary)doc.Objects.Resolve(fontsPrim!);
    }

    private static int CountKeys(PdfDictionary dict)
    {
        int n = 0;
        foreach (KeyValuePair<PdfName, PdfPrimitive> _ in dict)
        {
            n++;
        }

        return n;
    }

    // A one-page PDF whose /Resources keeps /Font as an indirect reference
    // (/Font 6 0 R) — a common layout — with a Helvetica /F1 used by the content.
    private static byte[] PdfWithIndirectFont()
    {
        PdfObjectId catalogId = new(1, 0);
        PdfObjectId pagesId = new(2, 0);
        PdfObjectId pageId = new(3, 0);
        PdfObjectId contentId = new(4, 0);
        PdfObjectId fontId = new(5, 0);
        PdfObjectId fontDictId = new(6, 0);

        byte[] content = Encoding.ASCII.GetBytes("BT /F1 12 Tf 72 700 Td (Original text) Tj ET");
        PdfDictionary contentDict = new();
        contentDict.Set(PdfName.Length, content.Length);

        PdfDictionary font = new();
        font.Set(PdfName.Type, PdfName.Intern("Font"));
        font.Set(PdfName.Intern("Subtype"), PdfName.Intern("Type1"));
        font.Set(PdfName.Intern("BaseFont"), PdfName.Intern("Helvetica"));

        // The /Font sub-dictionary is its own indirect object.
        PdfDictionary fontDict = new();
        fontDict.Set(PdfName.Intern("F1"), new PdfReference(fontId));

        PdfDictionary resources = new();
        resources.Set(PdfName.Font, new PdfReference(fontDictId));

        PdfDictionary pageDict = new();
        pageDict.Set(PdfName.Type, PdfName.Page);
        pageDict.Set(PdfName.Parent, new PdfReference(pagesId));
        pageDict.Set(PdfName.Intern("Resources"), resources);
        pageDict.Set(PdfName.Contents, new PdfReference(contentId));
        pageDict.Set(PdfName.MediaBox, new PdfArray([
            new PdfInteger(0), new PdfInteger(0), new PdfInteger(612), new PdfInteger(792),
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
            new PdfIndirectObject(contentId, new PdfStream(contentDict, content)),
            new PdfIndirectObject(fontId, font),
            new PdfIndirectObject(fontDictId, fontDict),
        ];

        PdfDictionary trailer = new();
        trailer.Set(PdfName.Root, new PdfReference(catalogId));

        using MemoryStream ms = new MemoryStream();
        PdfWriter.Write(ms, objects, trailer);
        return ms.ToArray();
    }
}
