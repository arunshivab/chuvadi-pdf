// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §8.9.5 (image XObjects), §8.9.5.2 (Decode)
// PHASE: 3.37.0 (D-488.1) — the SVG image encoder draws every image the raster
//        route can draw. Before D-488.1, ImageEncoder dropped any image whose
//        BitsPerComponent was not 8 (a 1-bpc bilevel JBIG2/CCITT image among
//        them) by returning null, and SvgRenderer skipped it silently. Now a
//        non-8-bpc image is decoded through the shared raster decoder
//        (ImageDecoding) and embedded as a PNG, and a truly un-encodable image
//        is reported through OnWarning rather than dropped.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.IO;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Svg.Tests;

public sealed class SvgBilevelImage488Tests
{
    // One scanline of eight 1-bpc DeviceGray samples: 0xAA = 1010 1010.
    // With no /Decode, sample 1 is white (255) and sample 0 is black (0),
    // so the row is W B W B W B W B — both colours present, never blank.
    private static readonly byte[] OneBitRow = { 0xAA };

    [Fact]
    public void BilevelImage_EmbedsAsNonBlankPng()
    {
        string svg = RenderBilevel(out List<PdfWarning> warnings);

        svg.Should().Contain("<image", "a 1-bpc bilevel image must be drawn, not dropped");
        Match match = Regex.Match(svg, "data:image/png;base64,([A-Za-z0-9+/=]+)");
        match.Success.Should().BeTrue("the bilevel image embeds as a PNG data URL");

        byte[] png = Convert.FromBase64String(match.Groups[1].Value);
        ReadBigEndian32(png, 16).Should().Be(8, "the image is 8 pixels wide");
        ReadBigEndian32(png, 20).Should().Be(1, "the image is 1 pixel tall");

        byte[] row = FirstRow(png, 8 * 4);
        bool hasBlack = false;
        bool hasWhite = false;
        for (int x = 0; x < 8; x++)
        {
            int luma = row[x * 4];
            if (luma == 0) { hasBlack = true; }
            if (luma == 255) { hasWhite = true; }
        }

        hasBlack.Should().BeTrue("the bilevel pattern has black pixels");
        hasWhite.Should().BeTrue("the bilevel pattern has white pixels — the PNG is not blank");
        warnings.Should().BeEmpty("a drawable bilevel image raises no warning");
    }

    private static string RenderBilevel(out List<PdfWarning> warnings)
    {
        PdfDictionary image = new PdfDictionary();
        image.Set(PdfName.Type, PdfName.Intern("XObject"));
        image.Set(PdfName.Intern("Subtype"), PdfName.Intern("Image"));
        image.Set(PdfName.Intern("Width"), 8);
        image.Set(PdfName.Intern("Height"), 1);
        image.Set(PdfName.Intern("BitsPerComponent"), 1);
        image.Set(PdfName.Intern("ColorSpace"), PdfName.Intern("DeviceGray"));
        image.Set(PdfName.Length, OneBitRow.Length);

        PdfDictionary xobjects = new PdfDictionary();
        xobjects.Set(PdfName.Intern("Im0"), new PdfReference(5, 0));
        PdfDictionary resources = new PdfDictionary();
        resources.Set(PdfName.Intern("XObject"), xobjects);

        PdfDictionary catalog = new PdfDictionary();
        catalog.Set(PdfName.Type, PdfName.Catalog);
        catalog.Set(PdfName.Pages, new PdfReference(2, 0));
        PdfDictionary pages = new PdfDictionary();
        pages.Set(PdfName.Type, PdfName.Pages);
        pages.Set(PdfName.Kids, new PdfArray(new PdfPrimitive[] { new PdfReference(3, 0) }));
        pages.Set(PdfName.Count, 1);
        PdfDictionary page = new PdfDictionary();
        page.Set(PdfName.Type, PdfName.Page);
        page.Set(PdfName.Parent, new PdfReference(2, 0));
        page.Set(PdfName.MediaBox, new PdfArray(new PdfPrimitive[] { new PdfInteger(0), new PdfInteger(0), new PdfInteger(200), new PdfInteger(200) }));
        page.Set(PdfName.Intern("Resources"), resources);
        page.Set(PdfName.Contents, new PdfReference(4, 0));
        byte[] content = Encoding.ASCII.GetBytes("q 200 0 0 200 0 0 cm /Im0 Do Q");
        PdfDictionary contentDict = new PdfDictionary();
        contentDict.Set(PdfName.Length, content.Length);

        List<PdfIndirectObject> objects = new List<PdfIndirectObject>
        {
            new PdfIndirectObject(new PdfObjectId(1, 0), catalog),
            new PdfIndirectObject(new PdfObjectId(2, 0), pages),
            new PdfIndirectObject(new PdfObjectId(3, 0), page),
            new PdfIndirectObject(new PdfObjectId(4, 0), new PdfStream(contentDict, content)),
            new PdfIndirectObject(new PdfObjectId(5, 0), new PdfStream(image, OneBitRow)),
        };
        PdfDictionary trailer = new PdfDictionary();
        trailer.Set(PdfName.Root, new PdfReference(1, 0));
        MemoryStream output = new MemoryStream();
        PdfWriter.Write(output, objects, trailer);
        output.Position = 0;

        List<PdfWarning> collected = new List<PdfWarning>();
        using PdfDocument doc = PdfDocument.Open(output, new PdfOpenOptions { OnWarning = collected.Add });
        string svg = new SvgRenderer().RenderPage(doc, 0);
        warnings = collected;
        return svg;
    }

    // The first row of an 8-bit PNG, undoing the per-row filter. The first row
    // has no row above it, so Up and Paeth reduce to the Sub/None cases.
    private static byte[] FirstRow(byte[] png, int length)
    {
        using MemoryStream idat = new MemoryStream();
        int pos = 8;
        while (pos + 8 <= png.Length)
        {
            int chunk = ReadBigEndian32(png, pos);
            string type = Encoding.ASCII.GetString(png, pos + 4, 4);
            if (type == "IDAT")
            {
                idat.Write(png, pos + 8, chunk);
            }

            pos += 12 + chunk;
        }

        using ZLibStream inflate = new ZLibStream(new MemoryStream(idat.ToArray()), CompressionMode.Decompress);
        using MemoryStream raw = new MemoryStream();
        inflate.CopyTo(raw);
        byte[] data = raw.ToArray();
        int filter = data[0];
        byte[] row = new byte[length];
        for (int i = 0; i < length; i++)
        {
            int left = i >= 4 ? row[i - 4] : 0;
            int value = data[1 + i];
            row[i] = filter switch
            {
                0 or 2 => (byte)value,
                1 or 4 => (byte)(value + left),
                3 => (byte)(value + (left / 2)),
                _ => throw new InvalidDataException("unknown PNG filter"),
            };
        }

        return row;
    }

    private static int ReadBigEndian32(byte[] buf, int offset) =>
        (buf[offset] << 24) | (buf[offset + 1] << 16) | (buf[offset + 2] << 8) | buf[offset + 3];
}
