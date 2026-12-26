// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.37.0 — #68 cp39c (D-460). An isolated knockout group composites
//        through the shape channel: a later object REPLACES an earlier one by
//        its shape (PDF §11.4.6), not by blending. Here in a /DeviceCMYK group,
//        so the replacement happens in CMYK. The overlap shows the second fill
//        outright — unlike the cp38 non-knockout case, where it is a per-channel
//        CMYK blend.

using System.Collections.Generic;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Graphics;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Rendering.Tests;

public sealed class ShapeKnockout68Tests
{
    [Fact]
    public void CmykKnockout_LaterObjectReplacesEarlierByShape()
    {
        using PdfDocument doc = PdfDocument.Open(new System.IO.MemoryStream(BuildPdf()), leaveOpen: false);
        PixelBuffer page = new PageRasterizer(doc.Objects, new RenderOptions { Dpi = 72 }).Rasterize(doc.Pages[0]);

        // Cyan fill [10,70], magenta fill [30,90], both opaque, isolated knockout.
        // Overlap [30,70]: the magenta (later) replaces the cyan entirely →
        // magenta (0,1,0,0) → RGB (255,0,255). NOT the cp38 Multiply result.
        (byte ob, byte og, byte or, byte _) = page.GetPixelBgra(50, 50);
        or.Should().BeInRange(251, 255);
        og.Should().BeInRange(0, 4);
        ob.Should().BeInRange(251, 255);

        // Cyan-only region x[10,30]: cyan (1,0,0,0) → RGB (0,255,255).
        (byte cb, byte cg, byte cr, byte _) = page.GetPixelBgra(20, 50);
        cr.Should().BeInRange(0, 4);
        cg.Should().BeInRange(251, 255);
        cb.Should().BeInRange(251, 255);

        // Magenta-only region x[70,90]: magenta (255,0,255).
        (byte mb, byte mg, byte mr, byte _) = page.GetPixelBgra(80, 50);
        mr.Should().BeInRange(251, 255);
        mg.Should().BeInRange(0, 4);
        mb.Should().BeInRange(251, 255);
    }

    private static byte[] BuildPdf()
    {
        byte[] content = System.Text.Encoding.ASCII.GetBytes("q /Fm0 Do Q\n");
        byte[] formContent = System.Text.Encoding.ASCII.GetBytes(
            "1 0 0 0 k\n10 10 60 60 re f\n0 1 0 0 k\n30 30 60 60 re f\n");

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
        groupDict.Set(PdfName.Intern("K"), true);
        groupDict.Set(PdfName.Intern("I"), true);
        groupDict.Set(PdfName.Intern("CS"), PdfName.Intern("DeviceCMYK"));
        form.Set(PdfName.Intern("Group"), groupDict);
        form.Set(PdfName.Resources, new PdfDictionary());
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
