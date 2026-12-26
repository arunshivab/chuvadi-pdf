// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §8.6.5.5 (ICCBased); ICC.1:2022 mft2 A2B0 CLUT.
// PHASE: 3.37.0 — #61 cp1. A DeviceCMYK/ICC-CMYK VECTOR fill now converts to RGB
//        through the ICC engine (as CMYK images already do), not the naive
//        (1-C)(1-K) math. The synthetic CMYK profile maps K=0 -> Lab(50,0,0) mid-
//        gray, so a CMYK (0,0,0,0) fill through an ICCBased /N 4 space renders gray,
//        while a plain DeviceCMYK (0,0,0,0) fill (no profile) stays naive white.

using System;
using System.Collections.Generic;
using Chuvadi.Pdf.Content;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Graphics;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Rendering.Tests;

public sealed class IccVectorCmyk61Tests
{
    [Fact]
    public void IccBasedCmykFill_ConvertsThroughProfile_NotNaiveMath()
    {
        PixelBuffer page = Render(BuildPdf(iccCmyk: true));

        // Naive (1-C)(1-K) for CMYK (0,0,0,0) is white; the profile maps K=0 to
        // Lab(50,0,0), a neutral mid-gray well away from white.
        (byte b, byte g, byte r, byte _) = page.GetPixelBgra(50, 50);
        r.Should().BeLessThan(210, "the ICC profile shifts CMYK white to mid-gray, not naive white");
        r.Should().BeInRange(70, 175);
        g.Should().BeCloseTo(r, 18, "the profiled colour is neutral gray");
        b.Should().BeCloseTo(r, 18);
    }

    [Fact]
    public void DeviceCmykFill_WithNoProfile_StaysNaiveWhite()
    {
        PixelBuffer page = Render(BuildPdf(iccCmyk: false));

        // DeviceCMYK with no output intent keeps the naive path: (0,0,0,0) -> white.
        (byte b, byte g, byte r, byte _) = page.GetPixelBgra(50, 50);
        r.Should().BeGreaterThan(245);
        g.Should().BeGreaterThan(245);
        b.Should().BeGreaterThan(245);
    }

    [Fact]
    public void DeviceCmykFill_WithCmykOutputIntent_ConvertsThroughProfile()
    {
        byte[] pdf = BuildOutputIntentPdf();
        using PdfDocument doc = PdfDocument.Open(new System.IO.MemoryStream(pdf), leaveOpen: false);

        // PdfDocument resolves its CMYK output-intent profile (document layer)...
        PdfStream? profile = doc.CmykOutputIntentProfile;
        profile.Should().NotBeNull("the document declares a CMYK output intent");

        // ...and it resolves to a usable ICC CMYK space (content layer).
        ResolvedColorSpace? space = OutputIntentCmyk.Resolve(profile, doc.Objects);
        space.Should().NotBeNull();

        // A plain DeviceCMYK (0,0,0,0) `k` fill now converts through the output
        // intent (K=0 -> mid-gray), not naive white.
        PixelBuffer page = new PageRasterizer(doc.Objects, new RenderOptions { Dpi = 72, CmykOutputIntent = space }).Rasterize(doc.Pages[0]);
        (byte b, byte g, byte r, byte _) = page.GetPixelBgra(50, 50);
        r.Should().BeLessThan(210, "the output-intent profile shifts CMYK white to mid-gray");
        r.Should().BeInRange(70, 175);
        g.Should().BeCloseTo(r, 18);
        b.Should().BeCloseTo(r, 18);

        // With no output intent set, the same DeviceCMYK fill stays naive white.
        PixelBuffer naive = new PageRasterizer(doc.Objects, new RenderOptions { Dpi = 72 }).Rasterize(doc.Pages[0]);
        (byte nb, byte ng, byte nr, byte _) = naive.GetPixelBgra(50, 50);
        nr.Should().BeGreaterThan(245);
        ng.Should().BeGreaterThan(245);
        nb.Should().BeGreaterThan(245);
    }

    [Fact]
    public void CmykAxialShading_WithOutputIntent_StopsConvertThroughProfile()
    {
        using PdfDocument doc = PdfDocument.Open(new System.IO.MemoryStream(BuildAxialShadingPdf()), leaveOpen: false);
        ResolvedColorSpace? space = OutputIntentCmyk.Resolve(doc.CmykOutputIntentProfile, doc.Objects);
        space.Should().NotBeNull();

        // A DeviceCMYK axial shading constant at (0,0,0,0): naive stops are white;
        // through the output intent (K=0 -> Lab(50,0,0)) they are mid-grey.
        PixelBuffer withIntent = new PageRasterizer(doc.Objects, new RenderOptions { Dpi = 72, CmykOutputIntent = space }).Rasterize(doc.Pages[0]);
        (byte b, byte g, byte r, byte _) = withIntent.GetPixelBgra(50, 50);
        r.Should().BeLessThan(210, "the output intent shifts the CMYK-white stops to grey");
        r.Should().BeInRange(70, 175);
        g.Should().BeCloseTo(r, 18);
        b.Should().BeCloseTo(r, 18);

        // With no output intent the same shading's stops stay naive white.
        PixelBuffer naive = new PageRasterizer(doc.Objects, new RenderOptions { Dpi = 72 }).Rasterize(doc.Pages[0]);
        (byte nb, byte ng, byte nr, byte _) = naive.GetPixelBgra(50, 50);
        nr.Should().BeGreaterThan(245);
        ng.Should().BeGreaterThan(245);
        nb.Should().BeGreaterThan(245);
    }

    private static PixelBuffer Render(byte[] pdf)
    {
        using PdfDocument doc = PdfDocument.Open(new System.IO.MemoryStream(pdf), leaveOpen: false);
        return new PageRasterizer(doc.Objects, new RenderOptions { Dpi = 72 }).Rasterize(doc.Pages[0]);
    }

    // A DeviceCMYK type-2 axial shading constant at CMYK (0,0,0,0), painted over
    // the page with sh, in a document declaring the synthetic CMYK output intent.
    private static byte[] BuildAxialShadingPdf()
    {
        byte[] content = System.Text.Encoding.ASCII.GetBytes("/Sh1 sh\n");
        byte[] profile = BuildCmykLutProfile();

        PdfDictionary function = new PdfDictionary();
        function.Set(PdfName.Intern("FunctionType"), 2);
        function.Set(PdfName.Intern("Domain"), new PdfArray(new PdfPrimitive[] { new PdfInteger(0), new PdfInteger(1) }));
        function.Set(PdfName.Intern("C0"), new PdfArray(new PdfPrimitive[] { new PdfInteger(0), new PdfInteger(0), new PdfInteger(0), new PdfInteger(0) }));
        function.Set(PdfName.Intern("C1"), new PdfArray(new PdfPrimitive[] { new PdfInteger(0), new PdfInteger(0), new PdfInteger(0), new PdfInteger(0) }));
        function.Set(PdfName.Intern("N"), 1);

        PdfDictionary shading = new PdfDictionary();
        shading.Set(PdfName.Intern("ShadingType"), 2);
        shading.Set(PdfName.Intern("ColorSpace"), PdfName.Intern("DeviceCMYK"));
        shading.Set(PdfName.Intern("Coords"), new PdfArray(new PdfPrimitive[]
        {
            new PdfInteger(0), new PdfInteger(0), new PdfInteger(100), new PdfInteger(0),
        }));
        shading.Set(PdfName.Intern("Function"), function);
        shading.Set(PdfName.Intern("Extend"), new PdfArray(new PdfPrimitive[] { PdfBoolean.True, PdfBoolean.True }));

        PdfDictionary shadings = new PdfDictionary();
        shadings.Set(PdfName.Intern("Sh1"), new PdfReference(new PdfObjectId(7, 0)));
        PdfDictionary resources = new PdfDictionary();
        resources.Set(PdfName.Intern("Shading"), shadings);

        PdfDictionary intent = new PdfDictionary();
        intent.Set(PdfName.Type, PdfName.Intern("OutputIntent"));
        intent.Set(PdfName.Intern("S"), PdfName.Intern("GTS_PDFA1"));
        intent.Set(PdfName.Intern("DestOutputProfile"), new PdfReference(new PdfObjectId(6, 0)));

        PdfDictionary cat = new PdfDictionary();
        cat.Set(PdfName.Type, PdfName.Catalog);
        cat.Set(PdfName.Pages, new PdfReference(new PdfObjectId(2, 0)));
        cat.Set(PdfName.Intern("OutputIntents"), new PdfArray(new PdfPrimitive[] { intent }));

        PdfDictionary pages = new PdfDictionary();
        pages.Set(PdfName.Type, PdfName.Pages);
        pages.Set(PdfName.Kids, new PdfArray(new PdfPrimitive[] { new PdfReference(new PdfObjectId(3, 0)) }));
        pages.Set(PdfName.Count, 1);

        PdfDictionary page = new PdfDictionary();
        page.Set(PdfName.Type, PdfName.Page);
        page.Set(PdfName.Parent, new PdfReference(new PdfObjectId(2, 0)));
        page.Set(PdfName.Intern("MediaBox"), new PdfArray(new PdfPrimitive[]
        {
            new PdfInteger(0), new PdfInteger(0), new PdfInteger(100), new PdfInteger(100),
        }));
        page.Set(PdfName.Resources, resources);
        page.Set(PdfName.Contents, new PdfReference(new PdfObjectId(4, 0)));

        PdfDictionary contentDict = new PdfDictionary();
        contentDict.Set(PdfName.Length, content.Length);

        PdfDictionary iccDict = new PdfDictionary();
        iccDict.Set(PdfName.Intern("N"), 4);
        iccDict.Set(PdfName.Length, profile.Length);

        List<PdfIndirectObject> objects = new List<PdfIndirectObject>
        {
            new PdfIndirectObject(new PdfObjectId(1, 0), cat),
            new PdfIndirectObject(new PdfObjectId(2, 0), pages),
            new PdfIndirectObject(new PdfObjectId(3, 0), page),
            new PdfIndirectObject(new PdfObjectId(4, 0), new PdfStream(contentDict, content)),
            new PdfIndirectObject(new PdfObjectId(6, 0), new PdfStream(iccDict, profile)),
            new PdfIndirectObject(new PdfObjectId(7, 0), shading),
        };

        PdfDictionary trailer = new PdfDictionary();
        trailer.Set(PdfName.Root, new PdfReference(new PdfObjectId(1, 0)));

        using System.IO.MemoryStream ms = new System.IO.MemoryStream();
        Chuvadi.Pdf.IO.PdfWriter.Write(ms, objects, trailer);
        return ms.ToArray();
    }

    // A PDF whose Catalog declares a CMYK output intent (DestOutputProfile = the
    // synthetic CMYK profile) and whose page fills a rect with DeviceCMYK via k.
    private static byte[] BuildOutputIntentPdf()
    {
        byte[] content = System.Text.Encoding.ASCII.GetBytes("0 0 0 0 k 10 10 80 80 re f\n");
        byte[] profile = BuildCmykLutProfile();

        PdfDictionary intent = new PdfDictionary();
        intent.Set(PdfName.Type, PdfName.Intern("OutputIntent"));
        intent.Set(PdfName.Intern("S"), PdfName.Intern("GTS_PDFA1"));
        intent.Set(PdfName.Intern("DestOutputProfile"), new PdfReference(new PdfObjectId(6, 0)));

        PdfDictionary cat = new PdfDictionary();
        cat.Set(PdfName.Type, PdfName.Catalog);
        cat.Set(PdfName.Pages, new PdfReference(new PdfObjectId(2, 0)));
        cat.Set(PdfName.Intern("OutputIntents"), new PdfArray(new PdfPrimitive[] { intent }));

        PdfDictionary pages = new PdfDictionary();
        pages.Set(PdfName.Type, PdfName.Pages);
        pages.Set(PdfName.Kids, new PdfArray(new PdfPrimitive[] { new PdfReference(new PdfObjectId(3, 0)) }));
        pages.Set(PdfName.Count, 1);

        PdfDictionary page = new PdfDictionary();
        page.Set(PdfName.Type, PdfName.Page);
        page.Set(PdfName.Parent, new PdfReference(new PdfObjectId(2, 0)));
        page.Set(PdfName.Intern("MediaBox"), new PdfArray(new PdfPrimitive[]
        {
            new PdfInteger(0), new PdfInteger(0), new PdfInteger(100), new PdfInteger(100),
        }));
        page.Set(PdfName.Resources, new PdfDictionary());
        page.Set(PdfName.Contents, new PdfReference(new PdfObjectId(4, 0)));

        PdfDictionary contentDict = new PdfDictionary();
        contentDict.Set(PdfName.Length, content.Length);

        PdfDictionary iccDict = new PdfDictionary();
        iccDict.Set(PdfName.Intern("N"), 4);
        iccDict.Set(PdfName.Length, profile.Length);

        List<PdfIndirectObject> objects = new List<PdfIndirectObject>
        {
            new PdfIndirectObject(new PdfObjectId(1, 0), cat),
            new PdfIndirectObject(new PdfObjectId(2, 0), pages),
            new PdfIndirectObject(new PdfObjectId(3, 0), page),
            new PdfIndirectObject(new PdfObjectId(4, 0), new PdfStream(contentDict, content)),
            new PdfIndirectObject(new PdfObjectId(6, 0), new PdfStream(iccDict, profile)),
        };

        PdfDictionary trailer = new PdfDictionary();
        trailer.Set(PdfName.Root, new PdfReference(new PdfObjectId(1, 0)));

        using System.IO.MemoryStream ms = new System.IO.MemoryStream();
        Chuvadi.Pdf.IO.PdfWriter.Write(ms, objects, trailer);
        return ms.ToArray();
    }

    private static byte[] BuildPdf(bool iccCmyk)
    {
        // CMYK (0,0,0,0) fill of a centred rect, either through an ICCBased /N 4
        // colour space (iccCmyk) or plain DeviceCMYK via the k operator.
        byte[] content = System.Text.Encoding.ASCII.GetBytes(
            iccCmyk ? "/CS0 cs 0 0 0 0 scn 10 10 80 80 re f\n" : "0 0 0 0 k 10 10 80 80 re f\n");

        PdfDictionary cat = new PdfDictionary();
        cat.Set(PdfName.Type, PdfName.Catalog);
        cat.Set(PdfName.Pages, new PdfReference(new PdfObjectId(2, 0)));

        PdfDictionary pages = new PdfDictionary();
        pages.Set(PdfName.Type, PdfName.Pages);
        pages.Set(PdfName.Kids, new PdfArray(new PdfPrimitive[] { new PdfReference(new PdfObjectId(3, 0)) }));
        pages.Set(PdfName.Count, 1);

        PdfDictionary pageResources = new PdfDictionary();
        if (iccCmyk)
        {
            PdfDictionary spaces = new PdfDictionary();
            spaces.Set(PdfName.Intern("CS0"), new PdfArray(new PdfPrimitive[]
            {
                PdfName.Intern("ICCBased"), new PdfReference(new PdfObjectId(6, 0)),
            }));
            pageResources.Set(PdfName.Intern("ColorSpace"), spaces);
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

        if (iccCmyk)
        {
            byte[] profile = BuildCmykLutProfile();
            PdfDictionary iccDict = new PdfDictionary();
            iccDict.Set(PdfName.Intern("N"), 4);
            iccDict.Set(PdfName.Length, profile.Length);
            objects.Add(new PdfIndirectObject(new PdfObjectId(6, 0), new PdfStream(iccDict, profile)));
        }

        PdfDictionary trailer = new PdfDictionary();
        trailer.Set(PdfName.Root, new PdfReference(new PdfObjectId(1, 0)));

        using System.IO.MemoryStream ms = new System.IO.MemoryStream();
        Chuvadi.Pdf.IO.PdfWriter.Write(ms, objects, trailer);
        return ms.ToArray();
    }

    // A minimal CMYK->Lab profile with an mft2 (lut16Type) A2B0 tag: a 2-per-axis
    // CLUT whose node depends only on the K bit — K=0 -> Lab(50,0,0) grey, K=1 ->
    // Lab(0,0,0) black. Identity input/output tables and matrix.
    private static byte[] BuildCmykLutProfile()
    {
        const int header = 128;
        const int tagCount = 1;
        int bodyStart = header + 4 + (tagCount * 12);
        bodyStart = (bodyStart + 3) & ~3;

        const int inputChannels = 4;
        const int outputChannels = 3;
        const int grid = 2;
        const int entries = 2;
        int nodes = 1 << inputChannels;

        int matrixOff = bodyStart + 12;
        int inTableOff = bodyStart + 52;
        int inTableBytes = inputChannels * entries * 2;
        int clutOff = inTableOff + inTableBytes;
        int clutBytes = nodes * outputChannels * 2;
        int outTableOff = clutOff + clutBytes;
        int outTableBytes = outputChannels * entries * 2;
        int bodyEnd = outTableOff + outTableBytes;

        byte[] d = new byte[bodyEnd];

        WriteAscii(d, 16, "CMYK");
        WriteAscii(d, 20, "Lab ");
        WriteAscii(d, 36, "acsp");

        WriteU32(d, header, tagCount);
        WriteAscii(d, header + 4, "A2B0");
        WriteU32(d, header + 8, bodyStart);
        WriteU32(d, header + 12, bodyEnd - bodyStart);

        WriteAscii(d, bodyStart, "mft2");
        d[bodyStart + 8] = inputChannels;
        d[bodyStart + 9] = outputChannels;
        d[bodyStart + 10] = grid;

        for (int k = 0; k < 9; k++)
        {
            WriteU32(d, matrixOff + (k * 4), k % 4 == 0 ? 0x00010000 : 0);
        }

        WriteU16(d, bodyStart + 48, entries);
        WriteU16(d, bodyStart + 50, entries);

        for (int c = 0; c < inputChannels; c++)
        {
            int baseOff = inTableOff + (c * entries * 2);
            WriteU16(d, baseOff, 0);
            WriteU16(d, baseOff + 2, 65535);
        }

        (int L, int A, int B) black = LegacyLab(0.0, 0.0, 0.0);
        (int L, int A, int B) greyLab = LegacyLab(50.0, 0.0, 0.0);
        for (int node = 0; node < nodes; node++)
        {
            bool kOn = (node & 1) == 1;
            (int L, int A, int B) lab = kOn ? black : greyLab;
            int off = clutOff + (node * outputChannels * 2);
            WriteU16(d, off, lab.L);
            WriteU16(d, off + 2, lab.A);
            WriteU16(d, off + 4, lab.B);
        }

        for (int c = 0; c < outputChannels; c++)
        {
            int baseOff = outTableOff + (c * entries * 2);
            WriteU16(d, baseOff, 0);
            WriteU16(d, baseOff + 2, 65535);
        }

        return d;
    }

    private static (int L, int A, int B) LegacyLab(double l, double a, double b)
    {
        int el = Math.Clamp((int)Math.Round(l * 65280.0 / 100.0), 0, 65535);
        int ea = Math.Clamp((int)Math.Round((a + 128.0) * 256.0), 0, 65535);
        int eb = Math.Clamp((int)Math.Round((b + 128.0) * 256.0), 0, 65535);
        return (el, ea, eb);
    }

    private static void WriteAscii(byte[] d, int off, string s)
    {
        for (int i = 0; i < s.Length; i++)
        {
            d[off + i] = (byte)s[i];
        }
    }

    private static void WriteU32(byte[] d, int off, long v)
    {
        d[off] = (byte)(v >> 24);
        d[off + 1] = (byte)(v >> 16);
        d[off + 2] = (byte)(v >> 8);
        d[off + 3] = (byte)v;
    }

    private static void WriteU16(byte[] d, int off, int v)
    {
        d[off] = (byte)(v >> 8);
        d[off + 1] = (byte)v;
    }
}
