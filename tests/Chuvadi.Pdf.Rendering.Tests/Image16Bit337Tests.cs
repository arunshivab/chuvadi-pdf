// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §8.9.5 (image samples); 16-bit samples are big-endian.
// PHASE: 3.37.0 — D-419 / E.3. The raster image decoder gained 16-bpc support
//        (Gray, RGB, CMYK), reducing each big-endian 16-bit component to its
//        high byte, so Pdf.Vector (Print) draws 16-bit images instead of
//        skipping them. Before, a 16-bpc raw image returned null and was skipped.

using System.Linq;
using System.Text;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;
using Chuvadi.Pdf.Rendering.Raster;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Rendering.Tests;

public sealed class Image16Bit337Tests
{
    private static PdfStream Image16(int width, int height, string colorSpace, byte[] samples, PdfArray? decode = null)
    {
        PdfDictionary dict = new PdfDictionary();
        dict.Set(PdfName.Intern("Type"), PdfName.Intern("XObject"));
        dict.Set(PdfName.Intern("Subtype"), PdfName.Intern("Image"));
        dict.Set(PdfName.Intern("Width"), width);
        dict.Set(PdfName.Intern("Height"), height);
        dict.Set(PdfName.Intern("BitsPerComponent"), 16);
        dict.Set(PdfName.Intern("ColorSpace"), PdfName.Intern(colorSpace));
        if (decode is not null)
        {
            dict.Set(PdfName.Intern("Decode"), decode);
        }

        return new PdfStream(dict, samples);
    }

    private static DrawImageOp Decode(PdfStream image)
    {
        PdfDictionary xobjects = new PdfDictionary();
        xobjects.Set(PdfName.Intern("Im1"), image);
        PdfDictionary resources = new PdfDictionary();
        resources.Set(PdfName.Intern("XObject"), xobjects);

        byte[] content = Encoding.ASCII.GetBytes("q 100 0 0 100 0 0 cm /Im1 Do Q");
        PdfObjectStore store = new PdfObjectStore();
        PageDisplayList list = DisplayListBuilder.Build(content, resources, store, 612, 792);
        DrawImageOp[] images = list.Ops.OfType<DrawImageOp>().ToArray();
        images.Should().HaveCount(1, "the 16-bit image must be decoded, not skipped");
        return images[0];
    }

    [Fact]
    public void Gray16_UsesHighByte()
    {
        // Four big-endian 16-bit samples: 0x0000, 0xFFFF, 0x8040, 0x1234.
        byte[] samples = [0x00, 0x00, 0xFF, 0xFF, 0x80, 0x40, 0x12, 0x34];
        DrawImageOp op = Decode(Image16(4, 1, "DeviceGray", samples));

        op.Image.Width.Should().Be(4);
        op.Image.Pixels.GetPixelBgra(0, 0).Should().Be(((byte)0x00, (byte)0x00, (byte)0x00, (byte)255));
        op.Image.Pixels.GetPixelBgra(1, 0).Should().Be(((byte)0xFF, (byte)0xFF, (byte)0xFF, (byte)255));
        op.Image.Pixels.GetPixelBgra(2, 0).Should().Be(((byte)0x80, (byte)0x80, (byte)0x80, (byte)255));
        op.Image.Pixels.GetPixelBgra(3, 0).Should().Be(((byte)0x12, (byte)0x12, (byte)0x12, (byte)255));
    }

    [Fact]
    public void Gray16_DecodeArray_Inverts()
    {
        byte[] samples = [0x00, 0x00, 0xFF, 0xFF];
        PdfArray decode = new PdfArray();
        decode.Add(new PdfInteger(1));
        decode.Add(new PdfInteger(0));
        DrawImageOp op = Decode(Image16(2, 1, "DeviceGray", samples, decode));

        op.Image.Pixels.GetPixelBgra(0, 0).Should().Be(((byte)255, (byte)255, (byte)255, (byte)255));
        op.Image.Pixels.GetPixelBgra(1, 0).Should().Be(((byte)0, (byte)0, (byte)0, (byte)255));
    }

    [Fact]
    public void Rgb48_UsesHighBytePerComponent()
    {
        // Two pixels: pure red (FFFF,0000,0000) then pure green (0000,FFFF,0000).
        byte[] samples =
        [
            0xFF, 0xFF, 0x00, 0x00, 0x00, 0x00,
            0x00, 0x00, 0xFF, 0xFF, 0x00, 0x00,
        ];
        DrawImageOp op = Decode(Image16(2, 1, "DeviceRGB", samples));

        // BGRA: red = (0,0,255), green = (0,255,0).
        op.Image.Pixels.GetPixelBgra(0, 0).Should().Be(((byte)0, (byte)0, (byte)255, (byte)255));
        op.Image.Pixels.GetPixelBgra(1, 0).Should().Be(((byte)0, (byte)255, (byte)0, (byte)255));
    }

    [Fact]
    public void Cmyk16_DecodesThroughSubtractiveFormula()
    {
        // Pure cyan (FFFF,0,0,0) then pure magenta (0,FFFF,0,0).
        byte[] samples =
        [
            0xFF, 0xFF, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            0x00, 0x00, 0xFF, 0xFF, 0x00, 0x00, 0x00, 0x00,
        ];
        DrawImageOp op = Decode(Image16(2, 1, "DeviceCMYK", samples));

        // Subtractive: cyan -> RGB (0,255,255) = BGRA (255,255,0); magenta -> (255,0,255) = BGRA (255,0,255).
        op.Image.Pixels.GetPixelBgra(0, 0).Should().Be(((byte)255, (byte)255, (byte)0, (byte)255));
        op.Image.Pixels.GetPixelBgra(1, 0).Should().Be(((byte)255, (byte)0, (byte)255, (byte)255));
    }
}
