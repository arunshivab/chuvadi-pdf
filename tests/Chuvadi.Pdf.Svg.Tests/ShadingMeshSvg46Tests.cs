// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §8.7.4.5.5–.8 — mesh shadings (types 4 to 7)
// PHASE: 3.37.0 — shadings cp47 (SH-A). A mesh shading painted via sh now renders
//        in SVG as flat-filled polygons (one per tessellated triangle), not a
//        skipped op. A Type 4 mesh of two solid-colour triangles yields those two
//        exact fills; a Type 6 Coons patch tessellates into many polygons.

using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.IO;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Svg.Tests;

public sealed class ShadingMeshSvg46Tests
{
    // Type 4 free-form mesh, two flag-0 triangles: v0..v2 solid red, v3..v5 solid
    // blue (each triangle's vertices share one colour, so its averaged fill is
    // that exact colour). Per vertex: flag(8) x(8) y(8) r(8) g(8) b(8), byte-aligned.
    private static readonly byte[] TwoTriangleMesh =
    {
        0x00, 26, 26, 255, 0, 0,
        0x00, 102, 26, 255, 0, 0,
        0x00, 64, 102, 255, 0, 0,
        0x00, 153, 26, 0, 0, 255,
        0x00, 230, 26, 0, 0, 255,
        0x00, 191, 102, 0, 0, 255,
    };

    // Type 6 Coons patch, flag 0: 12 boundary points then 4 corner colours
    // (red, green, blue, white) — tessellated into a grid of polygons.
    private static readonly byte[] CoonsMesh =
    {
        0x00,
        0, 0, 85, 0, 170, 0, 255, 0, 255, 85, 255, 170, 255, 255, 170, 255, 85, 255, 0, 255, 0, 170, 0, 85,
        255, 0, 0, 0, 255, 0, 0, 0, 255, 255, 255, 255,
    };

    [Fact]
    public void Type4Mesh_EmitsFlatPolygonsWithCornerColours()
    {
        using MemoryStream pdf = BuildMeshPdf(4, TwoTriangleMesh);
        using PdfDocument doc = PdfDocument.Open(pdf, leaveOpen: true);

        string svg = new SvgRenderer().RenderPage(doc, 0);

        svg.Should().NotContain("<linearGradient");
        svg.Should().NotContain("<radialGradient");
        svg.Should().Contain("fill=\"#ff0000\"", "the all-red triangle fills red");
        svg.Should().Contain("fill=\"#0000ff\"", "the all-blue triangle fills blue");
        Regex.Matches(svg, "<path ").Count.Should().BeGreaterThanOrEqualTo(2);
    }

    [Fact]
    public void Type6Patch_TessellatesIntoManyPolygons()
    {
        using MemoryStream pdf = BuildMeshPdf(6, CoonsMesh);
        using PdfDocument doc = PdfDocument.Open(pdf, leaveOpen: true);

        string svg = new SvgRenderer().RenderPage(doc, 0);

        svg.Should().NotContain("<linearGradient");
        // A 10x10 subdivision -> 200 triangles -> 200 polygon paths.
        Regex.Matches(svg, "<path ").Count.Should().BeGreaterThan(150);
    }

    private static MemoryStream BuildMeshPdf(int shadingType, byte[] mesh)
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

        MemoryStream ms = new MemoryStream();
        PdfWriter.Write(ms, objects, trailer);
        ms.Position = 0;
        return ms;
    }
}
