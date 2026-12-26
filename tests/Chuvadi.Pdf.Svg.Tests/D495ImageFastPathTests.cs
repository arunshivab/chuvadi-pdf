// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// D-495 N-2 + H-2 remainder: the SVG (and WPF) fast raw-to-image path must not
// interpret anything other than genuine 8-bit device samples. JPEG 2000, non-
// device colour spaces (ICCBased N=4, Lab), a /Decode array and sub-8-bit images
// must be decoded through the shared ImageDecoding bridge — the same decoder the
// raster renderer uses — instead of painting the codestream (or mis-coloured
// samples) as pixels, which rendered colour noise/wrong colours with no warning.

using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using IoPath = System.IO.Path;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Rendering;
using Chuvadi.Pdf.Rendering.DisplayList;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Svg.Tests;

public sealed class D495ImageFastPathTests
{
    private static readonly string FixtureDir = IoPath.Combine(System.AppContext.BaseDirectory, "fixtures");

    private static ImageOp FirstImage(PdfDocument doc)
    {
        PageDisplayList list = DisplayListBuilder.Build(doc, 0);
        return list.OfType<ImageOp>().First();
    }

    [Theory]
    [InlineData("jpx_16_ll.pdf")]       // N-2: small/lossless JPX painted as noise before
    [InlineData("jpx_8_ll.pdf")]        // N-2
    [InlineData("img_icc_cmyk_bpc8.pdf")] // H-2 remainder: ICCBased N=4 noise before
    [InlineData("img_lab_bpc8.pdf")]    // H-2 remainder: Lab wrong colours before
    [InlineData("img_decode_rgb8.pdf")] // H-4/H-2: /Decode ignored by SVG before
    [InlineData("img_decode_gray8.pdf")] // H-2: /Decode ignored by SVG before
    public void ExoticAndJpxImages_BypassTheRawFastPath_AndAreDecoded(string fixture)
    {
        using PdfDocument doc = PdfDocument.Open(IoPath.Combine(FixtureDir, fixture));

        // 1. The op must be marked unsafe for any sink's fast raw path, so SVG and
        //    WPF route it through ImageDecoding instead of reading PixelData.
        ImageOp op = FirstImage(doc);
        op.RawFastPathSafe.Should().BeFalse(
            "a JPX / non-device / /Decode image must not be interpreted as raw device samples (N-2)");

        // 2. The shared decoder (what the SVG now falls back to, and what the
        //    raster renderer uses) decodes it to real pixels, not a skip.
        DecodedImage decoded = ImageDecoding.Decode(op);
        decoded.Pixels.Should().NotBeNull("the image must decode through the shared bridge, not be dropped (N-2)");

        // 3. The SVG embeds a decoded PNG for the image (drawn, not skipped).
        string svg = new SvgRenderer().RenderPage(doc, 0);
        svg.Should().Contain("data:image/png", "the SVG must embed the decoded image (N-2)");

        // 4. PIXEL COMPARISON against the reference decode (D-496). "Contains a
        //    PNG" is not enough — the old build also embedded a PNG, but one
        //    painted from the codestream (or mis-coloured samples), i.e. noise.
        //    For these exotic images the SVG routes through the SAME shared
        //    decoder as the raster renderer (ImageDecoding) and embeds its RGBA
        //    output verbatim, so the PNG's pixels must equal that reference
        //    byte-for-byte. Noise would differ in almost every pixel.
        byte[] svgPng = FirstEmbeddedPng(svg);
        PngWidth(svgPng).Should().Be(decoded.Width, "the embedded PNG is the decoded image, at its size");
        PngHeight(svgPng).Should().Be(decoded.Height, "the embedded PNG is the decoded image, at its size");
        svgPng[25].Should().Be((byte)6, "the shared decoder path embeds an RGBA PNG (colour type 6)");

        byte[] svgPixels = DecodePng(svgPng, 4);
        svgPixels.Should().Equal(
            decoded.Pixels!,
            "the SVG must paint exactly the shared decoder's pixels, not the raw codestream (N-2 pixel check)");
    }

    // ── PNG helpers (filter-0 RGBA/RGB PNGs as ImageEncoder writes them) ──────

    private static byte[] FirstEmbeddedPng(string svg)
    {
        Match m = Regex.Match(svg, "data:image/png;base64,([A-Za-z0-9+/=]+)");
        m.Success.Should().BeTrue("the SVG must embed a PNG for the image");
        return Convert.FromBase64String(m.Groups[1].Value);
    }

    private static int PngWidth(byte[] png) => ReadBigEndian32(png, 16);

    private static int PngHeight(byte[] png) => ReadBigEndian32(png, 20);

    // Decodes a filter-0 (None), 8-bit PNG as produced by ImageEncoder.EncodePng
    // into packed samples (channels per pixel, row-major).
    private static byte[] DecodePng(byte[] png, int channels)
    {
        int width = ReadBigEndian32(png, 16);
        int height = ReadBigEndian32(png, 20);

        using MemoryStream idat = new MemoryStream();
        int pos = 8;
        while (pos + 8 <= png.Length)
        {
            int length = ReadBigEndian32(png, pos);
            string type = Encoding.ASCII.GetString(png, pos + 4, 4);
            if (type == "IDAT") { idat.Write(png, pos + 8, length); }
            if (type == "IEND") { break; }
            pos += 12 + length;
        }

        byte[] raw;
        using (MemoryStream compressed = new MemoryStream(idat.ToArray()))
        using (ZLibStream inflate = new ZLibStream(compressed, CompressionMode.Decompress))
        using (MemoryStream output = new MemoryStream())
        {
            inflate.CopyTo(output);
            raw = output.ToArray();
        }

        int stride = (width * channels) + 1;
        byte[] pixels = new byte[width * height * channels];
        for (int y = 0; y < height; y++)
        {
            int rowStart = (y * stride) + 1;
            for (int x = 0; x < width * channels; x++)
            {
                pixels[(y * width * channels) + x] = raw[rowStart + x];
            }
        }

        return pixels;
    }

    private static int ReadBigEndian32(byte[] buf, int offset)
    {
        return (buf[offset] << 24) | (buf[offset + 1] << 16)
            | (buf[offset + 2] << 8) | buf[offset + 3];
    }

    [Fact]
    public void DctImageWithDecode_IsDecoded_NotPassedThroughAsJpeg()
    {
        // H-4 (D-495): a gray DCT image with /Decode [1 0] was passed through as
        // JPEG (browsers ignore /Decode), so the SVG showed the negative. It now
        // routes through ImageDecoding and is embedded as a decoded PNG.
        using PdfDocument doc = PdfDocument.Open(IoPath.Combine(FixtureDir, "img_dct_gray_decode_inverted.pdf"));

        string svg = new SvgRenderer().RenderPage(doc, 0);

        svg.Should().Contain("data:image/png", "a DCT image with /Decode is decoded, not passed through (H-4)");
        svg.Should().NotContain("data:image/jpeg", "the raw JPEG (which ignores /Decode) must not be embedded (H-4)");
    }

    [Fact]
    public void PatternFilledStencil_BakesGradientPerPixel_ForTheDisplayListSinks()
    {
        // H-7 (D-495): the stencil ImageOp the SVG and WPF sinks consume now has
        // the axial shading baked PER PIXEL into its RGB (keeping the mask alpha),
        // so the gradient shows through the mask. Before, every painted pixel held
        // one flat colour. Assert the painted pixels hold more than one colour.
        using PdfDocument doc = PdfDocument.Open(IoPath.Combine(FixtureDir, "img_imagemask_pattern.pdf"));
        PageDisplayList list = DisplayListBuilder.Build(doc, 0);
        ImageOp stencil = list.OfType<ImageOp>().First(o => o.IsStencilMask);

        System.Collections.Generic.HashSet<int> paintedColors = new();
        byte[] rgb = stencil.PixelData;
        byte[]? alpha = stencil.SoftMaskAlpha;
        alpha.Should().NotBeNull();
        int pixels = stencil.Width * stencil.Height;
        for (int p = 0; p < pixels; p++)
        {
            if (alpha![p] == 0)
            {
                continue;
            }

            paintedColors.Add((rgb[p * 3] << 16) | (rgb[(p * 3) + 1] << 8) | rgb[(p * 3) + 2]);
        }

        paintedColors.Count.Should().BeGreaterThan(1,
            "the axial shading must be composited per pixel through the stencil, not a flat colour (H-7)");
    }

    [Fact]
    public void PlainRgbImage_DecodesToPopplerReference()
    {
        // D-508 M2: an ABSOLUTE reference check against an independent decoder
        // (Poppler), not just Chuvadi's own shared decoder (M1). The fixture is a
        // plain 8x8 DeviceRGB 8-bit image with no /Decode and no colour-space
        // conversion, so Chuvadi and Poppler must agree exactly — no cross-decoder
        // tolerance needed. plain_rgb.poppler.rgb was produced out of band by
        // `pdfimages -png` on plain_rgb.pdf (Poppler used only as a black box) and
        // committed as a stable reference; this test needs no Poppler at run time.
        using PdfDocument doc = PdfDocument.Open(IoPath.Combine(FixtureDir, "plain_rgb.pdf"));
        DecodedImage decoded = ImageDecoding.Decode(FirstImage(doc));

        decoded.Pixels.Should().NotBeNull();
        decoded.Width.Should().Be(8);
        decoded.Height.Should().Be(8);

        byte[] reference = File.ReadAllBytes(IoPath.Combine(FixtureDir, "plain_rgb.poppler.rgb"));
        reference.Length.Should().Be(8 * 8 * 3, "the reference is 8x8 packed RGB");

        // Compare the RGB channels of Chuvadi's RGBA output to Poppler's RGB.
        byte[] rgba = decoded.Pixels!;
        byte[] chuvadiRgb = new byte[8 * 8 * 3];
        for (int i = 0; i < 8 * 8; i++)
        {
            chuvadiRgb[(i * 3) + 0] = rgba[(i * 4) + 0];
            chuvadiRgb[(i * 3) + 1] = rgba[(i * 4) + 1];
            chuvadiRgb[(i * 3) + 2] = rgba[(i * 4) + 2];
        }

        chuvadiRgb.Should().Equal(reference,
            "Chuvadi's decode of a plain DeviceRGB image must equal Poppler's independent decode (M2 absolute reference)");
    }

    [Fact]
    public void JpxImage_IsTaggedJpx_NotRaw()
    {
        // The display-list op for a JPX image carries ImageFormat.Jpx, so no sink
        // can mistake the codestream bytes for raw samples.
        using PdfDocument doc = PdfDocument.Open(IoPath.Combine(FixtureDir, "jpx_64_lossy.pdf"));
        FirstImage(doc).Format.Should().Be(ImageFormat.Jpx, "a JPEG 2000 image is tagged Jpx (N-2)");
    }
}
