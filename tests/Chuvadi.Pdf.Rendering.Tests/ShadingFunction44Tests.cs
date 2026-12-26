// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.37.0 — shadings cp44 (D-463). A Type 1 (function-based) shading is
//        now rendered (it used to be skipped). The shading maps its 2-D /Domain
//        into page space by /Matrix and evaluates /Function per pixel. Here the
//        function is a Type 4 PostScript calculator that returns one input as a
//        gray level, over a domain scaled to the 100x100 page, so the page shows
//        a gray gradient. These pin the gradient and prove it renders.

using System.Collections.Generic;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Graphics;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Rendering.Tests;

public sealed class ShadingFunction44Tests
{
    [Fact]
    public void FunctionBasedShading_RendersGrayGradient()
    {
        PixelBuffer page = Render();

        // Sampled on the x=y diagonal, so the result is independent of which of
        // the two function inputs `pop` discards: domain (d, d) → gray d.
        // Device (50,50) → user (50,50) → domain (0.5,0.5) → gray 0.5 ≈ 128.
        (byte bMid, byte gMid, byte rMid, byte _) = page.GetPixelBgra(50, 50);
        rMid.Should().BeInRange(118, 138, "domain 0.5 → gray ≈ 128");
        gMid.Should().Be(rMid);
        bMid.Should().Be(rMid);

        // Device (20,80) → user (20,20) → domain (0.2,0.2) → gray ≈ 51 (darker).
        (byte _, byte _, byte rDark, byte _) = page.GetPixelBgra(20, 80);
        // Device (80,20) → user (80,80) → domain (0.8,0.8) → gray ≈ 204 (lighter).
        (byte _, byte _, byte rLight, byte _) = page.GetPixelBgra(80, 20);

        rDark.Should().BeLessThan(rMid, "a function-based gradient actually varies with position");
        rLight.Should().BeGreaterThan(rMid);
        rDark.Should().BeInRange(35, 67);
        rLight.Should().BeInRange(188, 220);
    }

    private static PixelBuffer Render()
    {
        using PdfDocument doc = PdfDocument.Open(new System.IO.MemoryStream(BuildPdf()), leaveOpen: false);
        return new PageRasterizer(doc.Objects, new RenderOptions { Dpi = 72 }).Rasterize(doc.Pages[0]);
    }

    private static byte[] BuildPdf()
    {
        byte[] content = System.Text.Encoding.ASCII.GetBytes("/Sh1 sh\n");

        // Type 4 PostScript calculator: two inputs (x y), discard the top, leave
        // one as the single output (a gray level).
        byte[] functionProgram = System.Text.Encoding.ASCII.GetBytes("{ pop }");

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

        // Type 1 (function-based) shading, domain [0 1 0 1] scaled to the page.
        PdfDictionary shading = new PdfDictionary();
        shading.Set(PdfName.Intern("ShadingType"), 1);
        shading.Set(PdfName.Intern("ColorSpace"), PdfName.Intern("DeviceGray"));
        shading.Set(PdfName.Intern("Domain"), new PdfArray(new PdfPrimitive[]
        {
            new PdfInteger(0), new PdfInteger(1), new PdfInteger(0), new PdfInteger(1),
        }));
        shading.Set(PdfName.Intern("Matrix"), new PdfArray(new PdfPrimitive[]
        {
            new PdfInteger(100), new PdfInteger(0), new PdfInteger(0), new PdfInteger(100), new PdfInteger(0), new PdfInteger(0),
        }));
        shading.Set(PdfName.Intern("Function"), new PdfReference(new PdfObjectId(6, 0)));

        PdfDictionary functionDict = new PdfDictionary();
        functionDict.Set(PdfName.Intern("FunctionType"), 4);
        functionDict.Set(PdfName.Intern("Domain"), new PdfArray(new PdfPrimitive[]
        {
            new PdfInteger(0), new PdfInteger(1), new PdfInteger(0), new PdfInteger(1),
        }));
        functionDict.Set(PdfName.Intern("Range"), new PdfArray(new PdfPrimitive[]
        {
            new PdfInteger(0), new PdfInteger(1),
        }));
        functionDict.Set(PdfName.Length, functionProgram.Length);

        List<PdfIndirectObject> objects = new List<PdfIndirectObject>
        {
            new PdfIndirectObject(new PdfObjectId(1, 0), cat),
            new PdfIndirectObject(new PdfObjectId(2, 0), pages),
            new PdfIndirectObject(new PdfObjectId(3, 0), page),
            new PdfIndirectObject(new PdfObjectId(4, 0), new PdfStream(contentDict, content)),
            new PdfIndirectObject(new PdfObjectId(5, 0), shading),
            new PdfIndirectObject(new PdfObjectId(6, 0), new PdfStream(functionDict, functionProgram)),
        };

        PdfDictionary trailer = new PdfDictionary();
        trailer.Set(PdfName.Root, new PdfReference(new PdfObjectId(1, 0)));

        using System.IO.MemoryStream ms = new System.IO.MemoryStream();
        Chuvadi.Pdf.IO.PdfWriter.Write(ms, objects, trailer);
        return ms.ToArray();
    }
}
