// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.88 (JBIG2) §7.4.7 (generic refinement region segment), §6.3
//        (generic refinement procedure), §8.2 (auxiliary-buffer page model).
// PHASE: 3.37.0 — standalone generic refinement region segment.
//
// Exercises the generic refinement region SEGMENT through the full decoder: the segment
// parse, the reference selection (a referred region's stored buffer, or the page bitmap
// under the region when none is referred), the §6.3 refinement decode, and the composite
// back onto the page. A reference bitmap R is drawn by a generic region, then refined
// into a different bitmap T by a refinement region that REPLACEs the page — so the page
// ending as T (not R) proves the refinement ran against the intended reference.

using System;
using System.Collections.Generic;
using Chuvadi.Pdf.Filters.Jbig2;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Filters.Tests;

public sealed class Jbig2RefinementRegionTests
{
    private const int TypeImmediateLosslessGenericRegion = 39;
    private const int TypeImmediateGenericRefinementRegion = 42;
    private const int RegionReplaceOp = 4;

    [Fact]
    public void RefinementRegion_RefersToAnotherRegionBuffer_RefinesThatReference()
    {
        Jbig2Bitmap reference = RandomBitmap(24, 16, seed: 3, density: 0.35);
        Jbig2Bitmap target = RandomBitmap(24, 16, seed: 9, density: 0.4);

        // Segment 0 draws the reference; segment 1 refines it (by referring to segment 0)
        // into the target and REPLACEs the page.
        List<byte> stream = new List<byte>();
        stream.AddRange(GenericRegionSegment(segmentNumber: 0, reference));
        stream.AddRange(RefinementRegionSegment(
            segmentNumber: 1, referredSegment: 0, target, reference));

        Jbig2Bitmap page = new Jbig2Decoder().Decode(stream.ToArray(), null);

        AssertSamePixels(target, page);
    }

    [Fact]
    public void RefinementRegion_WithNoReferredSegment_RefinesThePageUnderTheRegion()
    {
        Jbig2Bitmap reference = RandomBitmap(20, 20, seed: 13, density: 0.3);
        Jbig2Bitmap target = RandomBitmap(20, 20, seed: 27, density: 0.45);

        // Segment 1 refers to no region, so its reference is the page bitmap under the
        // region (which segment 0 drew = the reference bitmap).
        List<byte> stream = new List<byte>();
        stream.AddRange(GenericRegionSegment(segmentNumber: 0, reference));
        stream.AddRange(RefinementRegionSegment(
            segmentNumber: 1, referredSegment: null, target, reference));

        Jbig2Bitmap page = new Jbig2Decoder().Decode(stream.ToArray(), null);

        AssertSamePixels(target, page);
    }

    // Immediate lossless generic region (type 39, template 0) that draws the bitmap at
    // (0,0) with the OR operator, so against a blank page the page becomes the bitmap.
    private static byte[] GenericRegionSegment(uint segmentNumber, Jbig2Bitmap bitmap)
    {
        TemplatePixel[] at = GenericRegion.DefaultAt(0);
        byte[] coded = GenericRegion.Encode(bitmap, 0, at, tpgdon: false);

        List<byte> region = new List<byte>();
        WriteRegionInfo(region, bitmap.Width, bitmap.Height, 0, 0, combinationOperator: 0);
        region.Add(0x00); // generic flags: MMR 0, template 0, TPGDON 0
        foreach (TemplatePixel p in at)
        {
            region.Add(unchecked((byte)(sbyte)p.Dx));
            region.Add(unchecked((byte)(sbyte)p.Dy));
        }

        region.AddRange(coded);
        return Segment(segmentNumber, TypeImmediateLosslessGenericRegion, referredSegment: null, region);
    }

    // Immediate generic refinement region (type 42, template 1 = no AT) that refines the
    // reference into the target and REPLACEs the page at (0,0).
    private static byte[] RefinementRegionSegment(
        uint segmentNumber, uint? referredSegment, Jbig2Bitmap target, Jbig2Bitmap reference)
    {
        byte[] coded = RefinementRegion.Encode(
            target, template: 1, reference, dx: 0, dy: 0, tpgron: false, RefinementRegion.DefaultAt(1));

        List<byte> region = new List<byte>();
        WriteRegionInfo(region, target.Width, target.Height, 0, 0, RegionReplaceOp);
        region.Add(0x01); // refinement flags: GRTEMPLATE 1, TPGRON 0 (no AT pixels follow)
        region.AddRange(coded);
        return Segment(segmentNumber, TypeImmediateGenericRefinementRegion, referredSegment, region);
    }

    private static void WriteRegionInfo(List<byte> output, int width, int height, int x, int y, int combinationOperator)
    {
        WriteUInt32(output, (uint)width);
        WriteUInt32(output, (uint)height);
        WriteUInt32(output, (uint)x);
        WriteUInt32(output, (uint)y);
        output.Add((byte)(combinationOperator & 0x07));
    }

    private static byte[] Segment(uint segmentNumber, int type, uint? referredSegment, List<byte> data)
    {
        List<byte> segment = new List<byte>();
        WriteUInt32(segment, segmentNumber);
        segment.Add((byte)type); // flags: type in bits 0-5, bit 6 = 0 -> 1-byte page assoc
        int referredCount = referredSegment is null ? 0 : 1;
        segment.Add((byte)(referredCount << 5)); // referred-to count (<=4) and retain flags
        if (referredSegment is uint r)
        {
            segment.Add((byte)r); // 1-byte referred-to number (this segment's number <= 256)
        }

        segment.Add(0x01); // page association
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

    private static Jbig2Bitmap RandomBitmap(int width, int height, int seed, double density)
    {
        Random rng = new Random(seed);
        Jbig2Bitmap bitmap = new Jbig2Bitmap(width, height);
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                bitmap.Set(x, y, rng.NextDouble() < density ? 1 : 0);
            }
        }

        return bitmap;
    }

    private static void AssertSamePixels(Jbig2Bitmap expected, Jbig2Bitmap actual)
    {
        actual.Width.Should().Be(expected.Width);
        actual.Height.Should().Be(expected.Height);
        for (int y = 0; y < expected.Height; y++)
        {
            for (int x = 0; x < expected.Width; x++)
            {
                actual.Get(x, y).Should().Be(expected.Get(x, y), "pixel ({0},{1})", x, y);
            }
        }
    }
}
