// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// D-508 item 2: RENDER repro for the implicit closing edge of a closed stroked
// path. A triangle closed with "s" has its only region-crossing edge in the
// implicit closing edge (last vertex -> first vertex). Vector redaction must
// subtract that edge, not just the explicit l-segments. Byte-level checks live
// in the Redaction unit tests; this test rasterizes the output and asserts the
// region holds no stroke ink — the ground truth the project rules demand
// ("render repro, not pixel measurements of the model"). A positive control on
// the UNREDACTED render proves the edge really does cross the region, so the
// negative check cannot pass vacuously.

using System.Collections.Generic;
using System.IO;
using System.Text;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Graphics;
using Chuvadi.Pdf.IO;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;
using Chuvadi.Pdf.Redaction;
using Chuvadi.Pdf.Rendering;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Integration.Tests;

public sealed class VectorRedactionRenderReproTests
{
    private const int PageW = 612;
    private const int PageH = 792;

    // Redaction region in PDF space: (150,690)-(250,720).
    private const int RegX0 = 150;
    private const int RegX1 = 250;
    private const int RegPdfY0 = 690;
    private const int RegPdfY1 = 720;

    [Fact]
    public void ImplicitCloseEdge_StrokeInk_IsRemovedFromRegion()
    {
        // Triangle (50,650)-(400,650)-(400,760) closed with "s": the only edge
        // through the region is the implicit closing edge (400,760)->(50,650).
        byte[] pdf = BuildVectorPdf("50 650 m\n400 650 l\n400 760 l\ns\n");

        // Positive control: the unredacted triangle paints stroke ink inside the
        // region (the closing edge crosses it).
        DarkPixelsInRegion(Rasterize(pdf)).Should().BeGreaterThan(0,
            "the unredacted closing edge crosses the region, so there is ink to remove");

        // Redact, then rasterize the OUTPUT: no stroke ink may remain in the region.
        byte[] redacted = Redact(pdf);
        DarkPixelsInRegion(Rasterize(redacted)).Should().Be(0,
            "the implicit closing edge of the s-closed path must be subtracted, so the region renders clean");
    }

    private static PixelBuffer Rasterize(byte[] pdf)
    {
        using PdfDocument doc = PdfDocument.Open(new MemoryStream(pdf), leaveOpen: true);
        return new PageRasterizer(doc.Objects, new RenderOptions { Dpi = 72 }).Rasterize(doc.Pages[0]);
    }

    // Counts dark (stroke-ink) pixels strictly inside the region, with a small
    // inset so anti-aliasing from pieces kept just outside the region does not
    // register as a leak.
    private static int DarkPixelsInRegion(PixelBuffer buffer)
    {
        const int inset = 4;
        int count = 0;
        for (int px = RegX0 + inset; px <= RegX1 - inset; px++)
        {
            for (int pdfY = RegPdfY0 + inset; pdfY <= RegPdfY1 - inset; pdfY++)
            {
                int deviceY = PageH - pdfY; // Dpi 72: 1 pt == 1 px, Y flipped.
                if (px < 0 || px >= buffer.Width || deviceY < 0 || deviceY >= buffer.Height)
                {
                    continue;
                }

                (byte b, byte g, byte r, byte _) = buffer.GetPixelBgra(px, deviceY);
                if (b < 128 && g < 128 && r < 128)
                {
                    count++;
                }
            }
        }

        return count;
    }

    private static byte[] Redact(byte[] pdf)
    {
        using PdfDocument doc = PdfDocument.Open(new MemoryStream(pdf), leaveOpen: true);
        using MemoryStream output = new MemoryStream();
        Redactor.Apply(output, doc, new RedactionOptions
        {
            Rectangles = { new RedactionRect(0, new RectangleF(RegX0, RegPdfY0, RegX1 - RegX0, RegPdfY1 - RegPdfY0)) },
            VectorMode = VectorRedactionMode.SubtractPrecise,
            DrawOverlay = false,
        });
        return output.ToArray();
    }

    private static byte[] BuildVectorPdf(string contentStream)
    {
        PdfObjectId catalogId = new PdfObjectId(1, 0);
        PdfObjectId pagesId = new PdfObjectId(2, 0);
        PdfObjectId pageId = new PdfObjectId(3, 0);
        PdfObjectId contentId = new PdfObjectId(4, 0);

        PdfDictionary catalog = new PdfDictionary();
        catalog.Set(PdfName.Type, PdfName.Catalog);
        catalog.Set(PdfName.Pages, new PdfReference(pagesId));

        PdfDictionary pages = new PdfDictionary();
        pages.Set(PdfName.Type, PdfName.Pages);
        pages.Set(PdfName.Kids, new PdfArray(new PdfPrimitive[] { new PdfReference(pageId) }));
        pages.Set(PdfName.Count, 1);
        pages.Set(PdfName.MediaBox, new PdfArray(new PdfPrimitive[]
        {
            new PdfInteger(0), new PdfInteger(0), new PdfInteger(PageW), new PdfInteger(PageH),
        }));

        PdfDictionary page = new PdfDictionary();
        page.Set(PdfName.Type, PdfName.Page);
        page.Set(PdfName.Parent, new PdfReference(pagesId));
        page.Set(PdfName.Contents, new PdfReference(contentId));
        page.Set(PdfName.Intern("Resources"), new PdfDictionary());

        byte[] content = Encoding.ASCII.GetBytes(contentStream);
        PdfDictionary contentDict = new PdfDictionary();
        contentDict.Set(PdfName.Length, content.Length);

        List<PdfIndirectObject> objects = new List<PdfIndirectObject>
        {
            new PdfIndirectObject(catalogId, catalog),
            new PdfIndirectObject(pagesId, pages),
            new PdfIndirectObject(pageId, page),
            new PdfIndirectObject(contentId, new PdfStream(contentDict, content)),
        };

        PdfDictionary trailer = new PdfDictionary();
        trailer.Set(PdfName.Root, new PdfReference(catalogId));

        using MemoryStream ms = new MemoryStream();
        PdfWriter.Write(ms, objects, trailer);
        return ms.ToArray();
    }
}
