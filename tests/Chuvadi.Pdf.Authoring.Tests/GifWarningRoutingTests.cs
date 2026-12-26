// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// 3.37.0 cp8 (D-731, F-3): decode warnings reach the converter's caller.
// ImagePdfOptions.OnWarning carries them; with no sink, ExpandGifFrames refuses
// a GIF whose later frame is damaged (as cp3 did) instead of silently writing a
// shorter PDF. Before cp8 the no-sink case wrote 1 page with no warning.

using System;
using System.Collections.Generic;
using System.IO;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Images;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Authoring.Tests;

public sealed class GifWarningRoutingTests
{
    // A 2-frame GIF: a valid 1×1 first frame, then a frame whose descriptor
    // claims 40000×40000. DecodeAll decodes the first and refuses the second,
    // returning one frame plus one warning (O-1).
    private static byte[] DamagedLaterFrameGif()
    {
        List<byte> b = new List<byte>();
        b.AddRange(new byte[] { (byte)'G', (byte)'I', (byte)'F', (byte)'8', (byte)'9', (byte)'a' });
        b.AddRange(new byte[] { 0x01, 0x00, 0x01, 0x00 }); // screen 1×1
        b.Add(0x80); // global colour table present, 2 entries
        b.Add(0x00); // background index
        b.Add(0x00); // aspect ratio
        b.AddRange(new byte[] { 0x00, 0x00, 0x00, 0xFF, 0xFF, 0xFF }); // GCT: black, white

        // Frame 0: valid 1×1.
        AddImageDescriptor(b, 1, 1);
        b.AddRange(new byte[] { 0x02, 0x02, 0x44, 0x01, 0x00 }); // LZW for one pixel, index 0

        // Frame 1: descriptor claims 40000×40000 → refused before allocating.
        AddImageDescriptor(b, 40000, 40000);
        b.AddRange(new byte[] { 0x02, 0x02, 0x44, 0x01, 0x00 });

        b.Add(0x3B); // trailer
        return b.ToArray();
    }

    private static void AddImageDescriptor(List<byte> b, int w, int h)
    {
        b.Add(0x2C);                              // image separator
        b.AddRange(new byte[] { 0x00, 0x00, 0x00, 0x00 }); // left, top
        b.Add((byte)(w & 0xFF));
        b.Add((byte)((w >> 8) & 0xFF));
        b.Add((byte)(h & 0xFF));
        b.Add((byte)((h >> 8) & 0xFF));
        b.Add(0x00);                              // packed: no local table, not interlaced
    }

    [Fact]
    public void ExpandGifFrames_DamagedLaterFrame_NoSink_Throws()
    {
        byte[] gif = DamagedLaterFrameGif();

        Action act = () => ImagePdfConverter.Convert(gif, new ImagePdfOptions { ExpandGifFrames = true });

        act.Should().Throw<ImageException>(
            "with no OnWarning sink a damaged later frame must refuse the file, not silently drop frames");
    }

    [Fact]
    public void ExpandGifFrames_DamagedLaterFrame_WithSink_KeepsGoodFramesAndWarns()
    {
        byte[] gif = DamagedLaterFrameGif();
        List<string> warnings = new List<string>();

        byte[] pdf = ImagePdfConverter.Convert(
            gif, new ImagePdfOptions { ExpandGifFrames = true, OnWarning = warnings.Add });

        using MemoryStream ms = new MemoryStream(pdf);
        using PdfDocument doc = PdfDocument.Open(ms);
        doc.PageCount.Should().Be(1, "the one good frame is kept");
        warnings.Should().NotBeEmpty("the dropped frame is reported through OnWarning");
    }

    // A single-frame GIF whose 2×2 frame carries an LZW stream that emits no
    // pixels (clear, end): decoding leaves the frame short and reports one warning
    // ("ended early") — it does not throw. Used to prove the single-frame
    // conversion path refuses with no sink (G-3).
    private static byte[] SingleFrameTruncatedGif()
    {
        List<byte> b = new List<byte>();
        b.AddRange(new byte[] { (byte)'G', (byte)'I', (byte)'F', (byte)'8', (byte)'9', (byte)'a' });
        b.AddRange(new byte[] { 0x02, 0x00, 0x02, 0x00 }); // screen 2×2
        b.Add(0x80); // global colour table present, 2 entries
        b.Add(0x00); // background index
        b.Add(0x00); // aspect ratio
        b.AddRange(new byte[] { 0x00, 0x00, 0x00, 0xFF, 0xFF, 0xFF }); // GCT: black, white

        AddImageDescriptor(b, 2, 2);
        b.AddRange(new byte[] { 0x02, 0x01, 0x2C, 0x00 }); // LZW: clear, end — no pixels

        b.Add(0x3B); // trailer
        return b.ToArray();
    }

    [Fact]
    public void Convert_SingleFrameTruncated_NoSink_Throws()
    {
        // G-3 (D-755): the default (non-expand) conversion path applies the same
        // no-sink rule as ExpandGifFrames. With no OnWarning sink a truncated
        // single-frame GIF must refuse, not silently write a page whose missing
        // pixels are filled with palette index 0.
        byte[] gif = SingleFrameTruncatedGif();

        Action act = () => ImagePdfConverter.Convert(gif, new ImagePdfOptions());

        act.Should().Throw<ImageException>(
            "with no OnWarning sink a truncated single-frame GIF must refuse the file, not write a part-filled page");
    }

    [Fact]
    public void Convert_SingleFrameTruncated_WithSink_WritesAndWarns()
    {
        byte[] gif = SingleFrameTruncatedGif();
        List<string> warnings = new List<string>();

        byte[] pdf = ImagePdfConverter.Convert(gif, new ImagePdfOptions { OnWarning = warnings.Add });

        using MemoryStream ms = new MemoryStream(pdf);
        using PdfDocument doc = PdfDocument.Open(ms);
        doc.PageCount.Should().Be(1, "with a sink the partial image is written as one page");
        warnings.Should().NotBeEmpty("the truncation is reported through OnWarning");
    }

    [Fact]
    public void Convert_WithDecodeLimits_IsHonouredThroughTheConverter()
    {
        // DecodeLimits flows through ImagePdfConverter to the decoder: a hard
        // frame-count limit refuses the file even when a warning sink is set
        // (a count-limit breach is fatal, unlike a single damaged frame).
        byte[] gif = DamagedLaterFrameGif();

        Action act = () => ImagePdfConverter.Convert(
            gif,
            new ImagePdfOptions { ExpandGifFrames = true, OnWarning = _ => { }, DecodeLimits = new ImageDecodeLimits { MaxFrames = 1 } });

        act.Should().Throw<ImageException>("DecodeLimits is honoured through ImagePdfConverter");
    }
}
