// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.37.0 — D-453 / #79. A downscaled bilevel block scan keeps crisp
//        0/255 edges (the 3.35.0 "grey edge pixel vs Poppler" symptom no longer
//        reproduces — Chuvadi is the crisp one). This pins that output so it
//        cannot silently regress.

using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Graphics;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Rendering.Tests;

public sealed class BilevelDownscaleEdge70Tests
{
    [Fact]
    public void QuarterSizeBlockScan_HasCrispEdges()
    {
        // 200×200 1-bit image: black block [40,160) on white, drawn at 1/4 size
        // (50 pt) at (10,10) on a 120×120 page. The black block maps to device
        // x[20,50), and the page-flip puts it at device y[70,100).
        using PdfDocument doc = PdfDocument.Open(new MemoryStream(BuildPdf()), leaveOpen: false);
        PixelBuffer page = new PageRasterizer(doc.Objects, new RenderOptions { Dpi = 72 }).Rasterize(doc.Pages[0]);

        // A scanline through the middle of the block: every pixel is crisp black
        // or crisp white — no anti-aliased grey across the downscaled edge.
        const int y = 85;
        bool sawBlack = false;
        bool sawWhite = false;
        for (int x = 12; x < 58; x++)
        {
            (byte b, byte g, byte r, byte _) = page.GetPixelBgra(x, y);
            bool black = b == 0 && g == 0 && r == 0;
            bool white = b == 255 && g == 255 && r == 255;
            (black || white).Should().BeTrue($"pixel ({x},{y}) = ({b},{g},{r}) must be crisp black or white");
            sawBlack |= black;
            sawWhite |= white;
        }

        sawBlack.Should().BeTrue("the block is drawn");
        sawWhite.Should().BeTrue("the paper around the block is white");
    }

    private static byte[] BuildPdf()
    {
        const int w = 200;
        const int h = 200;
        int rowBytes = (w + 7) / 8;
        byte[] raw = new byte[rowBytes * h];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                bool black = x >= 40 && x < 160 && y >= 40 && y < 160;
                if (!black)
                {
                    raw[(y * rowBytes) + (x >> 3)] |= (byte)(0x80 >> (x & 7));
                }
            }
        }

        byte[] comp = Deflate(raw);
        byte[] content = System.Text.Encoding.ASCII.GetBytes("q 50 0 0 50 10 10 cm /Im0 Do Q\n");

        PdfDictionary cat = new PdfDictionary();
        cat.Set(PdfName.Type, PdfName.Catalog);
        cat.Set(PdfName.Pages, new PdfReference(new PdfObjectId(2, 0)));

        PdfDictionary pages = new PdfDictionary();
        pages.Set(PdfName.Type, PdfName.Intern("Pages"));
        pages.Set(PdfName.Kids, new PdfArray(new PdfPrimitive[] { new PdfReference(new PdfObjectId(3, 0)) }));
        pages.Set(PdfName.Count, 1);

        PdfDictionary xobjects = new PdfDictionary();
        xobjects.Set(PdfName.Intern("Im0"), new PdfReference(new PdfObjectId(5, 0)));
        PdfDictionary res = new PdfDictionary();
        res.Set(PdfName.Intern("XObject"), xobjects);

        PdfDictionary page = new PdfDictionary();
        page.Set(PdfName.Type, PdfName.Page);
        page.Set(PdfName.Parent, new PdfReference(new PdfObjectId(2, 0)));
        page.Set(PdfName.Intern("MediaBox"), new PdfArray(new PdfPrimitive[]
        {
            new PdfInteger(0), new PdfInteger(0), new PdfInteger(120), new PdfInteger(120),
        }));
        page.Set(PdfName.Intern("Resources"), res);
        page.Set(PdfName.Contents, new PdfReference(new PdfObjectId(4, 0)));

        PdfDictionary contentDict = new PdfDictionary();
        contentDict.Set(PdfName.Length, content.Length);

        PdfDictionary imgDict = new PdfDictionary();
        imgDict.Set(PdfName.Type, PdfName.Intern("XObject"));
        imgDict.Set(PdfName.Intern("Subtype"), PdfName.Intern("Image"));
        imgDict.Set(PdfName.Intern("Width"), w);
        imgDict.Set(PdfName.Intern("Height"), h);
        imgDict.Set(PdfName.Intern("ColorSpace"), PdfName.Intern("DeviceGray"));
        imgDict.Set(PdfName.Intern("BitsPerComponent"), 1);
        imgDict.Set(PdfName.Intern("Filter"), PdfName.Intern("FlateDecode"));
        imgDict.Set(PdfName.Length, comp.Length);

        List<PdfIndirectObject> objects = new List<PdfIndirectObject>
        {
            new PdfIndirectObject(new PdfObjectId(1, 0), cat),
            new PdfIndirectObject(new PdfObjectId(2, 0), pages),
            new PdfIndirectObject(new PdfObjectId(3, 0), page),
            new PdfIndirectObject(new PdfObjectId(4, 0), new PdfStream(contentDict, content)),
            new PdfIndirectObject(new PdfObjectId(5, 0), new PdfStream(imgDict, comp)),
        };

        PdfDictionary trailer = new PdfDictionary();
        trailer.Set(PdfName.Root, new PdfReference(new PdfObjectId(1, 0)));

        using MemoryStream ms = new MemoryStream();
        Chuvadi.Pdf.IO.PdfWriter.Write(ms, objects, trailer);
        return ms.ToArray();
    }

    private static byte[] Deflate(byte[] data)
    {
        using MemoryStream outMs = new MemoryStream();
        outMs.WriteByte(0x78);
        outMs.WriteByte(0x9C);
        using (DeflateStream deflate = new DeflateStream(outMs, CompressionLevel.Optimal, leaveOpen: true))
        {
            deflate.Write(data, 0, data.Length);
        }

        uint a = 1;
        uint b = 0;
        foreach (byte v in data)
        {
            a = (a + v) % 65521;
            b = (b + a) % 65521;
        }

        uint adler = (b << 16) | a;
        outMs.WriteByte((byte)(adler >> 24));
        outMs.WriteByte((byte)(adler >> 16));
        outMs.WriteByte((byte)(adler >> 8));
        outMs.WriteByte((byte)adler);
        return outMs.ToArray();
    }
}
