// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// D-490 image-rendering regressions. Each rasterises a probe and asserts on the
// output pixels (not merely that it did not throw). Expected values are taken
// from the Poppler oracle (pdftoppm) run over the same probe, with generous
// margins for the renderer's own anti-aliasing.
//   H-1:  a JPXDecode (JPEG 2000) image is decoded and drawn, not dropped.
//   H-3:  a soft mask whose bits-per-component is not 8 is expanded and applied,
//         so the image composites with partial transparency.
//   H-4:  a /Decode array on an RGB image is honoured, so an inverted image
//         renders with its intended colours, not a colour negative.
//   H-5:  a JPXDecode image carrying an /SMask composites through the shared
//         soft-mask tail.
//   H-6:  an axial shading in a Separation colour space resolves through the
//         colour space's tint transform, not a grey/black fallback.
//   H-15: gray at 2/4 bpc and CalGray/CalRGB/Lab/Separation/DeviceN images are
//         decoded through the colour space, not skipped as blank.

using IoPath = System.IO.Path;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Graphics;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Rendering.Tests;

public sealed class D490ImageDecodeTests
{
    private static readonly string FixtureDir = IoPath.Combine(System.AppContext.BaseDirectory, "Fixtures", "D490");

    private static PixelBuffer Render(string fixture) =>
        RenderDoc(PdfDocument.Open(IoPath.Combine(FixtureDir, fixture)));

    private static PixelBuffer RenderDoc(PdfDocument doc)
    {
        using (doc)
        {
            return new PageRasterizer(doc.Objects, new RenderOptions { Dpi = 72 }).Rasterize(doc.Pages[0]);
        }
    }

    [Fact]
    public void RgbImageWithDecodeArray_IsInverted()
    {
        // img_decode_rgb8 draws a 16×16 RGB image with /Decode [1 0 1 0 1 0]
        // over the box [50,50]–[150,150] of a 200×200 page. With the Decode
        // array applied, the image centre is the inverse of the stored sample
        // (Poppler renders roughly (229, 204, 24) there). Before H-4 the Decode
        // array was ignored and the centre rendered as its colour negative, so
        // the red channel was low (< 128) rather than high.
        PixelBuffer page = Render("img_decode_rgb8.pdf");

        (byte _, byte _, byte r, byte _) = page.GetPixelBgra(100, 100);
        r.Should().BeGreaterThan(180, "a /Decode-inverted RGB image must apply the inversion (H-4)");
    }

    [Fact]
    public void JpxImage_IsDecodedAndDrawn()
    {
        // H-1 (D-490): a JPEG-2000 (JPXDecode) image was dropped, leaving a blank
        // box. It is now decoded through the codec. The probe's image fills the
        // page centre blue-dominant (Poppler renders roughly (47, 76, 191) at the
        // centre). A dropped image would leave the white page background there.
        PixelBuffer page = Render("img_jpx_rgb_jp2.pdf");

        (byte b, byte g, byte r, byte _) = page.GetPixelBgra(100, 100);
        (r < 245 || g < 245 || b < 245).Should().BeTrue("a JPX image must be drawn, not left blank (H-1)");
        b.Should().BeGreaterThan(r).And.BeGreaterThan(g, "the JPX image centre is blue-dominant (H-1)");
    }

    [Fact]
    public void JpxImageWithSoftMask_CompositesThroughSharedTail()
    {
        // H-5 (D-490): a JPXDecode image carrying an /SMask bypassed the shared
        // explicit-mask / soft-mask tail, so the mask was ignored. The probe is
        // the same blue JPX image behind an alpha ramp; the centre composites to
        // a lighter blue (Poppler ≈ (141, 162, 223)) that is still blue-dominant
        // but lighter than the un-masked image.
        PixelBuffer page = Render("img_jpx_rgb_smask.pdf");

        (byte b, byte g, byte r, byte _) = page.GetPixelBgra(100, 100);
        (r < 250 || g < 250 || b < 250).Should().BeTrue("the masked JPX image must be drawn (H-5)");
        b.Should().BeGreaterThan(r).And.BeGreaterThan(g, "the composited JPX image stays blue-dominant (H-5)");

        // Discriminating bound (D-495): the alpha ramp composites the blue image
        // over the lighter page, so the centre is markedly lighter than the
        // un-masked image (Poppler ≈ (141,162,223); the un-masked image is ≈
        // (32,70,214), R≈32). Before H-5 the mask was ignored and R stayed low.
        r.Should().BeGreaterThan(120, "the soft mask must lighten the composite, proving it was applied (H-5)");
    }

    [Fact]
    public void SoftMaskWithNon8BitDepth_IsAppliedNotIgnored()
    {
        // H-3 (D-490): a soft mask whose /BitsPerComponent is not 8 was ignored,
        // so the image drew fully opaque. The probe is a solid green image
        // (R≈26, G≈204, B≈51) placed over the white page by "100 0 0 100 50 50
        // cm" (page box [50,150]²), behind a 4-bit alpha mask that is OPAQUE on
        // the image's left half (columns 0–7 → page x 50–100) and TRANSPARENT on
        // its right half (columns 8–15 → page x 100–150). With the mask applied
        // the right half of the IMAGE reveals the white page; with it ignored
        // the right half stays green.
        //
        // The scan is kept STRICTLY INSIDE the image on each side (D-499 T-2).
        // The old test scanned from x=48 — outside the x=50 image edge — so the
        // white page margin satisfied the transparency check even on D-490,
        // where the mask was ignored and nothing inside the image was
        // transparent. Confining the transparency check to the masked (right)
        // half of the image makes it fail on D-490 and pass only when the mask
        // is applied.
        PixelBuffer page = Render("img_smask_bpc4.pdf");

        bool sawTransparentInMaskedHalf = false;
        for (int y = 60; y <= 140 && !sawTransparentInMaskedHalf; y += 2)
        {
            for (int x = 110; x <= 145; x += 2)   // right half, strictly inside the image
            {
                (byte b, byte g, byte r, byte _) = page.GetPixelBgra(x, y);
                if (r > 235 && g > 235 && b > 235)
                {
                    sawTransparentInMaskedHalf = true;
                    break;
                }
            }
        }

        bool sawImageInkInOpaqueHalf = false;
        for (int y = 60; y <= 140 && !sawImageInkInOpaqueHalf; y += 2)
        {
            for (int x = 55; x <= 90; x += 2)      // left half, strictly inside the image
            {
                (byte b, byte g, byte r, byte _) = page.GetPixelBgra(x, y);
                if (g > 150 && r < 120)            // the green image, not the white page
                {
                    sawImageInkInOpaqueHalf = true;
                    break;
                }
            }
        }

        sawTransparentInMaskedHalf.Should().BeTrue(
            "inside the image, the transparent (right) half of a non-8-bpc soft mask must reveal the white page (H-3)");
        sawImageInkInOpaqueHalf.Should().BeTrue(
            "inside the image, the opaque (left) half must still show the image ink (H-3)");
    }

    [Fact]
    public void SeparationShading_ResolvesThroughTintTransform()
    {
        // H-6 (D-490): an axial shading in a Separation colour space fell back to
        // a grey/black ramp because the shading's own ToRgb did not run the tint
        // transform. The probe's tint transform makes the paint reddish salmon
        // (Poppler ≈ (246, 131, 108) at the centre): red clearly above green and
        // blue, which a grey fallback could never produce.
        PixelBuffer page = Render("sh_type2_separation.pdf");

        (byte b, byte g, byte r, byte _) = page.GetPixelBgra(100, 100);
        r.Should().BeGreaterThan(190, "the Separation shading paints a strong red component (H-6)");
        (r - g).Should().BeGreaterThan(50, "a Separation tint transform gives a coloured, not grey, ramp (H-6)");
        (r - b).Should().BeGreaterThan(50, "a Separation tint transform gives a coloured, not grey, ramp (H-6)");
    }

    [Fact]
    public void PatternFilledStencil_ShowsGradientThroughMask_NotFlat()
    {
        // H-7 (D-495): an image mask filled with an axial shading pattern now
        // composites the gradient PER PIXEL through the mask, not a single flat
        // colour. The probe's gradient runs red→purple across the painted (left)
        // half (Poppler: x≈66 ≈ (214,0,41), x≈100 ≈ (127,0,128)). Two painted
        // points must therefore differ markedly; before the fix they were equal.
        PixelBuffer page = Render("img_imagemask_pattern.pdf");

        (byte _, byte _, byte r1, byte _) = page.GetPixelBgra(60, 100);
        (byte _, byte _, byte r2, byte _) = page.GetPixelBgra(95, 100);
        r1.Should().BeGreaterThan(150, "the left of the painted region is reddish (H-7)");
        (r1 - r2).Should().BeGreaterThan(40, "the gradient must vary across the mask, not be a flat colour (H-7)");
    }

    [Fact]
    public void DctImageWithDecodeArray_IsInverted()
    {
        // H-4 (D-495): a gray DCT (JPEG) image with /Decode [1 0] must be
        // inverted. The CMYK and raw paths honoured /Decode, but a plain JPEG
        // frame ignored it and drew the negative. Poppler renders the centre at
        // ≈ (175,175,175); before the fix the raster centre was ≈ (80,80,80).
        PixelBuffer page = Render("img_dct_gray_decode_inverted.pdf");

        (byte b, byte g, byte r, byte _) = page.GetPixelBgra(100, 100);
        r.Should().BeGreaterThan(140, "a DCT image's /Decode inversion must be applied (H-4)");
        g.Should().BeGreaterThan(140);
        b.Should().BeGreaterThan(140);
    }

    [Theory]
    [InlineData("img_gray_bpc2.pdf")]
    [InlineData("img_separation_bpc8.pdf")]
    [InlineData("img_lab_bpc8.pdf")]
    public void ExoticColorSpaceImage_IsDrawnNotSkipped(string fixture)
    {
        // H-15 (D-490): gray at 2/4 bpc and CalGray/CalRGB/Lab/Separation/DeviceN
        // images were skipped with a warning, losing the image on every sink that
        // reads the raster decoder. They are now decoded through the colour
        // space's own conversion. The image fills the box [50,50]–[150,150] of a
        // 200×200 page, so the page centre must be coloured, not the blank white
        // background.
        PixelBuffer page = Render(fixture);

        (byte b, byte g, byte r, byte _) = page.GetPixelBgra(100, 100);
        (r < 245 || g < 245 || b < 245).Should().BeTrue(
            "an exotic-colour-space image must be drawn, not skipped as blank white (H-15)");
    }
}
