// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.37.0 — #68 cp39 (D-460). A transparency group painting under /AIS is
//        shape-engaged: its interior composites through a ShapeLayer that tracks
//        colour, alpha and shape separately, with opacity carried on each op
//        rather than folded into the colour. These exercise that path end to end
//        (RGB and CMYK channel counts) and pin the composited result.

using System.Collections.Generic;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Graphics;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Rendering.Tests;

public sealed class ShapeGroupAis68Tests
{
    [Fact]
    public void AisRgbGroup_TranslucentFills_CompositeCorrectly()
    {
        // Isolated RGB group, /AIS true, /ca 0.5, two non-overlapping fills:
        // red at user x[10,40] and blue at x[60,90]. Each is 50% over white →
        // red (255,128,128), blue (128,128,255).
        using PdfDocument doc = PdfDocument.Open(new System.IO.MemoryStream(BuildPdf(cmyk: false)), leaveOpen: false);
        PixelBuffer page = new PageRasterizer(doc.Objects, new RenderOptions { Dpi = 72 }).Rasterize(doc.Pages[0]);

        (byte rb, byte rg, byte rr, byte _) = page.GetPixelBgra(25, 50);
        rr.Should().BeInRange(251, 255);
        rg.Should().BeInRange(124, 132);
        rb.Should().BeInRange(124, 132);

        (byte bb, byte bg, byte br, byte _) = page.GetPixelBgra(75, 50);
        br.Should().BeInRange(124, 132);
        bg.Should().BeInRange(124, 132);
        bb.Should().BeInRange(251, 255);
    }

    [Fact]
    public void AisCmykGroup_TranslucentFills_CompositeCorrectly()
    {
        // Isolated /DeviceCMYK group, /AIS true, /ca 0.5: cyan (1,0,0,0)→RGB
        // (0,255,255) and magenta (0,1,0,0)→(255,0,255), each 50% over white →
        // cyan (128,255,255), magenta (255,128,255). Exercises the 4-channel
        // ShapeLayer with native CMYK carried through the translucent fill.
        using PdfDocument doc = PdfDocument.Open(new System.IO.MemoryStream(BuildPdf(cmyk: true)), leaveOpen: false);
        PixelBuffer page = new PageRasterizer(doc.Objects, new RenderOptions { Dpi = 72 }).Rasterize(doc.Pages[0]);

        (byte cb, byte cg, byte cr, byte _) = page.GetPixelBgra(25, 50);
        cr.Should().BeInRange(124, 132);
        cg.Should().BeInRange(251, 255);
        cb.Should().BeInRange(251, 255);

        (byte mb, byte mg, byte mr, byte _) = page.GetPixelBgra(75, 50);
        mr.Should().BeInRange(251, 255);
        mg.Should().BeInRange(124, 132);
        mb.Should().BeInRange(251, 255);
    }

    private static byte[] BuildPdf(bool cmyk)
    {
        byte[] content = System.Text.Encoding.ASCII.GetBytes("q /Fm0 Do Q\n");

        string colourA = cmyk ? "1 0 0 0 k" : "1 0 0 rg";
        string colourB = cmyk ? "0 1 0 0 k" : "0 0 1 rg";
        string formText =
            "/GS1 gs\n"
            + colourA + "\n10 10 30 80 re f\n"
            + colourB + "\n60 10 30 80 re f\n";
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

        PdfDictionary groupDict = new PdfDictionary();
        groupDict.Set(PdfName.Intern("S"), PdfName.Intern("Transparency"));
        groupDict.Set(PdfName.Intern("I"), true);
        if (cmyk)
        {
            groupDict.Set(PdfName.Intern("CS"), PdfName.Intern("DeviceCMYK"));
        }

        form.Set(PdfName.Intern("Group"), groupDict);

        PdfDictionary gs1 = new PdfDictionary();
        gs1.Set(PdfName.Intern("ca"), new PdfReal(0.5));
        gs1.Set(PdfName.Intern("AIS"), true);
        PdfDictionary extGState = new PdfDictionary();
        extGState.Set(PdfName.Intern("GS1"), gs1);
        PdfDictionary formResources = new PdfDictionary();
        formResources.Set(PdfName.Intern("ExtGState"), extGState);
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
