// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.88 (JBIG2) §7.4.8 (page information segment), multi-page streams.
// PHASE: 3.37.0 — multi-page handling.
//
// A JBIG2 stream may carry several pages, each introduced by a page-information segment.
// The decoder returns the first page (the embedded PDF image is one page, and a JBIG2
// file's page 0 is the conformance reference). This builds a two-page stream whose pages
// hold distinct patterns and checks that page 0 is returned.

using System;
using System.Collections.Generic;
using Chuvadi.Pdf.Filters.Jbig2;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Filters.Tests;

public sealed class Jbig2MultiPageTests
{
    private const int TypePageInformation = 48;
    private const int TypeImmediateLosslessGenericRegion = 39;

    [Fact]
    public void Decode_MultiPageStream_ReturnsTheFirstPage()
    {
        Jbig2Bitmap pageZero = PatternBitmap(24, 16, seed: 2);
        Jbig2Bitmap pageOne = PatternBitmap(24, 16, seed: 8);

        List<byte> stream = new List<byte>();
        stream.AddRange(PageInfoSegment(segmentNumber: 0, pageAssociation: 1, 24, 16));
        stream.AddRange(GenericRegionSegment(segmentNumber: 1, pageAssociation: 1, pageZero));
        stream.AddRange(PageInfoSegment(segmentNumber: 2, pageAssociation: 2, 24, 16));
        stream.AddRange(GenericRegionSegment(segmentNumber: 3, pageAssociation: 2, pageOne));

        Jbig2Bitmap page = new Jbig2Decoder().Decode(stream.ToArray(), null);

        page.Width.Should().Be(24);
        page.Height.Should().Be(16);
        for (int y = 0; y < 16; y++)
        {
            for (int x = 0; x < 24; x++)
            {
                page.Get(x, y).Should().Be(pageZero.Get(x, y), "pixel ({0},{1}) must come from page 0", x, y);
            }
        }
    }

    private static byte[] PageInfoSegment(uint segmentNumber, int pageAssociation, int width, int height)
    {
        List<byte> body = new List<byte>();
        WriteUInt32(body, (uint)width);
        WriteUInt32(body, (uint)height);
        WriteUInt32(body, 0);   // X resolution
        WriteUInt32(body, 0);   // Y resolution
        body.Add(0x00);         // flags: default pixel 0
        body.Add(0x00);         // striping information (high)
        body.Add(0x00);         // striping information (low)
        return Segment(segmentNumber, TypePageInformation, pageAssociation, body);
    }

    private static byte[] GenericRegionSegment(uint segmentNumber, int pageAssociation, Jbig2Bitmap bitmap)
    {
        TemplatePixel[] at = GenericRegion.DefaultAt(0);
        byte[] coded = GenericRegion.Encode(bitmap, 0, at, tpgdon: false);

        List<byte> body = new List<byte>();
        WriteUInt32(body, (uint)bitmap.Width);
        WriteUInt32(body, (uint)bitmap.Height);
        WriteUInt32(body, 0); // region X
        WriteUInt32(body, 0); // region Y
        body.Add(0x00);       // region flags: combine OR
        body.Add(0x00);       // generic flags: MMR 0, template 0, TPGDON 0
        foreach (TemplatePixel p in at)
        {
            body.Add(unchecked((byte)(sbyte)p.Dx));
            body.Add(unchecked((byte)(sbyte)p.Dy));
        }

        body.AddRange(coded);
        return Segment(segmentNumber, TypeImmediateLosslessGenericRegion, pageAssociation, body);
    }

    private static byte[] Segment(uint segmentNumber, int type, int pageAssociation, List<byte> data)
    {
        List<byte> segment = new List<byte>();
        WriteUInt32(segment, segmentNumber);
        segment.Add((byte)type); // flags: type in bits 0-5, bit 6 = 0 -> 1-byte page assoc
        segment.Add(0x00);       // referred-to count 0
        segment.Add((byte)pageAssociation);
        WriteUInt32(segment, (uint)data.Count);
        segment.AddRange(data);
        return segment.ToArray();
    }

    private static void WriteUInt32(List<byte> output, uint value)
    {
        output.Add((byte)(value >> 24));
        output.Add((byte)(value >> 16));
        output.Add((byte)(value >> 8));
        output.Add((byte)value);
    }

    private static Jbig2Bitmap PatternBitmap(int width, int height, int seed)
    {
        Random rng = new Random(seed);
        Jbig2Bitmap bitmap = new Jbig2Bitmap(width, height);
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                bitmap.Set(x, y, rng.NextDouble() < 0.3 ? 1 : 0);
            }
        }

        return bitmap;
    }
}
