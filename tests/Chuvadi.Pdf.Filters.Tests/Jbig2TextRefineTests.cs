// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.88 (JBIG2) §6.4.11 (symbol instance refinement), §7.4.3 (segment).
// PHASE: 3.37.0 — JBIG2 text-region refinement (SBREFINE, arithmetic path).

using System.Collections.Generic;
using System.IO;
using Chuvadi.Pdf.Filters.Jbig2;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Filters.Tests;

public sealed class Jbig2TextRefineTests
{
    [Fact]
    public void Refined_Instance_PlacesRefinedBitmapNotBase()
    {
        // Base symbol has its top-left pixel set; the refined bitmap has its
        // bottom-right pixel set instead. A correct SBREFINE decode places the refined
        // bitmap (distinct from the base) at (S, T) = (2, 5).
        Jbig2Bitmap baseSymbol = new Jbig2Bitmap(2, 2);
        baseSymbol.Set(0, 0, 1);
        Jbig2Bitmap refined = new Jbig2Bitmap(2, 2);
        refined.Set(1, 1, 1);

        byte[] data = BuildSegment(baseSymbol, refined, refine: true);
        RegionResult result = TextRegion.Decode(data, 0, data.Length, new List<Jbig2Bitmap> { baseSymbol });

        result.Bitmap.Get(3, 6).Should().Be(1); // refined (1,1)
        result.Bitmap.Get(2, 5).Should().Be(0); // base's set pixel is NOT placed
        result.Bitmap.Get(3, 5).Should().Be(0);
        result.Bitmap.Get(2, 6).Should().Be(0);
    }

    [Fact]
    public void RefineFlagZero_PlacesBaseSymbol()
    {
        // SBREFINE is set but the instance's RI flag is 0, so the base symbol is used.
        Jbig2Bitmap baseSymbol = new Jbig2Bitmap(2, 2);
        baseSymbol.Set(0, 0, 1);
        Jbig2Bitmap refined = new Jbig2Bitmap(2, 2); // unused when refine=false

        byte[] data = BuildSegment(baseSymbol, refined, refine: false);
        RegionResult result = TextRegion.Decode(data, 0, data.Length, new List<Jbig2Bitmap> { baseSymbol });

        result.Bitmap.Get(2, 5).Should().Be(1); // base (0,0) placed at (S, T)
        result.Bitmap.Get(3, 6).Should().Be(0);
    }

    private static byte[] BuildSegment(Jbig2Bitmap baseSymbol, Jbig2Bitmap refined, bool refine)
    {
        MQEncoder enc = new MQEncoder();
        byte[] iadt = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iafs = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iads = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iaid = new byte[1 << 2];
        byte[] iari = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iardw = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iardh = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iardx = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iardy = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] refinementCx = new byte[RefinementRegion.ContextSize(0)];
        TemplatePixel[] sbrAt = RefinementRegion.DefaultAt(0);

        ArithmeticIntegerCoder.Encode(enc, iadt, 0);  // initial STRIPT
        ArithmeticIntegerCoder.Encode(enc, iadt, 5);  // STRIPT -> T = 5
        ArithmeticIntegerCoder.Encode(enc, iafs, 2);  // FIRSTS -> S = 2
        ArithmeticIntegerCoder.EncodeId(enc, iaid, 1, 0);

        ArithmeticIntegerCoder.Encode(enc, iari, refine ? 1 : 0);
        if (refine)
        {
            ArithmeticIntegerCoder.Encode(enc, iardw, 0);
            ArithmeticIntegerCoder.Encode(enc, iardh, 0);
            ArithmeticIntegerCoder.Encode(enc, iardx, 0);
            ArithmeticIntegerCoder.Encode(enc, iardy, 0);
            RefinementRegion.EncodeInto(enc, refinementCx, refined, 0, baseSymbol, 0, 0, tpgron: false, sbrAt);
        }

        ArithmeticIntegerCoder.Encode(enc, iads, null); // end of strip
        byte[] body = enc.Flush();

        MemoryStream segment = new MemoryStream();
        WriteUInt32(segment, 8); // region width
        WriteUInt32(segment, 8); // region height
        WriteUInt32(segment, 0);
        WriteUInt32(segment, 0);
        segment.WriteByte(0); // external combination operator

        // flags: SBREFINE (bit 1) + REFCORNER TOPLEFT (bits 4-5 = 01); SBRTEMPLATE 0.
        int flags = 0x0002 | 0x0010;
        segment.WriteByte((byte)(flags >> 8));
        segment.WriteByte((byte)(flags & 0xFF));

        // Refinement AT flags (SBREFINE=1, SBRTEMPLATE=0): nominal (-1,-1),(-1,-1).
        segment.WriteByte(0xFF);
        segment.WriteByte(0xFF);
        segment.WriteByte(0xFF);
        segment.WriteByte(0xFF);

        WriteUInt32(segment, 1); // SBNUMINSTANCES
        segment.Write(body, 0, body.Length);
        return segment.ToArray();
    }

    private static void WriteUInt32(Stream stream, uint value)
    {
        stream.WriteByte((byte)(value >> 24));
        stream.WriteByte((byte)(value >> 16));
        stream.WriteByte((byte)(value >> 8));
        stream.WriteByte((byte)value);
    }
}
