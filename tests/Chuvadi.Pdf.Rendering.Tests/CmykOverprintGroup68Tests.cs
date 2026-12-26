// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.37.0 — overprint cp42 (D-461/D-463). An overprinted fill (/op true,
//        /OPM 1) in an isolated /DeviceCMYK group leaves the colorants it does
//        not paint (here K) at the backdrop value, instead of knocking them out.
//        These pin the overprint result and prove it differs from the
//        non-overprint knockout.

using System.Collections.Generic;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Graphics;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Rendering.Tests;

public sealed class CmykOverprintGroup68Tests
{
    // Overlap of a backdrop fill (0,0,0,0.5) [K only] and a source fill
    // (0.8,0,0,0) [C only]. Device (50,50) is inside both.
    private const int OverlapX = 50;
    private const int OverlapY = 50;

    [Fact]
    public void OverprintOpm1_LeavesBackdropKey_NotKnockedOut()
    {
        // Overprint on, OPM 1: C painted (0.8), M/Y/K are zero in the source so
        // they are left at the backdrop → (0.8, 0, 0, 0.5). Naive CMYK→RGB =
        // ((0.2)(0.5), (1)(0.5), (1)(0.5)) = (0.1, 0.5, 0.5) = (26, 128, 128).
        (byte b, byte g, byte r, byte _) = OverlapPixel(overprint: true);
        g.Should().BeInRange(120, 136, "backdrop K=0.5 is preserved → G≈128");
        b.Should().BeInRange(120, 136, "backdrop K=0.5 is preserved → B≈128");
        r.Should().BeLessThan(60, "cyan 0.8 over K 0.5 → R≈26");
    }

    [Fact]
    public void NoOverprint_KnocksOutBackdropKey()
    {
        // No overprint: the source (0.8,0,0,0) replaces the backdrop → K=0.
        // RGB = ((0.2)(1), 1, 1) = (51, 255, 255). G/B jump to 255.
        (byte b, byte g, byte r, byte _) = OverlapPixel(overprint: false);
        g.Should().BeGreaterThan(240, "with K knocked out, G≈255");
        b.Should().BeGreaterThan(240, "with K knocked out, B≈255");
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
        byte[] content = System.Text.Encoding.ASCII.GetBytes("q /Fm0 Do Q\n");

        string gsLine = overprint ? "/GS1 gs\n" : "";
        string formText =
            "0 0 0 0.5 k\n10 10 60 60 re f\n"
            + gsLine
            + "0.8 0 0 0 k\n30 30 60 60 re f\n";
        byte[] formContent = System.Text.Encoding.ASCII.GetBytes(formText);

        PdfDictionary cat = new PdfDictionary();
        cat.Set(PdfName.Type, PdfName.Catalog);
        cat.Set(PdfName.Pages, new PdfReference(new PdfObjectId(2, 0)));

        PdfDictionary pages = new PdfDictionary();
        pages.Set(PdfName.Type, PdfName.Pages);
        pages.Set(PdfName.Kids, new PdfArray(new PdfPrimitive[] { new PdfReference(new PdfObjectId(3, 0)) }));
        pages.Set(PdfName.Count, 1);

        PdfDictionary xobjects = new PdfDictionary();
        xobjects.Set(PdfName.Intern("Fm0"), new PdfReference(new PdfObjectId(5, 0)));
        PdfDictionary pageResources = new PdfDictionary();
        pageResources.Set(PdfName.Intern("XObject"), xobjects);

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

        PdfDictionary form = new PdfDictionary();
        form.Set(PdfName.Type, PdfName.Intern("XObject"));
        form.Set(PdfName.Subtype, PdfName.Intern("Form"));
        form.Set(PdfName.Intern("FormType"), 1);
        form.Set(PdfName.Intern("BBox"), new PdfArray(new PdfPrimitive[]
        {
            new PdfInteger(0), new PdfInteger(0), new PdfInteger(100), new PdfInteger(100),
        }));

        PdfDictionary group = new PdfDictionary();
        group.Set(PdfName.Intern("S"), PdfName.Intern("Transparency"));
        group.Set(PdfName.Intern("I"), true);
        group.Set(PdfName.Intern("CS"), PdfName.Intern("DeviceCMYK"));
        form.Set(PdfName.Intern("Group"), group);

        PdfDictionary formResources = new PdfDictionary();
        if (overprint)
        {
            PdfDictionary gs1 = new PdfDictionary();
            gs1.Set(PdfName.Intern("OP"), true);
            gs1.Set(PdfName.Intern("op"), true);
            gs1.Set(PdfName.Intern("OPM"), 1);
            PdfDictionary extGState = new PdfDictionary();
            extGState.Set(PdfName.Intern("GS1"), gs1);
            formResources.Set(PdfName.Intern("ExtGState"), extGState);
        }

        form.Set(PdfName.Resources, formResources);
        form.Set(PdfName.Length, formContent.Length);

        List<PdfIndirectObject> objects = new List<PdfIndirectObject>
        {
            new PdfIndirectObject(new PdfObjectId(1, 0), cat),
            new PdfIndirectObject(new PdfObjectId(2, 0), pages),
            new PdfIndirectObject(new PdfObjectId(3, 0), page),
            new PdfIndirectObject(new PdfObjectId(4, 0), new PdfStream(contentDict, content)),
            new PdfIndirectObject(new PdfObjectId(5, 0), new PdfStream(form, formContent)),
        };

        PdfDictionary trailer = new PdfDictionary();
        trailer.Set(PdfName.Root, new PdfReference(new PdfObjectId(1, 0)));

        using System.IO.MemoryStream ms = new System.IO.MemoryStream();
        Chuvadi.Pdf.IO.PdfWriter.Write(ms, objects, trailer);
        return ms.ToArray();
    }
}
