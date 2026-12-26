// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.88 (JBIG2) §6.4.11 (text-region refinement), §6.5.8.2 (symbol-dictionary
//        refinement/aggregate), §7.4.3 / §7.4.2 (segment syntax). CLEAN-ROOM: built from T.88.
// PHASE: 3.37.0 — Huffman-coded refinement (SBHUFF+SBREFINE, SDHUFF+SDREFAGG).
//
// Both tests build a real base bitmap R and a different target bitmap T, encode T as a
// generic refinement of R with the shared RefinementRegion encoder (the exact inverse of
// the decoder), splice those bytes into a byte-aligned Huffman segment, and confirm the
// decoder reproduces T exactly — proving the Huffman refine flag, the RDW/RDH/RDX/RDY and
// BMSIZE Huffman fields, and the arithmetic refinement sub-stream are all wired correctly.

using System.Collections.Generic;
using System.IO;
using Chuvadi.Pdf.Filters.Jbig2;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Filters.Tests;

public sealed class Jbig2HuffmanRefinementTests
{
    // Text region (§6.4.11): SBHUFF=1, SBREFINE=1. One instance of symbol 1 (R) is refined
    // into T and placed at the top-left of the region. SBRTEMPLATE=1 (no refinement AT flags).
    [Fact]
    public void HuffmanTextRegion_RefinesPlacedInstance()
    {
        Jbig2Bitmap reference = MakeBitmap(4, 4, "1000 0100 0010 0001"); // diagonal
        Jbig2Bitmap target = MakeBitmap(4, 4, "1111 1001 1001 1111");    // a box: distinct from R

        TemplatePixel[] at = RefinementRegion.DefaultAt(1);
        byte[] refinement = RefinementRegion.Encode(target, 1, reference, 0, 0, tpgron: false, at);

        Jbig2Bitmap blank = new Jbig2Bitmap(4, 4);
        List<Jbig2Bitmap> symbols = new List<Jbig2Bitmap> { blank, reference };

        byte[] data = BuildTextRegionSegment(refinement);
        RegionResult result = TextRegion.Decode(data, 0, data.Length, symbols);

        AssertRegionContains(result.Bitmap, target, 0, 0);
    }

    // Symbol dictionary (§6.5.8.2.2): SDHUFF=1, SDREFAGG=1, REFAGGNINST=1. The one new symbol
    // is a refinement of the single input symbol R into T. SDRTEMPLATE=1 (no refinement AT
    // flags). The new symbol is the only exported symbol.
    [Fact]
    public void HuffmanSymbolDictionary_RefinesNewSymbol()
    {
        Jbig2Bitmap reference = MakeBitmap(3, 2, "101 010");
        Jbig2Bitmap target = MakeBitmap(3, 2, "010 101"); // distinct from R

        TemplatePixel[] at = RefinementRegion.DefaultAt(1);
        byte[] refinement = RefinementRegion.Encode(target, 1, reference, 0, 0, tpgron: false, at);

        List<Jbig2Bitmap> input = new List<Jbig2Bitmap> { reference };

        byte[] data = BuildSymbolDictionarySegment(refinement);
        List<Jbig2Bitmap> exported = SymbolDictionary.Decode(data, 0, data.Length, input);

        exported.Should().HaveCount(1);
        AssertBitmapEquals(exported[0], target);
    }

    // Symbol dictionary (§6.5.8.2.3): SDHUFF=1, SDREFAGG=1, REFAGGNINST=2. The one new symbol
    // is an aggregate: a one-strip Huffman text region that places two un-refined instances of
    // the two input symbols (A at S=0, B at S=2) into a 4x2 bitmap, so the result is A|B side
    // by side. SDRTEMPLATE=1 (no refinement AT flags); the new symbol is the only export.
    [Fact]
    public void HuffmanSymbolDictionary_DecodesAggregateSymbol()
    {
        Jbig2Bitmap a = MakeBitmap(2, 2, "10 01");
        Jbig2Bitmap b = MakeBitmap(2, 2, "01 10");
        Jbig2Bitmap expected = MakeBitmap(4, 2, "1001 0110"); // A | B

        List<Jbig2Bitmap> input = new List<Jbig2Bitmap> { a, b };

        byte[] data = BuildAggregateSymbolDictionarySegment();
        List<Jbig2Bitmap> exported = SymbolDictionary.Decode(data, 0, data.Length, input);

        exported.Should().HaveCount(1);
        AssertBitmapEquals(exported[0], expected);
    }

    private static byte[] BuildTextRegionSegment(byte[] refinement)
    {
        // Symbol-ID Huffman table (§7.4.3.1.7): 35 run-code lengths (RUNCODE1 = 1), then two
        // RUNCODE1 codes giving symbol-ID code lengths [1, 1] (codes "0", "1"); byte-aligned.
        BitBuffer table = new BitBuffer();
        for (int i = 0; i < 35; i++)
        {
            table.Write(i == 1 ? 1 : 0, 4);
        }

        table.Write(0, 1);
        table.Write(0, 1);
        byte[] tableBytes = table.ToArray();

        // Part A: initial DT (B.11 value 1 = "0"), strip DT ("0"), FS (B.6 value 0 =
        // "00"+0000000), symbol ID 1 ("1"), refine flag RI = 1, RDW/RDH/RDX/RDY (B.14 value 0
        // = "0" each), BMSIZE (B.1). Padded to a byte boundary (the decoder byte-aligns after
        // BMSIZE before the arithmetic refinement sub-stream).
        BitBuffer head = new BitBuffer();
        head.Write(0, 1);        // initial DT = 1
        head.Write(0, 1);        // strip DT = 1  -> STRIPT = 0
        head.Write(0, 2);        // FS prefix "00"
        head.Write(0, 7);        // FS offset 0
        head.Write(1, 1);        // symbol ID = "1" -> symbol 1 (R)
        head.Write(1, 1);        // RI = 1 (refine)
        head.Write(0, 1);        // RDW = 0 (B.14)
        head.Write(0, 1);        // RDH = 0
        head.Write(0, 1);        // RDX = 0
        head.Write(0, 1);        // RDY = 0
        WriteB1(head, refinement.Length); // BMSIZE
        byte[] headBytes = head.ToArray();

        // Part C: DS OOB (B.8 = "01") ends the strip.
        BitBuffer tail = new BitBuffer();
        tail.Write(0b01, 2);
        byte[] tailBytes = tail.ToArray();

        MemoryStream segment = new MemoryStream();
        WriteUInt32(segment, 8); // region width
        WriteUInt32(segment, 8); // region height
        WriteUInt32(segment, 0);
        WriteUInt32(segment, 0);
        segment.WriteByte(0); // external combination operator

        // flags: SBHUFF (bit 0) + SBREFINE (bit 1) + REFCORNER TOPLEFT (bits 4-5 = 01) +
        // SBRTEMPLATE (bit 15). = 0x8013.
        int flags = 0x0001 | 0x0002 | 0x0010 | 0x8000;
        segment.WriteByte((byte)(flags >> 8));
        segment.WriteByte((byte)(flags & 0xFF));

        // Huffman flags all 0: FS=B.6, DS=B.8, DT=B.11, RDW/RDH/RDX/RDY=B.14, RSIZE=B.1.
        segment.WriteByte(0x00);
        segment.WriteByte(0x00);

        // SBRTEMPLATE = 1, so no refinement AT flags are present.
        WriteUInt32(segment, 1); // SBNUMINSTANCES
        segment.Write(tableBytes, 0, tableBytes.Length);
        segment.Write(headBytes, 0, headBytes.Length);
        segment.Write(refinement, 0, refinement.Length);
        segment.Write(tailBytes, 0, tailBytes.Length);
        return segment.ToArray();
    }

    private static byte[] BuildSymbolDictionarySegment(byte[] refinement)
    {
        // Part A: HCDH (B.4 value 2 = "10"), DW (B.2 value 3 = "1110"+000), REFAGGNINST
        // (B.1 value 1), symbol ID (1 bit, value 0 = "0"), RDX (B.15 value 0 = "0"), RDY
        // (B.15 value 0 = "0"), BMSIZE (B.1). Padded to a byte boundary (the decoder
        // byte-aligns after BMSIZE before the arithmetic refinement sub-stream).
        BitBuffer head = new BitBuffer();
        head.Write(0b10, 2);       // HCDH = 2 -> HCHEIGHT = 2
        head.Write(0b1110, 4);     // DW line (value 3..)
        head.Write(0, 3);          // DW offset 0 -> SYMWIDTH = 3
        WriteB1(head, 1);          // REFAGGNINST = 1
        head.Write(0, 1);          // symbol ID = 0 -> reference R
        head.Write(0, 1);          // RDX = 0 (B.15)
        head.Write(0, 1);          // RDY = 0 (B.15)
        WriteB1(head, refinement.Length); // BMSIZE
        byte[] headBytes = head.ToArray();

        // Part C: DW OOB (B.2 OOB = "111111") ends the height class, then the export-flag
        // runs (B.1): 1 non-exported (the input symbol), 1 exported (the new symbol).
        BitBuffer tail = new BitBuffer();
        tail.Write(0b111111, 6);
        WriteB1(tail, 1); // non-exported run = 1
        WriteB1(tail, 1); // exported run = 1
        byte[] tailBytes = tail.ToArray();

        MemoryStream segment = new MemoryStream();

        // flags: SDHUFF (bit 0) + SDREFAGG (bit 1) + SDRTEMPLATE (bit 12). = 0x1003.
        // DH=B.4, DW=B.2, BMSIZE=B.1, AGGINST=B.1 (all selection 0).
        int flags = 0x0001 | 0x0002 | 0x1000;
        segment.WriteByte((byte)(flags >> 8));
        segment.WriteByte((byte)(flags & 0xFF));

        // SDRTEMPLATE = 1, so no refinement AT flags are present.
        WriteUInt32(segment, 1); // SDNUMEXSYMS
        WriteUInt32(segment, 1); // SDNUMNEWSYMS
        segment.Write(headBytes, 0, headBytes.Length);
        segment.Write(refinement, 0, refinement.Length);
        segment.Write(tailBytes, 0, tailBytes.Length);
        return segment.ToArray();
    }

    private static byte[] BuildAggregateSymbolDictionarySegment()
    {
        // The whole dictionary body is one continuous Huffman bit stream (no refinement
        // sub-stream, since both aggregate instances have their refine flag 0), so there is no
        // byte-alignment break. SBSYMCODELEN = ceil(log2(2 input + 1 new)) = 2.
        //
        // HCDH (B.4 value 2 = "10"), DW (B.2 value 4 = "1110"+001 -> SYMWIDTH = 4),
        // REFAGGNINST (B.1 value 2). Then the aggregate text region: initial DT (B.11 value 1
        // = "0"), strip DT ("0"), FS (B.6 value 0 = "00"+0000000); instance 0 = id 0 ("00") +
        // refine 0; instance 1 = DS (B.8 value 1 = "00"+1) + id 1 ("01") + refine 0; DS OOB
        // (B.8 = "01"). Then DW OOB (B.2 = "111111") ends the height class, and the export
        // runs (B.1): 2 non-exported (the inputs), 1 exported (the new symbol).
        BitBuffer body = new BitBuffer();
        body.Write(0b10, 2);        // HCDH = 2 -> HCHEIGHT = 2
        body.Write(0b1110, 4);      // DW line (value 3..)
        body.Write(0b001, 3);       // DW offset 1 -> SYMWIDTH = 4
        WriteB1(body, 2);           // REFAGGNINST = 2

        body.Write(0, 1);           // initial DT = 1
        body.Write(0, 1);           // strip DT = 1  -> STRIPT = 0
        body.Write(0b00, 2);        // FS prefix "00"
        body.Write(0, 7);           // FS offset 0  -> FIRSTS = 0

        body.Write(0b00, 2);        // instance 0 id = 0 (A)
        body.Write(0, 1);           // instance 0 refine = 0

        body.Write(0b00, 2);        // instance 1 DS (B.8 value-0 line prefix)
        body.Write(1, 1);           // DS offset 1 -> IDS = 1 (places B at S = 2)
        body.Write(0b01, 2);        // instance 1 id = 1 (B)
        body.Write(0, 1);           // instance 1 refine = 0

        body.Write(0b01, 2);        // DS OOB -> end of strip

        body.Write(0b111111, 6);    // DW OOB -> end of height class
        WriteB1(body, 2);           // export run: 2 non-exported (inputs)
        WriteB1(body, 1);           // export run: 1 exported (new symbol)
        byte[] bodyBytes = body.ToArray();

        MemoryStream segment = new MemoryStream();

        // flags: SDHUFF (bit 0) + SDREFAGG (bit 1) + SDRTEMPLATE (bit 12). = 0x1003.
        int flags = 0x0001 | 0x0002 | 0x1000;
        segment.WriteByte((byte)(flags >> 8));
        segment.WriteByte((byte)(flags & 0xFF));

        // SDRTEMPLATE = 1, so no refinement AT flags are present.
        WriteUInt32(segment, 1); // SDNUMEXSYMS
        WriteUInt32(segment, 1); // SDNUMNEWSYMS
        segment.Write(bodyBytes, 0, bodyBytes.Length);
        return segment.ToArray();
    }

    // Encodes a value with standard table B.1 (non-negative values): "0"+4 bits (0-15),
    // "10"+8 bits (16-271), "110"+16 bits (272-65807), "111"+32 bits (65808+).
    private static void WriteB1(BitBuffer bits, long value)
    {
        if (value < 16)
        {
            bits.Write(0, 1);
            bits.Write(value, 4);
        }
        else if (value < 272)
        {
            bits.Write(0b10, 2);
            bits.Write(value - 16, 8);
        }
        else if (value < 65808)
        {
            bits.Write(0b110, 3);
            bits.Write(value - 272, 16);
        }
        else
        {
            bits.Write(0b111, 3);
            bits.Write(value - 65808, 32);
        }
    }

    // Builds a bitmap from a string of 0/1 characters (spaces ignored), row-major.
    private static Jbig2Bitmap MakeBitmap(int width, int height, string pattern)
    {
        Jbig2Bitmap bitmap = new Jbig2Bitmap(width, height);
        int index = 0;
        foreach (char c in pattern)
        {
            if (c != '0' && c != '1')
            {
                continue;
            }

            int x = index % width;
            int y = index / width;
            if (c == '1')
            {
                bitmap.Set(x, y, 1);
            }

            index++;
        }

        return bitmap;
    }

    private static void AssertBitmapEquals(Jbig2Bitmap actual, Jbig2Bitmap expected)
    {
        actual.Width.Should().Be(expected.Width);
        actual.Height.Should().Be(expected.Height);
        for (int y = 0; y < expected.Height; y++)
        {
            for (int x = 0; x < expected.Width; x++)
            {
                actual.Get(x, y).Should().Be(expected.Get(x, y), "pixel ({0}, {1})", x, y);
            }
        }
    }

    private static void AssertRegionContains(Jbig2Bitmap region, Jbig2Bitmap expected, int originX, int originY)
    {
        for (int y = 0; y < expected.Height; y++)
        {
            for (int x = 0; x < expected.Width; x++)
            {
                region.Get(originX + x, originY + y).Should()
                    .Be(expected.Get(x, y), "pixel ({0}, {1})", x, y);
            }
        }
    }

    private static void WriteUInt32(Stream stream, uint value)
    {
        stream.WriteByte((byte)(value >> 24));
        stream.WriteByte((byte)(value >> 16));
        stream.WriteByte((byte)(value >> 8));
        stream.WriteByte((byte)value);
    }

    private sealed class BitBuffer
    {
        private readonly List<byte> _bytes = new List<byte>();
        private int _current;
        private int _count;

        internal void Write(long value, int bitCount)
        {
            for (int i = bitCount - 1; i >= 0; i--)
            {
                _current = (_current << 1) | (int)((value >> i) & 1);
                _count++;
                if (_count == 8)
                {
                    _bytes.Add((byte)_current);
                    _current = 0;
                    _count = 0;
                }
            }
        }

        internal byte[] ToArray()
        {
            if (_count > 0)
            {
                _bytes.Add((byte)(_current << (8 - _count)));
                _current = 0;
                _count = 0;
            }

            return _bytes.ToArray();
        }
    }
}
