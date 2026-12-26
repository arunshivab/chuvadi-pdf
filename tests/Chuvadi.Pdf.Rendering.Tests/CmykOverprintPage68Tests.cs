// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.37.0 — overprint cp43 (D-463). A page that uses overprint is
//        composited in CMYK page-wide (no transparency group needed), so an
//        overprinting fill on the base page leaves the colorants it does not
//        paint at the backdrop value. These pin the page-level result and prove
//        it differs from the non-overprint knockout.

using System.Collections.Generic;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Graphics;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Rendering.Tests;

public sealed class CmykOverprintPage68Tests
{
    private const int OverlapX = 50;
    private const int OverlapY = 50;

    [Fact]
    public void PageLevelOverprintOpm1_LeavesBackdropKey()
    {
        // Backdrop (0,0,0,0.5) [K], source (0.8,0,0,0) [C] with overprint, OPM 1,
        // directly on the page (no group). C painted, M/Y/K zero → left at the
        // backdrop → (0.8,0,0,0.5) → RGB ≈ (26,128,128).
        (byte b, byte g, byte r, byte _) = OverlapPixel(overprint: true);
        g.Should().BeInRange(118, 138, "backdrop K preserved page-wide → G≈128");
        b.Should().BeInRange(118, 138);
        r.Should().BeLessThan(60);
    }

    [Fact]
    public void PageWithoutOverprint_KnocksOutAndStaysOnRgbPath()
    {
        // No overprint anywhere → the ordinary RGB page path. The source replaces
        // the backdrop → (0.8,0,0,0) → RGB ≈ (51,255,255).
        (byte b, byte g, byte r, byte _) = OverlapPixel(overprint: false);
        g.Should().BeGreaterThan(240);
        b.Should().BeGreaterThan(240);
        r.Should().BeLessThan(80);
    }

    private static (byte B, byte G, byte R, byte A) OverlapPixel(bool overprint)
    {
        using PdfDocument doc = PdfDocument.Open(new System.IO.MemoryStream(BuildPdf(overprint)), leaveOpen: false);
        PixelBuffer page = new PageRasterizer(doc.Objects, new RenderOptions { Dpi = 72 }).Rasterize(doc.Pages[0]);
        return page.GetPixelBgra(OverlapX, OverlapY);
    }

    private static byte[] BuildPdf(bool overprint)
    {
        string gsLine = overprint ? "/GS1 gs\n" : "";
        string text =
            "0 0 0 0.5 k\n10 10 60 60 re f\n"
            + gsLine
            + "0.8 0 0 0 k\n30 30 60 60 re f\n";
        byte[] content = System.Text.Encoding.ASCII.GetBytes(text);

        PdfDictionary cat = new PdfDictionary();
        cat.Set(PdfName.Type, PdfName.Catalog);
        cat.Set(PdfName.Pages, new PdfReference(new PdfObjectId(2, 0)));

        PdfDictionary pages = new PdfDictionary();
        pages.Set(PdfName.Type, PdfName.Pages);
        pages.Set(PdfName.Kids, new PdfArray(new PdfPrimitive[] { new PdfReference(new PdfObjectId(3, 0)) }));
        pages.Set(PdfName.Count, 1);

        PdfDictionary pageResources = new PdfDictionary();
        if (overprint)
        {
            PdfDictionary gs1 = new PdfDictionary();
            gs1.Set(PdfName.Intern("OP"), true);
            gs1.Set(PdfName.Intern("op"), true);
            gs1.Set(PdfName.Intern("OPM"), 1);
            PdfDictionary extGState = new PdfDictionary();
            extGState.Set(PdfName.Intern("GS1"), gs1);
            pageResources.Set(PdfName.Intern("ExtGState"), extGState);
        }

        PdfDictionary page = new PdfDictionary();
        page.Set(PdfName.Type, PdfName.Page);
        page.Set(PdfName.Parent, new PdfReference(new PdfObjectId(2, 0)));
        page.Set(PdfName.Intern("MediaBox"), new PdfArray(new PdfPrimitive[]
        {
            new PdfInteger(0), new PdfInteger(0), new PdfInteger(100), new PdfInteger(100),
        }));
        page.Set(PdfName.Resources, pageResources);
        page.Set(PdfName.Contents, new PdfReference(new PdfObjectId(4, 0)));

        PdfDictionary contentDict = new PdfDictionary();
        contentDict.Set(PdfName.Length, content.Length);

        List<PdfIndirectObject> objects = new List<PdfIndirectObject>
        {
            new PdfIndirectObject(new PdfObjectId(1, 0), cat),
            new PdfIndirectObject(new PdfObjectId(2, 0), pages),
            new PdfIndirectObject(new PdfObjectId(3, 0), page),
            new PdfIndirectObject(new PdfObjectId(4, 0), new PdfStream(contentDict, content)),
        };

        PdfDictionary trailer = new PdfDictionary();
        trailer.Set(PdfName.Root, new PdfReference(new PdfObjectId(1, 0)));

        using System.IO.MemoryStream ms = new System.IO.MemoryStream();
        Chuvadi.Pdf.IO.PdfWriter.Write(ms, objects, trailer);
        return ms.ToArray();
    }
}
