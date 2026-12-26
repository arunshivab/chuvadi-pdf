// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.37.0 — shadings cp46 (D-464). Type 6 (Coons) and Type 7 (tensor-product)
//        patch meshes now render (they used to be skipped). A single square patch
//        with straight, evenly-spaced boundary controls maps the unit square
//        affinely to [0,100]x[0,100], so the surface is flat and the four corner
//        colours (red, green, blue, white) blend bilinearly across it — these pin
//        each corner's colour and the gray centre.

using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Graphics;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Rendering.Tests;

public sealed class ShadingPatch46Tests
{
    // flag(0), 12 boundary points p1..p12 (x,y; 8-bit, decode [0 100]), then 4
    // corner colours c1..c4 (DeviceRGB 8-bit): p1 red, p4 green, p7 blue, p10 white.
    private static readonly byte[] CoonsMesh =
    {
        0x00,
        0, 0, 85, 0, 170, 0, 255, 0, 255, 85, 255, 170, 255, 255, 170, 255, 85, 255, 0, 255, 0, 170, 0, 85,
        255, 0, 0, 0, 255, 0, 0, 0, 255, 255, 255, 255,
    };

    // flag(0), 12 boundary points, then 4 interior points p13..p16 placed on the
    // uniform grid (so the bicubic is the same flat square), then 4 corner colours.
    private static readonly byte[] TensorMesh =
    {
        0x00,
        0, 0, 85, 0, 170, 0, 255, 0, 255, 85, 255, 170, 255, 255, 170, 255, 85, 255, 0, 255, 0, 170, 0, 85,
        85, 85, 170, 85, 170, 170, 85, 170,
        255, 0, 0, 0, 255, 0, 0, 0, 255, 255, 255, 255,
    };

    [Fact]
    public void CoonsPatchMesh_BlendsCornerColours()
    {
        AssertCornerBlend(Render(6, CoonsMesh));
    }

    [Fact]
    public void TensorPatchMesh_BlendsCornerColours()
    {
        AssertCornerBlend(Render(7, TensorMesh));
    }

    // Device (Y flipped on a 100-pt page): p1 red -> (0,100) bottom-left;
    // p4 green -> (100,100) bottom-right; p7 blue -> (100,0) top-right;
    // p10 white -> (0,0) top-left. Centre is their equal blend (~gray 127).
    private static void AssertCornerBlend(PixelBuffer page)
    {
        (byte bRed, byte gRed, byte rRed, byte _) = page.GetPixelBgra(6, 93);
        rRed.Should().BeGreaterThan(150, "near the red corner");
        gRed.Should().BeLessThan(90);
        bRed.Should().BeLessThan(90);

        (byte bGreen, byte gGreen, byte rGreen, byte _) = page.GetPixelBgra(93, 93);
        gGreen.Should().BeGreaterThan(150, "near the green corner");
        rGreen.Should().BeLessThan(90);
        bGreen.Should().BeLessThan(90);

        (byte bBlue, byte gBlue, byte rBlue, byte _) = page.GetPixelBgra(93, 6);
        bBlue.Should().BeGreaterThan(150, "near the blue corner");
        rBlue.Should().BeLessThan(90);
        gBlue.Should().BeLessThan(90);

        (byte bWhite, byte gWhite, byte rWhite, byte _) = page.GetPixelBgra(6, 6);
        rWhite.Should().BeGreaterThan(150, "near the white corner");
        gWhite.Should().BeGreaterThan(150);
        bWhite.Should().BeGreaterThan(150);

        (byte bMid, byte gMid, byte rMid, byte _) = page.GetPixelBgra(50, 50);
        rMid.Should().BeInRange(95, 160);
        gMid.Should().BeInRange(95, 160);
        bMid.Should().BeInRange(95, 160);
    }

    private static PixelBuffer Render(int shadingType, byte[] mesh)
    {
        using PdfDocument doc = PdfDocument.Open(new System.IO.MemoryStream(BuildPdf(shadingType, mesh)), leaveOpen: false);
        return new PageRasterizer(doc.Objects, new RenderOptions { Dpi = 72 }).Rasterize(doc.Pages[0]);
    }

    private static byte[] BuildPdf(int shadingType, byte[] mesh)
    {
        byte[] content = System.Text.Encoding.ASCII.GetBytes("/Sh1 sh\n");

        PdfDictionary cat = new PdfDictionary();
        cat.Set(PdfName.Type, PdfName.Catalog);
        cat.Set(PdfName.Pages, new PdfReference(new PdfObjectId(2, 0)));

        PdfDictionary pages = new PdfDictionary();
        pages.Set(PdfName.Type, PdfName.Pages);
        pages.Set(PdfName.Kids, new PdfArray(new PdfPrimitive[] { new PdfReference(new PdfObjectId(3, 0)) }));
        pages.Set(PdfName.Count, 1);

        PdfDictionary shadings = new PdfDictionary();
        shadings.Set(PdfName.Intern("Sh1"), new PdfReference(new PdfObjectId(5, 0)));
        PdfDictionary pageResources = new PdfDictionary();
        pageResources.Set(PdfName.Intern("Shading"), shadings);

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

        PdfDictionary shading = new PdfDictionary();
        shading.Set(PdfName.Intern("ShadingType"), shadingType);
        shading.Set(PdfName.Intern("ColorSpace"), PdfName.Intern("DeviceRGB"));
        shading.Set(PdfName.Intern("BitsPerCoordinate"), 8);
        shading.Set(PdfName.Intern("BitsPerComponent"), 8);
        shading.Set(PdfName.Intern("BitsPerFlag"), 8);
        shading.Set(PdfName.Intern("Decode"), new PdfArray(new PdfPrimitive[]
        {
            new PdfInteger(0), new PdfInteger(100), new PdfInteger(0), new PdfInteger(100),
            new PdfInteger(0), new PdfInteger(1), new PdfInteger(0), new PdfInteger(1), new PdfInteger(0), new PdfInteger(1),
        }));
        shading.Set(PdfName.Length, mesh.Length);

        System.Collections.Generic.List<PdfIndirectObject> objects = new System.Collections.Generic.List<PdfIndirectObject>
        {
            new PdfIndirectObject(new PdfObjectId(1, 0), cat),
            new PdfIndirectObject(new PdfObjectId(2, 0), pages),
            new PdfIndirectObject(new PdfObjectId(3, 0), page),
            new PdfIndirectObject(new PdfObjectId(4, 0), new PdfStream(contentDict, content)),
            new PdfIndirectObject(new PdfObjectId(5, 0), new PdfStream(shading, mesh)),
        };

        PdfDictionary trailer = new PdfDictionary();
        trailer.Set(PdfName.Root, new PdfReference(new PdfObjectId(1, 0)));

        using System.IO.MemoryStream ms = new System.IO.MemoryStream();
        Chuvadi.Pdf.IO.PdfWriter.Write(ms, objects, trailer);
        return ms.ToArray();
    }
}
