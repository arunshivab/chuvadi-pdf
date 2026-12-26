// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// 3.37.0 cp1: PngDecoder now de-interlaces Adam7 (interlace method 1, PNG §2.6 /
// RFC 2083). Each fixture is a pair: the same image encoded non-interlaced
// (_ni, IHDR interlace byte 0) and Adam7-interlaced (_il, byte 1). Decoding the
// interlaced image must reproduce exactly the pixels of its non-interlaced twin
// — which the existing non-interlaced path already decodes correctly — across
// colour types (grayscale, gray+alpha, RGB, RGBA, palette), bit depths (4, 8,
// 16) and awkward sizes that leave several Adam7 passes empty or one-pixel wide.
// Fixtures were produced with ImageMagick (black-box) from controlled sources.

using System.IO;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Images.Tests;

public sealed class Adam7PngDecoderTests
{
    private static readonly string FixtureDir =
        Path.Combine(System.AppContext.BaseDirectory, "Fixtures", "Adam7");

    [Theory]
    [InlineData("rgb8")]    // colour type 2, 8-bit
    [InlineData("rgba8")]   // colour type 6, 8-bit
    [InlineData("gray0")]   // colour type 0, 8-bit
    [InlineData("graya4")]  // colour type 4 (gray+alpha), 8-bit
    [InlineData("pal8")]    // colour type 3, 8-bit palette
    [InlineData("pal4")]    // colour type 3, 4-bit palette (sub-byte samples)
    [InlineData("rgb16")]   // colour type 2, 16-bit
    [InlineData("t1x1")]    // 1x1 — only the first Adam7 pass is non-empty
    [InlineData("t5x3")]    // tiny — several passes empty
    [InlineData("t9x1")]    // single row — row passes collapse
    [InlineData("t8x8")]    // exactly one 8x8 Adam7 block
    public void Adam7_DecodesIdenticallyToNonInterlaced(string label)
    {
        byte[] niBytes = File.ReadAllBytes(Path.Combine(FixtureDir, label + "_ni.png"));
        byte[] ilBytes = File.ReadAllBytes(Path.Combine(FixtureDir, label + "_il.png"));

        // Confirm we are really comparing Adam7 against a non-interlaced twin.
        // The IHDR interlace method byte sits at offset 28 (8-byte signature +
        // 4-byte length + 4-byte "IHDR" + 12 bytes of IHDR data before it).
        InterlaceByte(niBytes).Should().Be(0, "the _ni fixture must be non-interlaced");
        InterlaceByte(ilBytes).Should().Be(1, "the _il fixture must be Adam7-interlaced");

        ImageFrame ni = PngDecoder.Decode(niBytes);
        ImageFrame il = PngDecoder.Decode(ilBytes);

        il.Width.Should().Be(ni.Width);
        il.Height.Should().Be(ni.Height);
        il.Pixels.Pixels.ToArray().Should().Equal(ni.Pixels.Pixels.ToArray());
    }

    private static int InterlaceByte(byte[] png) => png[28];
}
