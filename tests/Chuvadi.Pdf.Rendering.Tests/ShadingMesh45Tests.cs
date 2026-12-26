// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.37.0 — shadings cp45 (D-464). Type 4 (free-form Gouraud triangle mesh)
//        shadings now render (they used to be skipped). One triangle with red,
//        green and blue corners is Gouraud-filled; these pin the interpolation:
//        each corner shows its own colour and the centre is their blend.

using System.Collections.Generic;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Graphics;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Rendering.Tests;

public sealed class ShadingMesh45Tests
{
    [Fact]
    public void FreeFormTriangleMesh_GouraudInterpolates()
    {
        PixelBuffer page = Render();

        // Triangle page vertices: V0 red (10,10), V1 green (90,10), V2 blue (50,90).
        // Device (Y flipped on a 100-pt page): V0 (10,90), V1 (90,90), V2 (50,10).
        // Near each corner the vertex colour dominates.
        (byte bNearRed, byte gNearRed, byte rNearRed, byte _) = page.GetPixelBgra(18, 84);
        rNearRed.Should().BeGreaterThan(150, "near the red corner");
        gNearRed.Should().BeLessThan(90);
        bNearRed.Should().BeLessThan(90);

        (byte bNearGreen, byte gNearGreen, byte rNearGreen, byte _) = page.GetPixelBgra(82, 84);
        gNearGreen.Should().BeGreaterThan(150, "near the green corner");
        rNearGreen.Should().BeLessThan(90);
        bNearGreen.Should().BeLessThan(90);

        (byte bNearBlue, byte gNearBlue, byte rNearBlue, byte _) = page.GetPixelBgra(50, 16);
        bNearBlue.Should().BeGreaterThan(150, "near the blue corner");
        rNearBlue.Should().BeLessThan(90);
        gNearBlue.Should().BeLessThan(90);

        // Centroid ≈ device (50,63): barycentric (1/3,1/3,1/3) → each channel ≈ 85.
        (byte bMid, byte gMid, byte rMid, byte _) = page.GetPixelBgra(50, 63);
        rMid.Should().BeInRange(60, 110);
        gMid.Should().BeInRange(60, 110);
        bMid.Should().BeInRange(60, 110);
    }

    private static PixelBuffer Render()
    {
        using PdfDocument doc = PdfDocument.Open(new System.IO.MemoryStream(BuildPdf()), leaveOpen: false);
        return new PageRasterizer(doc.Objects, new RenderOptions { Dpi = 72 }).Rasterize(doc.Pages[0]);
    }

    private static byte[] BuildPdf()
    {
        byte[] content = System.Text.Encoding.ASCII.GetBytes("/Sh1 sh\n");

        // Type 4 mesh: per vertex flag(8) x(8) y(8) r(8) g(8) b(8), all byte-aligned.
        // Coords decode [0 100] over 8 bits: raw = round(coord * 255 / 100).
        // V0 (10,10) red; V1 (90,10) green; V2 (50,90) blue.
        byte[] mesh =
        {
            0x00, 0x1A, 0x1A, 0xFF, 0x00, 0x00, // flag0, (26,26)→(10,10), red
            0x00, 0xE6, 0x1A, 0x00, 0xFF, 0x00, // flag0, (230,26)→(90,10), green
            0x00, 0x80, 0xE6, 0x00, 0x00, 0xFF, // flag0, (128,230)→(50,90), blue
        };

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
        shading.Set(PdfName.Intern("ShadingType"), 4);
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

        List<PdfIndirectObject> objects = new List<PdfIndirectObject>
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
