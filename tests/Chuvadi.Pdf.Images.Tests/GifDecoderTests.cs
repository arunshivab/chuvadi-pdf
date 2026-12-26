// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// 3.37.0 cp2: GifDecoder decodes the first frame of a GIF (89a/87a) — LZW
// (Appendix F), the four-pass interlace, and transparent-index alpha. Each GIF
// fixture has a PNG twin (the same pixels, which the trusted PngDecoder decodes),
// so GifDecoder.Decode must reproduce it; the interlaced fixture is confirmed to
// carry the image-descriptor interlace bit so it can only pass by de-interlacing.
// Fixtures were produced with Pillow / ImageMagick (black-box) from controlled
// sources.

using System.IO;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Images.Tests;

public sealed class GifDecoderTests
{
    private static readonly string FixtureDir =
        Path.Combine(System.AppContext.BaseDirectory, "Fixtures", "Gif");

    private static readonly string[] AnimFrames = { "anim_f0.png", "anim_f1.png", "anim_f2.png", "anim_f3.png" };

    private static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(FixtureDir, name));

    [Fact]
    public void DecodeAll_AnimatedGif_CompositesFramesWithDisposal()
    {
        System.Collections.Generic.List<ImageFrame> frames = GifDecoder.DecodeAll(Fixture("anim.gif"));

        frames.Count.Should().Be(4);
        for (int i = 0; i < frames.Count; i++)
        {
            // Each composited frame must match the oracle's seek-and-compose
            // (do-not-dispose persistence on f0/f1, restore-to-background after f2).
            ImageFrame twin = PngDecoder.Decode(Fixture(AnimFrames[i]));
            frames[i].Width.Should().Be(twin.Width);
            frames[i].Height.Should().Be(twin.Height);
            frames[i].Pixels.Pixels.ToArray().Should().Equal(twin.Pixels.Pixels.ToArray(), "frame {0} composite", i);
        }
    }

    [Fact]
    public void Decode_PlainGif_MatchesPngTwin()
    {
        ImageFrame gif = GifDecoder.Decode(Fixture("gplain.gif"));
        ImageFrame twin = PngDecoder.Decode(Fixture("gplain_twin.png"));

        gif.Width.Should().Be(twin.Width);
        gif.Height.Should().Be(twin.Height);
        gif.Pixels.Pixels.ToArray().Should().Equal(twin.Pixels.Pixels.ToArray());
    }

    [Fact]
    public void Decode_InterlacedGif_DeinterlacesToSamePixels()
    {
        byte[] gifBytes = Fixture("gintl.gif");

        // Confirm the fixture really is interlaced: the image descriptor's packed
        // byte (bit 6) is set. The descriptor begins at the 0x2C image-separator.
        int sep = System.Array.IndexOf(gifBytes, (byte)0x2C);
        ((gifBytes[sep + 9] >> 6) & 1).Should().Be(1, "the _il fixture must be an interlaced GIF");

        ImageFrame gif = GifDecoder.Decode(gifBytes);
        ImageFrame twin = PngDecoder.Decode(Fixture("gplain_twin.png"));
        gif.Pixels.Pixels.ToArray().Should().Equal(twin.Pixels.Pixels.ToArray());
    }

    [Fact]
    public void Decode_TransparentGif_MatchesTwin_AndCarriesAlpha()
    {
        ImageFrame gif = GifDecoder.Decode(Fixture("gtrans.gif"));
        ImageFrame twin = PngDecoder.Decode(Fixture("gtrans_twin.png"));

        gif.OriginalFormat.Should().Be(ImageColorFormat.Rgba32, "a transparent index yields an alpha channel");
        gif.Pixels.Pixels.ToArray().Should().Equal(twin.Pixels.Pixels.ToArray());

        // The generated fixture makes the top-left 4x4 block the transparent index.
        gif.Pixels.GetPixelBgra(0, 0).A.Should().Be(0);
        gif.Pixels.GetPixelBgra(6, 6).A.Should().Be(255);
    }

    [Fact]
    public void Decode_NotAGif_Throws()
    {
        byte[] garbage = { 0x00, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07 };
        System.Action act = () => GifDecoder.Decode(garbage);
        act.Should().Throw<ImageException>();
    }

    [Fact]
    public void Decode_TruncatedGif_ThrowsImageException()
    {
        byte[] full = Fixture("gplain.gif");
        byte[] truncated = new byte[full.Length / 2];
        System.Array.Copy(full, truncated, truncated.Length);
        System.Action act = () => GifDecoder.Decode(truncated);
        act.Should().Throw<ImageException>();
    }
}
