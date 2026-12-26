// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// 3.37.0 cp3: ImagePdfConverter.ExpandGifFrames. Default false — an animated GIF
// becomes a single page (its first frame). Set true — one page per composited
// frame, like ExpandTiffFrames.

using System;
using System.IO;
using Chuvadi.Pdf.Documents;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Authoring.Tests;

public sealed class GifExpandFramesTests
{
    private static readonly string FixtureDir =
        Path.Combine(AppContext.BaseDirectory, "Fixtures", "Embed");

    private static byte[] AnimGif() => File.ReadAllBytes(Path.Combine(FixtureDir, "anim.gif"));

    [Fact]
    public void ExpandGifFrames_DefaultFalse_YieldsFirstFrameOnly()
    {
        byte[] pdf = ImagePdfConverter.Convert(AnimGif());

        using MemoryStream ms = new MemoryStream(pdf);
        using PdfDocument doc = PdfDocument.Open(ms);
        doc.PageCount.Should().Be(1, "a GIF defaults to its first frame on one page");
    }

    [Fact]
    public void ExpandGifFrames_True_YieldsOnePagePerFrame()
    {
        byte[] pdf = ImagePdfConverter.Convert(AnimGif(), new ImagePdfOptions { ExpandGifFrames = true });

        using MemoryStream ms = new MemoryStream(pdf);
        using PdfDocument doc = PdfDocument.Open(ms);
        doc.PageCount.Should().Be(4, "the four-frame animation expands to four pages");
    }
}
