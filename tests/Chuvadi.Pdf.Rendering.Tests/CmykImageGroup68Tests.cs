// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.37.0 — #68 cp40 (D-461). A DeviceCMYK IMAGE inside an isolated
//        /DeviceCMYK transparency group deposits its NATIVE CMYK ink into the
//        group's CMYK accumulation buffer, instead of the old RGB round-trip
//        (decode CMYK->RGB, then RGB->CMYK at the group boundary). Under a
//        separable blend the two give sharply different pixels; these pin the
//        native-CMYK result and prove it is NOT the RGB round-trip.

using System.Collections.Generic;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Graphics;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Rendering.Tests;

public sealed class CmykImageGroup68Tests
{
    // The CMYK image is a uniform (0.502, 0.502, 0.502, 0.502) — byte 128 per
    // channel. Under the backdrop fill (0.8, 0.2, 0, 0) with Multiply, the
    // per-CMYK-channel product is C=0.8*0.502=0.40, M=0.2*0.502=0.10, Y=0, K=0,
    // whose naive CMYK->RGB is (0.60, 0.90, 1.0) = (153, 229, 255).
    //
    // The old RGB round-trip would instead convert the image to RGB (63,63,63),
    // back to CMYK (0,0,0,0.75), Multiply with the backdrop -> (0,0,0,0) = white
    // (255,255,255). So R near 153 (not 255) is the proof the native ink is used.
    private const int OverlapX = 50;
    private const int OverlapY = 50;

    // A device pixel covered by the image only. The image's device box is
    // x[30,90] y[10,70] (user (30,30)-(90,90), Y flipped on a 100-pt page); the
    // backdrop's is x[10,70] y[30,90]. Device (85,50) is inside the image and
    // outside the backdrop.
    private const int ImageOnlyX = 85;
    private const int ImageOnlyY = 50;

    [Fact]
    public void CmykImageInCmykGroup_Multiply_DepositsNativeCmyk_NotRgbRoundTrip()
    {
        (byte b, byte g, byte r, byte _) = PixelAt("Multiply", OverlapX, OverlapY);
        r.Should().BeInRange(145, 161, "native cyan·image per CMYK channel -> R≈153");
        g.Should().BeInRange(221, 237, "native magenta·image per CMYK channel -> G≈229");
        b.Should().Be(255);
        r.Should().BeLessThan(200, "a native-CMYK deposit, not the RGB round-trip (which gives white R=255)");
    }

    [Fact]
    public void CmykImageInNormalCmykGroup_RendersImageColour()
    {
        // Normal group, image only: the image's own colour at the boundary,
        // naive CMYK->RGB of (0.502,0.502,0.502,0.502) = (0.248,0.248,0.248) ≈ 63.
        (byte b, byte g, byte r, byte _) = PixelAt(null, ImageOnlyX, ImageOnlyY);
        r.Should().BeInRange(55, 71);
        g.Should().BeInRange(55, 71);
        b.Should().BeInRange(55, 71);
    }

    private static (byte B, byte G, byte R, byte A) PixelAt(string? blendMode, int x, int y)
    {
        using PdfDocument doc = PdfDocument.Open(new System.IO.MemoryStream(BuildPdf(blendMode)), leaveOpen: false);
        PixelBuffer page = new PageRasterizer(doc.Objects, new RenderOptions { Dpi = 72 }).Rasterize(doc.Pages[0]);
        return page.GetPixelBgra(x, y);
    }

    private static byte[] BuildPdf(string? blendMode)
    {
        byte[] content = System.Text.Encoding.ASCII.GetBytes("q /Fm0 Do Q\n");

        // Form content: a backdrop CMYK fill, then a CMYK image drawn over it
        // (through /GS1 when a blend mode is given), scaled into (30,30)-(90,90).
        string gsLine = blendMode is null ? "" : "/GS1 gs\n";
        string formText =
            "0.8 0.2 0 0 k\n10 10 60 60 re f\n"
            + gsLine
            + "q 60 0 0 60 30 30 cm /Im0 Do Q\n";
        byte[] formContent = System.Text.Encoding.ASCII.GetBytes(formText);

        // A 2x2 DeviceCMYK image, every channel 128 (= 0.502).
        byte[] imageData = new byte[2 * 2 * 4];
        for (int i = 0; i < imageData.Length; i++)
        {
            imageData[i] = 128;
        }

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

        PdfDictionary imageDict = new PdfDictionary();
        imageDict.Set(PdfName.Type, PdfName.Intern("XObject"));
        imageDict.Set(PdfName.Subtype, PdfName.Intern("Image"));
        imageDict.Set(PdfName.Intern("Width"), 2);
        imageDict.Set(PdfName.Intern("Height"), 2);
        imageDict.Set(PdfName.Intern("BitsPerComponent"), 8);
        imageDict.Set(PdfName.Intern("ColorSpace"), PdfName.Intern("DeviceCMYK"));
        imageDict.Set(PdfName.Length, imageData.Length);

        PdfDictionary formXObjects = new PdfDictionary();
        formXObjects.Set(PdfName.Intern("Im0"), new PdfReference(new PdfObjectId(6, 0)));
        PdfDictionary formResources = new PdfDictionary();
        formResources.Set(PdfName.Intern("XObject"), formXObjects);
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
            new PdfIndirectObject(new PdfObjectId(6, 0), new PdfStream(imageDict, imageData)),
        };

        PdfDictionary trailer = new PdfDictionary();
        trailer.Set(PdfName.Root, new PdfReference(new PdfObjectId(1, 0)));

        using System.IO.MemoryStream ms = new System.IO.MemoryStream();
        Chuvadi.Pdf.IO.PdfWriter.Write(ms, objects, trailer);
        return ms.ToArray();
    }
}
