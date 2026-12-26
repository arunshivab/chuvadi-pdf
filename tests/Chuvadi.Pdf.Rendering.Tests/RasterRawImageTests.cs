// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §8.9 — Images (raw sample data, /Decode,
//        /ColorSpace), §7.4.6 — CCITTFaxDecode
// PHASE: Phase 2.9 — Reader feature batch (raster raw-image support) tests
//
// Before this phase the raster display-list builder only rendered images
// whose decoded bytes were a self-describing JPEG; raw sample images
// (FlateDecode RGB/Gray, CCITTFaxDecode bilevel) were silently dropped.
// These tests feed image XObjects straight through the content-bytes Build
// overload and assert the produced DrawImageOp pixels.

using System.IO;
using System.Linq;
using System.Text;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;
using Chuvadi.Pdf.Rendering.Raster;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Rendering.Tests;

public sealed class RasterRawImageTests
{
    private static readonly string CcittFixtureRoot =
        Path.Combine(System.AppContext.BaseDirectory, "Fixtures", "Ccitt");

    // ── Helpers ───────────────────────────────────────────────────────────

    private static PdfDictionary ImageDict(int width, int height, int bpc, string colorSpace)
    {
        PdfDictionary dict = new();
        dict.Set(PdfName.Intern("Type"), PdfName.Intern("XObject"));
        dict.Set(PdfName.Intern("Subtype"), PdfName.Intern("Image"));
        dict.Set(PdfName.Intern("Width"), width);
        dict.Set(PdfName.Intern("Height"), height);
        dict.Set(PdfName.Intern("BitsPerComponent"), bpc);
        dict.Set(PdfName.Intern("ColorSpace"), PdfName.Intern(colorSpace));
        return dict;
    }

    private static PageDisplayList BuildWithImage(PdfStream image)
    {
        PdfDictionary xobjects = new();
        xobjects.Set(PdfName.Intern("Im1"), image);
        PdfDictionary resources = new();
        resources.Set(PdfName.Intern("XObject"), xobjects);

        byte[] content = Encoding.ASCII.GetBytes("q 100 0 0 100 0 0 cm /Im1 Do Q");
        PdfObjectStore store = new();
        return DisplayListBuilder.Build(content, resources, store, 612, 792);
    }

    private static DrawImageOp SingleImageOp(PageDisplayList list)
    {
        DrawImageOp[] images = list.Ops.OfType<DrawImageOp>().ToArray();
        images.Should().HaveCount(1);
        return images[0];
    }

    // ── Raw sample images ─────────────────────────────────────────────────

    [Fact]
    public void RawRgb24_RendersWithCorrectPixels()
    {
        // 2×2: red, green / blue, white — unfiltered raw samples.
        byte[] samples =
        [
            255, 0, 0,   0, 255, 0,
            0, 0, 255,   255, 255, 255,
        ];
        PdfStream image = new(ImageDict(2, 2, 8, "DeviceRGB"), samples);

        DrawImageOp op = SingleImageOp(BuildWithImage(image));

        op.Image.Width.Should().Be(2);
        op.Image.Height.Should().Be(2);
        op.Image.Pixels.GetPixelBgra(0, 0).Should().Be(((byte)0, (byte)0, (byte)255, (byte)255));
        op.Image.Pixels.GetPixelBgra(1, 0).Should().Be(((byte)0, (byte)255, (byte)0, (byte)255));
        op.Image.Pixels.GetPixelBgra(0, 1).Should().Be(((byte)255, (byte)0, (byte)0, (byte)255));
        op.Image.Pixels.GetPixelBgra(1, 1).Should().Be(((byte)255, (byte)255, (byte)255, (byte)255));
    }

    [Fact]
    public void RawGray8_RendersWithCorrectPixels()
    {
        byte[] samples = [0, 128, 255, 64];
        PdfStream image = new(ImageDict(2, 2, 8, "DeviceGray"), samples);

        DrawImageOp op = SingleImageOp(BuildWithImage(image));

        op.Image.Pixels.GetPixelBgra(0, 0).Should().Be(((byte)0, (byte)0, (byte)0, (byte)255));
        op.Image.Pixels.GetPixelBgra(1, 0).Should().Be(((byte)128, (byte)128, (byte)128, (byte)255));
        op.Image.Pixels.GetPixelBgra(0, 1).Should().Be(((byte)255, (byte)255, (byte)255, (byte)255));
    }

    [Fact]
    public void RawGray8_DecodeArray_Inverts()
    {
        byte[] samples = [0, 255];
        PdfDictionary dict = ImageDict(2, 1, 8, "DeviceGray");
        PdfArray decode = new();
        decode.Add(new PdfInteger(1));
        decode.Add(new PdfInteger(0));
        dict.Set(PdfName.Intern("Decode"), decode);
        PdfStream image = new(dict, samples);

        DrawImageOp op = SingleImageOp(BuildWithImage(image));

        op.Image.Pixels.GetPixelBgra(0, 0).Should().Be(((byte)255, (byte)255, (byte)255, (byte)255));
        op.Image.Pixels.GetPixelBgra(1, 0).Should().Be(((byte)0, (byte)0, (byte)0, (byte)255));
    }

    [Fact]
    public void RawBilevel_OneBitPerComponent_Renders()
    {
        // 8×2, one byte per row: top row 10110000, bottom row 00001101.
        // PDF default: 1 bits are white, 0 bits black.
        byte[] samples = [0b10110000, 0b00001101];
        PdfStream image = new(ImageDict(8, 2, 1, "DeviceGray"), samples);

        DrawImageOp op = SingleImageOp(BuildWithImage(image));

        op.Image.Pixels.GetPixelBgra(0, 0).B.Should().Be(255);
        op.Image.Pixels.GetPixelBgra(1, 0).B.Should().Be(0);
        op.Image.Pixels.GetPixelBgra(2, 0).B.Should().Be(255);
        op.Image.Pixels.GetPixelBgra(7, 1).B.Should().Be(255);
        op.Image.Pixels.GetPixelBgra(6, 1).B.Should().Be(0);
    }

    [Fact]
    public void CcittGroup4Image_DecodesAndRenders()
    {
        // The bar_64x16 G4 fixture (independent Pillow reference). The strip
        // carries the inverted image (see CcittFaxFilterTests); rows 0–3
        // decode to fax-black and the 24-pixel bar region to fax-white.
        byte[] strip = File.ReadAllBytes(Path.Combine(CcittFixtureRoot, "bar_64x16_group4.bin"));

        PdfDictionary dict = ImageDict(64, 16, 1, "DeviceGray");
        dict.Set(PdfName.Intern("Filter"), PdfName.Intern("CCITTFaxDecode"));
        PdfDictionary parms = new();
        parms.Set(PdfName.Intern("K"), -1);
        parms.Set(PdfName.Intern("Columns"), 64);
        parms.Set(PdfName.Intern("Rows"), 16);
        dict.Set(PdfName.Intern("DecodeParms"), parms);
        PdfStream image = new(dict, strip);

        DrawImageOp op = SingleImageOp(BuildWithImage(image));

        op.Image.Width.Should().Be(64);
        op.Image.Height.Should().Be(16);
        op.Image.Pixels.GetPixelBgra(0, 0).B.Should().Be(0);     // fax-black row
        op.Image.Pixels.GetPixelBgra(25, 5).B.Should().Be(255);  // bar region
        op.Image.Pixels.GetPixelBgra(5, 5).B.Should().Be(0);
    }

    [Fact]
    public void IccBasedThreeComponents_TreatedAsRgb()
    {
        byte[] samples = [10, 20, 30];
        PdfDictionary dict = ImageDict(1, 1, 8, "DeviceRGB");

        PdfDictionary iccDict = new();
        iccDict.Set(PdfName.Intern("N"), 3);
        PdfStream iccStream = new(iccDict, []);
        PdfArray colorSpace = new();
        colorSpace.Add(PdfName.Intern("ICCBased"));
        colorSpace.Add(iccStream);
        dict.Set(PdfName.Intern("ColorSpace"), colorSpace);
        PdfStream image = new(dict, samples);

        DrawImageOp op = SingleImageOp(BuildWithImage(image));

        op.Image.Pixels.GetPixelBgra(0, 0).Should().Be(((byte)30, (byte)20, (byte)10, (byte)255));
    }

    [Fact]
    public void ImageMask_EmitsAStencilFrame()
    {
        // 3.18: stencil masks composite with the current fill colour (see
        // RasterStencilMaskTests for the pixel-level contract).
        byte[] samples = [0xF0];
        PdfDictionary dict = ImageDict(8, 1, 1, "DeviceGray");
        dict.Set(PdfName.Intern("ImageMask"), true);
        PdfStream image = new(dict, samples);

        PageDisplayList list = BuildWithImage(image);

        list.Ops.OfType<DrawImageOp>().Should().HaveCount(1);
    }

    [Fact]
    public void RawCmyk_RendersConvertedToRgb()
    {
        // 3.18: DeviceCMYK samples convert through the standard subtractive
        // formula. Pure cyan (C=255) → RGB (0, 255, 255).
        byte[] samples = [255, 0, 0, 0];
        PdfStream image = new(ImageDict(1, 1, 8, "DeviceCMYK"), samples);

        PageDisplayList list = BuildWithImage(image);

        DrawImageOp op = SingleImageOp(list);
        op.Image.Pixels.GetPixelBgra(0, 0).Should().Be(((byte)255, (byte)255, (byte)0, (byte)255));
    }

    [Fact]
    public void IccBasedCmyk_WithProfile_ConvertsThroughProfile()
    {
        // 3.37.0: a CMYK image in an ICCBased space whose profile maps K=0 inks
        // to a neutral grey — cyan (C=255, K=0) decodes to grey (~119), not the
        // math cyan (0,255,255).
        byte[] samples = [255, 0, 0, 0];
        PdfDictionary dict = ImageDict(1, 1, 8, "DeviceCMYK");
        dict.Set(PdfName.Intern("ColorSpace"), IccCmyk(BuildCmykGreyProfile()));
        PdfStream image = new(dict, samples);

        DrawImageOp op = SingleImageOp(BuildWithImage(image));

        (byte b, byte g, byte r, byte a) = op.Image.Pixels.GetPixelBgra(0, 0);
        r.Should().BeInRange((byte)108, (byte)130, "L*=50 grey, not cyan");
        g.Should().BeInRange((byte)108, (byte)130);
        b.Should().BeInRange((byte)108, (byte)130);
        a.Should().Be((byte)255);
    }

    [Fact]
    public void IccBasedCmyk_EmptyProfile_FallsBackToMath()
    {
        // 3.37.0: an ICCBased CMYK space with no usable profile keeps the
        // subtractive formula, so cyan -> RGB (0, 255, 255).
        byte[] samples = [255, 0, 0, 0];
        PdfDictionary dict = ImageDict(1, 1, 8, "DeviceCMYK");
        dict.Set(PdfName.Intern("ColorSpace"), IccCmyk([]));
        PdfStream image = new(dict, samples);

        DrawImageOp op = SingleImageOp(BuildWithImage(image));

        op.Image.Pixels.GetPixelBgra(0, 0).Should().Be(((byte)255, (byte)255, (byte)0, (byte)255));
    }

    private static PdfArray IccCmyk(byte[] profile)
    {
        PdfDictionary iccDict = new();
        iccDict.Set(PdfName.Intern("N"), 4);
        PdfArray colorSpace = new();
        colorSpace.Add(PdfName.Intern("ICCBased"));
        colorSpace.Add(new PdfStream(iccDict, profile));
        return colorSpace;
    }

    // A minimal CMYK->Lab mft2 profile: 2^4 CLUT, K bit selects grey Lab(50,0,0)
    // (legacy L* = 50*65280/100 = 32640) vs black; identity tables.
    private static byte[] BuildCmykGreyProfile()
    {
        const int header = 128;
        int bodyStart = (header + 4 + 12 + 3) & ~3;
        const int inputChannels = 4;
        const int outputChannels = 3;
        const int entries = 2;
        int nodes = 1 << inputChannels;

        int matrixOff = bodyStart + 12;
        int inTableOff = bodyStart + 52;
        int clutOff = inTableOff + (inputChannels * entries * 2);
        int outTableOff = clutOff + (nodes * outputChannels * 2);
        int bodyEnd = outTableOff + (outputChannels * entries * 2);

        byte[] d = new byte[bodyEnd];
        Ascii(d, 16, "CMYK");
        Ascii(d, 20, "Lab ");
        Ascii(d, 36, "acsp");
        U32(d, header, 1);
        Ascii(d, header + 4, "A2B0");
        U32(d, header + 8, bodyStart);
        U32(d, header + 12, bodyEnd - bodyStart);
        Ascii(d, bodyStart, "mft2");
        d[bodyStart + 8] = inputChannels;
        d[bodyStart + 9] = outputChannels;
        d[bodyStart + 10] = 2;
        for (int k = 0; k < 9; k++)
        {
            U32(d, matrixOff + (k * 4), k % 4 == 0 ? 0x00010000 : 0);
        }

        U16(d, bodyStart + 48, entries);
        U16(d, bodyStart + 50, entries);
        for (int c = 0; c < inputChannels; c++)
        {
            int off = inTableOff + (c * entries * 2);
            U16(d, off, 0);
            U16(d, off + 2, 65535);
        }

        for (int node = 0; node < nodes; node++)
        {
            int l = (node & 1) == 1 ? 0 : 32640;
            int off = clutOff + (node * outputChannels * 2);
            U16(d, off, l);
            U16(d, off + 2, 32768);
            U16(d, off + 4, 32768);
        }

        for (int c = 0; c < outputChannels; c++)
        {
            int off = outTableOff + (c * entries * 2);
            U16(d, off, 0);
            U16(d, off + 2, 65535);
        }

        return d;
    }

    private static void Ascii(byte[] d, int off, string s)
    {
        for (int i = 0; i < s.Length; i++)
        {
            d[off + i] = (byte)s[i];
        }
    }

    private static void U32(byte[] d, int off, long v)
    {
        d[off] = (byte)(v >> 24);
        d[off + 1] = (byte)(v >> 16);
        d[off + 2] = (byte)(v >> 8);
        d[off + 3] = (byte)v;
    }

    private static void U16(byte[] d, int off, int v)
    {
        d[off] = (byte)(v >> 8);
        d[off + 1] = (byte)v;
    }
}
