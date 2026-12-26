// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §8.9.5 (image dictionaries), §7.4.8 (DCTDecode)
// PHASE: 3.37.0 (D-434, Tier 0 / 0.11, RED-06) — a partly redacted CMYK JPEG
//        used to decode the whole image to RGB and re-encode RGB, which shifted
//        the colour of every pixel, not just the covered box. It now stays
//        DeviceCMYK: the box is blanked in the CMYK samples and the rest keep
//        their exact bytes.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Graphics;
using Chuvadi.Pdf.Primitives;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Redaction.Tests;

public sealed class Tier0CmykJpeg337Tests
{
    // A 2x1 DeviceCMYK JPEG (stored inverted; read through /Decode [1 0 …]).
    // Pixel 0 is red-ish, pixel 1 is white. From ImageDecoding3350Tests (I6).
    private const string CmykJpegHex =
        "ffd8ffee000e41646f626500640000000000ffdb00430001010101010101010101010101010101010101010101010101010101010101010101010101010101010101010101010101010101010101010101010101010101ffc000140800010002044311004d11005911004b1100ffc4001f0000010501010101010100000000000000000102030405060708090a0bffc400b5100002010303020403050504040000017d01020300041105122131410613516107227114328191a1082342b1c11552d1f02433627282090a161718191a25262728292a3435363738393a434445464748494a535455565758595a636465666768696a737475767778797a838485868788898a92939495969798999aa2a3a4a5a6a7a8a9aab2b3b4b5b6b7b8b9bac2c3c4c5c6c7c8c9cad2d3d4d5d6d7d8d9dae1e2e3e4e5e6e7e8e9eaf1f2f3f4f5f6f7f8f9faffda000e0443004d0059004b00003f00fefe2bfaf9ff00824eff00ca2cbfe09a7ff6601fb1bffeb3afc39afebe7fe093bff28b2ff8269ffd9807ec6fff00acebf0e6bfbf8affd9";

    private static readonly RectangleF LeftHalf = new RectangleF(90, 50, 60, 300);

    [Fact]
    public void PartlyRedactedCmykJpeg_StaysCmyk_AndKeepsOffBoxPixels()
    {
        byte[] jpeg = Convert.FromHexString(CmykJpegHex);
        byte[] input = Build(new List<byte[]>
        {
            Obj("<</Type/Catalog/Pages 2 0 R>>"),
            Obj("<</Type/Pages/Kids[3 0 R]/Count 1>>"),
            Obj("<</Type/Page/Parent 2 0 R/MediaBox[0 0 400 400]/Resources<</XObject<</Im0 5 0 R>>>>/Contents 4 0 R>>"),
            Stream(string.Empty, Encoding.Latin1.GetBytes("q 100 0 0 100 100 100 cm /Im0 Do Q")),
            Stream("/Type/XObject/Subtype/Image/Width 2/Height 1/ColorSpace/DeviceCMYK/BitsPerComponent 8"
                + "/Filter/DCTDecode/Decode[1 0 1 0 1 0 1 0]", jpeg),
        });

        using PdfDocument doc = PdfDocument.Open(new MemoryStream(input), leaveOpen: false);
        using MemoryStream output = new MemoryStream();
        Redactor.Apply(output, doc, new RedactionOptions
        {
            Rectangles = new List<RedactionRect> { new RedactionRect(0, LeftHalf) },
        });

        using PdfDocument result = PdfDocument.Open(new MemoryStream(output.ToArray()), leaveOpen: false);
        (PdfStream image, byte[] samples) = FirstImage(result);

        // Stayed CMYK (the fix) — not converted to DeviceRGB — and re-encoded.
        ColorSpaceName(result, image).Should().Be("DeviceCMYK");
        ((PdfName)result.Objects.Resolve(image.Dictionary[PdfName.Filter])).Value.Should().Be("FlateDecode");

        // 2x1, 4 components, 8 bpc = 8 bytes.
        samples.Length.Should().Be(8);

        // Column 0 is under the box: its four CMYK bytes are blanked.
        samples[0].Should().Be(0);
        samples[1].Should().Be(0);
        samples[2].Should().Be(0);
        samples[3].Should().Be(0);

        // Column 1 is outside the box: its content is kept (not blanked).
        (samples[4] != 0 || samples[5] != 0 || samples[6] != 0 || samples[7] != 0)
            .Should().BeTrue("the off-box pixel keeps its CMYK bytes");

        // The inversion convention is carried on the re-encoded image.
        PdfArray decode = (PdfArray)result.Objects.Resolve(image.Dictionary[PdfName.Intern("Decode")]);
        decode.Count.Should().Be(8);
    }

    private static string ColorSpaceName(PdfDocument doc, PdfStream image) =>
        ((PdfName)doc.Objects.Resolve(image.Dictionary[PdfName.Intern("ColorSpace")])).Value;

    private static (PdfStream Image, byte[] Samples) FirstImage(PdfDocument doc)
    {
        PdfDictionary xobjects = (PdfDictionary)doc.Objects.Resolve(doc.Pages[0].Resources![PdfName.XObject]);
        foreach (PdfName key in xobjects.Keys)
        {
            if (doc.Objects.Resolve(xobjects[key]) is PdfStream stream
                && stream.Dictionary.TryGetValue(PdfName.Subtype, out PdfPrimitive? st)
                && st is PdfName subtype && subtype.Value == "Image")
            {
                return (stream, Inflate(stream.RawBytes));
            }
        }

        throw new InvalidDataException("No image on the page.");
    }

    private static byte[] Inflate(byte[] data)
    {
        using MemoryStream input = new MemoryStream(data);
        using ZLibStream z = new ZLibStream(input, CompressionMode.Decompress);
        using MemoryStream output = new MemoryStream();
        z.CopyTo(output);
        return output.ToArray();
    }

    private static byte[] Obj(string body) => Encoding.Latin1.GetBytes(body);

    private static byte[] Stream(string entries, byte[] content)
    {
        using MemoryStream ms = new MemoryStream();
        ms.Write(Encoding.Latin1.GetBytes(
            "<<" + entries + "/Length " + content.Length.ToString(CultureInfo.InvariantCulture) + ">>\nstream\n"));
        ms.Write(content);
        ms.Write(Encoding.Latin1.GetBytes("\nendstream"));
        return ms.ToArray();
    }

    private static byte[] Build(List<byte[]> bodies)
    {
        using MemoryStream ms = new MemoryStream();
        void Write(string s) => ms.Write(Encoding.Latin1.GetBytes(s));
        Write("%PDF-1.7\n");
        List<long> offsets = new List<long>();
        for (int i = 0; i < bodies.Count; i++)
        {
            offsets.Add(ms.Length);
            Write((i + 1).ToString(CultureInfo.InvariantCulture) + " 0 obj\n");
            ms.Write(bodies[i]);
            Write("\nendobj\n");
        }

        long xref = ms.Length;
        Write("xref\n0 " + (bodies.Count + 1).ToString(CultureInfo.InvariantCulture) + "\n0000000000 65535 f \n");
        foreach (long off in offsets)
        {
            Write(off.ToString("D10", CultureInfo.InvariantCulture) + " 00000 n \n");
        }

        Write("trailer <</Size " + (bodies.Count + 1).ToString(CultureInfo.InvariantCulture)
            + "/Root 1 0 R>>\nstartxref\n" + xref.ToString(CultureInfo.InvariantCulture) + "\n%%EOF");
        return ms.ToArray();
    }
}
