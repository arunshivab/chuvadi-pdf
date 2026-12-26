// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// 3.37.0 cp2: embedding coverage.
//   - cp1 gap (D-690): embedding an Adam7-interlaced PNG must produce the same
//     image XObject samples as embedding its non-interlaced twin — the embedder's
//     raw-IDAT fast path is gated on the non-interlaced case, so an interlaced
//     PNG goes through full decode + re-embed, and the pixels are identical.
//   - GIF embedding: a transparent GIF yields a soft-mask image; an opaque one
//     does not.

using System.IO;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Authoring.Tests;

public sealed class ImageEmbedInterlaceGifTests
{
    private static readonly string FixtureDir =
        Path.Combine(System.AppContext.BaseDirectory, "Fixtures", "Embed");

    private static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(FixtureDir, name));

    [Fact]
    public void EmbedAdam7Png_ProducesSameSamplesAsNonInterlacedTwin()
    {
        // An RGBA (colour type 6) PNG is never raw-IDAT fast-pathed (that path is
        // 8-bit truecolour type 2 only), so both the interlaced and the
        // non-interlaced twin go through full decode + re-embed. Identical pixels
        // therefore produce byte-identical image samples and soft-mask samples —
        // which can only hold if the interlaced PNG de-interlaced correctly.
        EmbeddedImage ni = ImageEmbedder.Build(Fixture("rgba8_ni.png"));
        EmbeddedImage il = ImageEmbedder.Build(Fixture("rgba8_il.png"));

        il.Width.Should().Be(ni.Width);
        il.Height.Should().Be(ni.Height);
        il.ImageData.Should().Equal(ni.ImageData, "the interlaced PNG re-embeds to the same image samples as its twin");
        il.MaskDictionary.Should().NotBeNull("the RGBA source has an alpha channel");
        il.MaskData.Should().Equal(ni.MaskData, "the interlaced PNG re-embeds to the same soft-mask samples as its twin");
    }

    [Fact]
    public void EmbedTransparentGif_ProducesSoftMask()
    {
        EmbeddedImage e = ImageEmbedder.Build(Fixture("gtrans.gif"));

        e.Width.Should().Be(13);
        e.Height.Should().Be(11);
        e.MaskDictionary.Should().NotBeNull("the GIF's transparent index becomes a soft mask");
        e.MaskData.Length.Should().BeGreaterThan(0);
    }

    [Fact]
    public void EmbedOpaqueGif_HasNoSoftMask()
    {
        EmbeddedImage e = ImageEmbedder.Build(Fixture("gplain.gif"));

        e.Width.Should().Be(13);
        e.Height.Should().Be(11);
        e.MaskDictionary.Should().BeNull("an opaque GIF has no transparency");
    }
}
