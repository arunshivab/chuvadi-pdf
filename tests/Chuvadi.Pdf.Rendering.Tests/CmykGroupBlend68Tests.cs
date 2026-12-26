// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.37.0 — #68 (D-457). An isolated transparency group whose blend
//        colour space is /DeviceCMYK composites its interior PER CMYK CHANNEL,
//        so a separable blend mode (Multiply, Darken) over an overlapping fill
//        gives the per-channel CMYK result — which differs sharply from doing
//        the same blend in RGB. These pin the CMYK-space result and prove it is
//        NOT the old RGB-blend output.

using System.Collections.Generic;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Graphics;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Rendering.Tests;

public sealed class CmykGroupBlend68Tests
{
    // The overlap pixel: both fills cover user (50,50); device Y flips on a
    // 100-point page, so device (50,50).
    private const int OverlapX = 50;
    private const int OverlapY = 50;

    [Fact]
    public void MultiplyInCmykGroup_BlendsPerChannel_NotInRgb()
    {
        // Backdrop fill (C,M,Y,K) = (0.8,0.2,0,0), opaque; source (0.5,0.6,0,0)
        // under Multiply. Per CMYK channel: C=0.8*0.5=0.40, M=0.2*0.6=0.12,
        // Y=0, K=0 → naive CMYK→RGB = (0.60, 0.88, 1.0) = (153, 224, 255).
        // The old RGB blend would instead give ~(26, 82, 255) — a different pixel.
        (byte b, byte g, byte r, byte _) = OverlapPixel("Multiply");
        r.Should().BeInRange(149, 157, "cyan·magenta per CMYK channel → R≈153");
        g.Should().BeInRange(220, 228, "per-channel CMYK → G≈224");
        b.Should().Be(255);
        r.Should().BeGreaterThan(120, "a per-channel CMYK blend, not the RGB blend (R≈26)");
    }

    [Fact]
    public void DarkenInCmykGroup_BlendsPerChannel()
    {
        // Darken per CMYK channel = min: C=min(0.8,0.5)=0.5, M=min(0.2,0.6)=0.2,
        // Y=0, K=0 → RGB = (0.5, 0.8, 1.0) = (128, 204, 255).
        (byte b, byte g, byte r, byte _) = OverlapPixel("Darken");
        r.Should().BeInRange(124, 132);
        g.Should().BeInRange(200, 208);
        b.Should().Be(255);
    }

    [Fact]
    public void NormalCmykGroup_ShowsOpaqueSourceColour_Unchanged()
    {
        // A Normal, opaque source replaces the backdrop: the overlap is just the
        // source (0.5,0.6,0,0) → RGB (0.5, 0.4, 1.0) = (128, 102, 255). This is
        // identical whether composited in CMYK or RGB, so a Normal CMYK group
        // is not distorted by the new path.
        (byte b, byte g, byte r, byte _) = OverlapPixel(null);
        r.Should().BeInRange(124, 132);
        g.Should().BeInRange(98, 106);
        b.Should().Be(255);
    }

    private static (byte B, byte G, byte R, byte A) OverlapPixel(string? blendMode)
    {
        using PdfDocument doc = PdfDocument.Open(new System.IO.MemoryStream(BuildPdf(blendMode)), leaveOpen: false);
        PixelBuffer page = new PageRasterizer(doc.Objects, new RenderOptions { Dpi = 72 }).Rasterize(doc.Pages[0]);
        return page.GetPixelBgra(OverlapX, OverlapY);
    }

    private static byte[] BuildPdf(string? blendMode)
    {
        // Page content: paint the form, which is an isolated /DeviceCMYK group.
        byte[] content = System.Text.Encoding.ASCII.GetBytes("q /Fm0 Do Q\n");

        // Form content: backdrop CMYK fill, then an overlapping CMYK fill under
        // the chosen blend mode (set through /GS1 when a mode is given).
        string gsLine = blendMode is null ? "" : "/GS1 gs\n";
        string formText =
            "0.8 0.2 0 0 k\n10 10 60 60 re f\n"
            + gsLine
            + "0.5 0.6 0 0 k\n30 30 60 60 re f\n";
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
        if (blendMode is not null)
        {
            PdfDictionary gs1 = new PdfDictionary();
            gs1.Set(PdfName.Intern("BM"), PdfName.Intern(blendMode));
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
