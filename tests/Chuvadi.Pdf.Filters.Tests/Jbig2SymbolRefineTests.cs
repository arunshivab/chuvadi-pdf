// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.88 (JBIG2) §6.5.8.2 (REFAGG symbol bitmap), §7.4.2 (segment).
// PHASE: 3.37.0 — JBIG2 refinement/aggregate symbol dictionary (REFAGGNINST = 1).

using System.Collections.Generic;
using System.IO;
using Chuvadi.Pdf.Filters.Jbig2;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Filters.Tests;

public sealed class Jbig2SymbolRefineTests
{
    [Fact]
    public void RefAggSymbol_IsRefinementOfInputSymbol()
    {
        // One input symbol (3x3, top-left pixel set). One new symbol coded as a
        // refinement of it (REFAGGNINST = 1) whose target has the bottom-right pixel
        // set instead. The dictionary exports only the new symbol.
        Jbig2Bitmap reference = new Jbig2Bitmap(3, 3);
        reference.Set(0, 0, 1);
        Jbig2Bitmap target = new Jbig2Bitmap(3, 3);
        target.Set(2, 2, 1);

        byte[] data = BuildSegment(reference, target);
        List<Jbig2Bitmap> exported = SymbolDictionary.Decode(
            data, 0, data.Length, new List<Jbig2Bitmap> { reference });

        exported.Count.Should().Be(1);
        exported[0].Width.Should().Be(3);
        exported[0].Height.Should().Be(3);
        exported[0].Get(2, 2).Should().Be(1); // refined pixel
        exported[0].Get(0, 0).Should().Be(0); // the base's set pixel is not present
    }

    [Fact]
    public void RefAggSymbol_Aggregate_PlacesMultipleInstances()
    {
        // One input symbol A (2x2 diagonal). One new symbol coded as REFAGGNINST = 2: two
        // unrefined instances of A placed side by side (S = 0 and S = 2) on a 4x2 bitmap.
        Jbig2Bitmap a = new Jbig2Bitmap(2, 2);
        a.Set(0, 0, 1);
        a.Set(1, 1, 1);

        byte[] data = BuildAggregateSegment();
        List<Jbig2Bitmap> exported = SymbolDictionary.Decode(
            data, 0, data.Length, new List<Jbig2Bitmap> { a });

        exported.Count.Should().Be(1);
        Jbig2Bitmap aggregate = exported[0];
        aggregate.Width.Should().Be(4);
        aggregate.Height.Should().Be(2);

        // A at (0,0) and A at (2,0): diagonals in both halves, everything else clear.
        aggregate.Get(0, 0).Should().Be(1);
        aggregate.Get(1, 1).Should().Be(1);
        aggregate.Get(2, 0).Should().Be(1);
        aggregate.Get(3, 1).Should().Be(1);
        aggregate.Get(1, 0).Should().Be(0);
        aggregate.Get(0, 1).Should().Be(0);
        aggregate.Get(3, 0).Should().Be(0);
        aggregate.Get(2, 1).Should().Be(0);
    }

    // A REFAGG dictionary (one input symbol, one new aggregate symbol of two instances).
    // symCodeLen = max(1, ceil(log2(1 input + 1 new))) = 1.
    private static byte[] BuildAggregateSegment()
    {
        MQEncoder enc = new MQEncoder();
        byte[] iadh = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iadw = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iaex = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iaai = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iadt = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iafs = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iads = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iari = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iaid = new byte[1 << 2];

        ArithmeticIntegerCoder.Encode(enc, iadh, 2); // HCHEIGHT = 2
        ArithmeticIntegerCoder.Encode(enc, iadw, 4); // SYMWIDTH = 4

        // Aggregate symbol: REFAGGNINST = 2, decoded as a one-strip text region.
        ArithmeticIntegerCoder.Encode(enc, iaai, 2);
        ArithmeticIntegerCoder.Encode(enc, iadt, 0);     // initial STRIPT
        ArithmeticIntegerCoder.Encode(enc, iadt, 0);     // STRIPT delta -> T = 0
        ArithmeticIntegerCoder.Encode(enc, iafs, 0);     // FIRSTS -> S = 0
        ArithmeticIntegerCoder.EncodeId(enc, iaid, 1, 0); // instance 0 -> symbol 0 (A)
        ArithmeticIntegerCoder.Encode(enc, iari, 0);     // RI = 0 (unrefined)
        ArithmeticIntegerCoder.Encode(enc, iads, 1);     // IDS -> next instance at S = 2
        ArithmeticIntegerCoder.EncodeId(enc, iaid, 1, 0); // instance 1 -> symbol 0 (A)
        ArithmeticIntegerCoder.Encode(enc, iari, 0);     // RI = 0
        ArithmeticIntegerCoder.Encode(enc, iads, null);  // end of strip

        ArithmeticIntegerCoder.Encode(enc, iadw, null); // end of height class

        ArithmeticIntegerCoder.Encode(enc, iaex, 1); // skip the input symbol
        ArithmeticIntegerCoder.Encode(enc, iaex, 1); // export the new aggregate symbol
        byte[] body = enc.Flush();

        MemoryStream segment = new MemoryStream();
        int flags = 0x0002; // SDREFAGG
        segment.WriteByte((byte)(flags >> 8));
        segment.WriteByte((byte)(flags & 0xFF));

        foreach (TemplatePixel p in GenericRegion.DefaultAt(0))
        {
            segment.WriteByte((byte)p.Dx);
            segment.WriteByte((byte)p.Dy);
        }

        segment.WriteByte(0xFF);
        segment.WriteByte(0xFF);
        segment.WriteByte(0xFF);
        segment.WriteByte(0xFF);

        WriteUInt32(segment, 1); // SDNUMEXSYMS
        WriteUInt32(segment, 1); // SDNUMNEWSYMS
        segment.Write(body, 0, body.Length);
        return segment.ToArray();
    }

    private static byte[] BuildSegment(Jbig2Bitmap reference, Jbig2Bitmap target)
    {
        // symCodeLen = max(1, ceil(log2(inputCount + newCount))) = max(1, ceil(log2(2))) = 1.
        MQEncoder enc = new MQEncoder();
        byte[] iadh = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iadw = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iaex = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iaai = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iardx = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iardy = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iaid = new byte[1 << 2];
        byte[] refinementCx = new byte[RefinementRegion.ContextSize(0)];
        TemplatePixel[] sdrAt = RefinementRegion.DefaultAt(0);

        ArithmeticIntegerCoder.Encode(enc, iadh, 3); // HCDH -> HCHEIGHT = 3
        ArithmeticIntegerCoder.Encode(enc, iadw, 3); // DW -> SYMWIDTH = 3

        ArithmeticIntegerCoder.Encode(enc, iaai, 1);     // REFAGGNINST = 1
        ArithmeticIntegerCoder.EncodeId(enc, iaid, 1, 0); // symbol id 0 -> the input symbol
        ArithmeticIntegerCoder.Encode(enc, iardx, 0);
        ArithmeticIntegerCoder.Encode(enc, iardy, 0);
        RefinementRegion.EncodeInto(enc, refinementCx, target, 0, reference, 0, 0, tpgron: false, sdrAt);

        ArithmeticIntegerCoder.Encode(enc, iadw, null); // end of height class

        ArithmeticIntegerCoder.Encode(enc, iaex, 1); // skip input symbol (export flag false)
        ArithmeticIntegerCoder.Encode(enc, iaex, 1); // export the new symbol (export flag true)
        byte[] body = enc.Flush();

        MemoryStream segment = new MemoryStream();
        // flags: SDREFAGG (bit 1); SDHUFF 0, SDTEMPLATE 0, SDRTEMPLATE 0.
        int flags = 0x0002;
        segment.WriteByte((byte)(flags >> 8));
        segment.WriteByte((byte)(flags & 0xFF));

        // Symbol dictionary AT flags (SDHUFF 0, SDTEMPLATE 0 -> 8 bytes). Nominal values;
        // unused because SDREFAGG selects refinement coding, but present in the segment.
        foreach (TemplatePixel p in GenericRegion.DefaultAt(0))
        {
            segment.WriteByte((byte)p.Dx);
            segment.WriteByte((byte)p.Dy);
        }

        // Refinement AT flags (SDREFAGG 1, SDRTEMPLATE 0 -> 4 bytes): nominal (-1,-1),(-1,-1).
        segment.WriteByte(0xFF);
        segment.WriteByte(0xFF);
        segment.WriteByte(0xFF);
        segment.WriteByte(0xFF);

        WriteUInt32(segment, 1); // SDNUMEXSYMS
        WriteUInt32(segment, 1); // SDNUMNEWSYMS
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
