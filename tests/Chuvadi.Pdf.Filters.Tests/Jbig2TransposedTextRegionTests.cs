// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.88 (JBIG2) §6.4.5 — transposed text-region symbol placement.
// PHASE: 3.37.0 — JBIG2 transposed text regions.

using System.Collections.Generic;
using System.IO;
using Chuvadi.Pdf.Filters.Jbig2;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Filters.Tests;

public sealed class Jbig2TransposedTextRegionTests
{
    // One instance of a 1x1 symbol decoded at S=2, T=5. Non-transposed places its
    // top-left corner at (S, T) = (2, 5); transposed swaps the axes to (T, S) = (5, 2).
    // REFCORNER = TOPLEFT (1), one strip, so the S advance is irrelevant and the test
    // isolates the axis swap itself.

    [Fact]
    public void NonTransposed_PlacesAtSByT()
    {
        Jbig2Bitmap region = DecodeSingleInstance(transposed: false);
        region.Get(2, 5).Should().Be(1);
        region.Get(5, 2).Should().Be(0);
    }

    [Fact]
    public void Transposed_PlacesAtTByS()
    {
        Jbig2Bitmap region = DecodeSingleInstance(transposed: true);
        region.Get(5, 2).Should().Be(1);
        region.Get(2, 5).Should().Be(0);
    }

    private static Jbig2Bitmap DecodeSingleInstance(bool transposed)
    {
        Jbig2Bitmap symbol = new Jbig2Bitmap(1, 1);
        symbol.Set(0, 0, 1);
        List<Jbig2Bitmap> symbols = new List<Jbig2Bitmap> { symbol };

        byte[] body = EncodeBody();

        MemoryStream header = new MemoryStream();
        WriteUInt32(header, 16); // region width
        WriteUInt32(header, 16); // region height
        WriteUInt32(header, 0);  // region X
        WriteUInt32(header, 0);  // region Y
        header.WriteByte(0);     // external combination operator

        // Text-region flags: REFCORNER TOPLEFT (bits 4-5 = 01), TRANSPOSED at bit 6.
        int flags = 0x0010 | (transposed ? 0x0040 : 0x0000);
        header.WriteByte((byte)(flags >> 8));
        header.WriteByte((byte)(flags & 0xFF));

        WriteUInt32(header, 1); // SBNUMINSTANCES

        byte[] headerBytes = header.ToArray();
        byte[] data = new byte[headerBytes.Length + body.Length];
        headerBytes.CopyTo(data, 0);
        body.CopyTo(data, headerBytes.Length);

        RegionResult result = TextRegion.Decode(data, 0, data.Length, symbols);
        return result.Bitmap;
    }

    private static byte[] EncodeBody()
    {
        MQEncoder encoder = new MQEncoder();
        byte[] iadt = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iafs = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iads = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iaid = new byte[1 << 2]; // symCodeLen = 1 for a single symbol.

        ArithmeticIntegerCoder.Encode(encoder, iadt, 0);    // initial STRIPT delta
        ArithmeticIntegerCoder.Encode(encoder, iadt, 5);    // STRIPT -> T = 5
        ArithmeticIntegerCoder.Encode(encoder, iafs, 2);    // FIRSTS -> S = 2
        ArithmeticIntegerCoder.EncodeId(encoder, iaid, 1, 0); // symbol id 0
        ArithmeticIntegerCoder.Encode(encoder, iads, null);  // end of strip (OOB)

        return encoder.Flush();
    }

    private static void WriteUInt32(Stream stream, uint value)
    {
        stream.WriteByte((byte)(value >> 24));
        stream.WriteByte((byte)(value >> 16));
        stream.WriteByte((byte)(value >> 8));
        stream.WriteByte((byte)value);
    }
}
