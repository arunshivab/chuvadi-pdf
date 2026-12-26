// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.88 (JBIG2) §B.2 (code-table segment), §B.3 (prefix codes),
//        §B.4 (decoding) and Annex B Table B.1.
// PHASE: 3.37.0 — JBIG2 Huffman cp1.

using System.Collections.Generic;
using Chuvadi.Pdf.Filters.Jbig2;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Filters.Tests;

public sealed class Jbig2HuffmanTests
{
    // Table B.1 line definition (PREFLEN, RANGELEN, RANGELOW).
    private static readonly int[] B1PrefixLengths = { 1, 2, 3, 3 };

    [Fact]
    public void BitReader_ReadsMsbFirst()
    {
        // 0xB5 = 1011 0101.
        HuffmanReader reader = new HuffmanReader(new byte[] { 0xB5 });
        reader.ReadBit().Should().Be(1);
        reader.ReadBit().Should().Be(0);
        reader.ReadBit().Should().Be(1);
        reader.ReadBit().Should().Be(1);
        reader.ReadBits(4).Should().Be(0b0101);
    }

    [Fact]
    public void BitReader_ReadsZeroPastEnd()
    {
        HuffmanReader reader = new HuffmanReader(new byte[] { 0xFF }, 0, 1);
        reader.ReadBits(8).Should().Be(0xFF);
        reader.ReadBit().Should().Be(0);
        reader.ReadBits(4).Should().Be(0);
    }

    [Fact]
    public void B1_DecodesEachRange()
    {
        // line0 "0"+4b, line1 "10"+8b, line2 "110"+16b, line3 "111"+32b.
        BitBuffer bits = new BitBuffer();
        bits.Write(0b0, 1);
        bits.Write(10, 4); // -> 0 + 10 = 10
        bits.Write(0b10, 2);
        bits.Write(5, 8); // -> 16 + 5 = 21
        bits.Write(0b110, 3);
        bits.Write(100, 16); // -> 272 + 100 = 372
        bits.Write(0b111, 3);
        bits.Write(0, 32); // -> 65808 + 0 = 65808

        HuffmanReader reader = new HuffmanReader(bits.ToArray());
        StandardHuffmanTables.B1.DecodeValue(reader).Value.Should().Be(10);
        StandardHuffmanTables.B1.DecodeValue(reader).Value.Should().Be(21);
        StandardHuffmanTables.B1.DecodeValue(reader).Value.Should().Be(372);
        StandardHuffmanTables.B1.DecodeValue(reader).Value.Should().Be(65808);
    }

    [Fact]
    public void PrefixCodes_AreAssignedCanonically()
    {
        // Lengths {1,2,3,3} -> codes 0, 10, 110, 111 (T.88 §B.3). Decoding the
        // codes back-to-back with zero-length ranges must select lines in order.
        List<HuffmanLine> lines = new List<HuffmanLine>
        {
            new HuffmanLine(B1PrefixLengths[0], 0, 100),
            new HuffmanLine(B1PrefixLengths[1], 0, 200),
            new HuffmanLine(B1PrefixLengths[2], 0, 300),
            new HuffmanLine(B1PrefixLengths[3], 0, 400),
        };
        HuffmanTable table = new HuffmanTable(lines);

        BitBuffer bits = new BitBuffer();
        bits.Write(0b0, 1);
        bits.Write(0b10, 2);
        bits.Write(0b110, 3);
        bits.Write(0b111, 3);

        HuffmanReader reader = new HuffmanReader(bits.ToArray());
        table.DecodeValue(reader).Value.Should().Be(100);
        table.DecodeValue(reader).Value.Should().Be(200);
        table.DecodeValue(reader).Value.Should().Be(300);
        table.DecodeValue(reader).Value.Should().Be(400);
    }

    [Fact]
    public void CustomTable_ParsesAndDecodes()
    {
        // Build a code-table segment (§B.2): OOB present, prefixSize 3, rangeSize 3,
        // low 0, high 4 -> value lines 0,1,2,3 (range length 0), then lower/upper/OOB.
        // All seven lines get prefix length 3 -> canonical codes 000..110.
        BitBuffer seg = new BitBuffer();
        int flags = 0x01 | (2 << 1) | (2 << 4); // OOB=1, HTPS field 2 (=3), HTRS field 2 (=3)
        seg.Write(flags, 8);
        seg.Write(0, 32); // low
        seg.Write(4, 32); // high
        for (int i = 0; i < 4; i++)
        {
            seg.Write(3, 3); // PREFLEN = 3
            seg.Write(0, 3); // RANGELEN = 0
        }

        seg.Write(3, 3); // lower prefix length
        seg.Write(3, 3); // upper prefix length
        seg.Write(3, 3); // OOB prefix length

        HuffmanTable table = CustomCodeTable.Parse(new HuffmanReader(seg.ToArray()));

        // Codes: value0=000, value1=001, value2=010, value3=011, lower=100,
        // upper=101, OOB=110.
        BitBuffer codes = new BitBuffer();
        codes.Write(0b000, 3); // value 0
        codes.Write(0b011, 3); // value 3
        codes.Write(0b100, 3);
        codes.Write(0, 32); // lower: (0-1) - 0 = -1
        codes.Write(0b101, 3);
        codes.Write(0, 32); // upper: 4 + 0 = 4
        codes.Write(0b110, 3); // OOB

        HuffmanReader reader = new HuffmanReader(codes.ToArray());
        table.DecodeValue(reader).Value.Should().Be(0);
        table.DecodeValue(reader).Value.Should().Be(3);
        table.DecodeValue(reader).Value.Should().Be(-1);
        table.DecodeValue(reader).Value.Should().Be(4);
        table.DecodeValue(reader).IsOutOfBand.Should().BeTrue();
    }

    [Fact]
    public void OutOfBand_LineReportsOob()
    {
        List<HuffmanLine> lines = new List<HuffmanLine>
        {
            new HuffmanLine(1, 0, 0),
            new HuffmanLine(1, 0, 0, isOutOfBand: true),
        };
        HuffmanTable table = new HuffmanTable(lines);

        BitBuffer bits = new BitBuffer();
        bits.Write(0b0, 1);
        bits.Write(0b1, 1);

        HuffmanReader reader = new HuffmanReader(bits.ToArray());
        table.DecodeValue(reader).IsOutOfBand.Should().BeFalse();
        table.DecodeValue(reader).IsOutOfBand.Should().BeTrue();
    }

    /// <summary>A minimal MSB-first bit packer for building test bit streams.</summary>
    private sealed class BitBuffer
    {
        private readonly List<byte> _bytes = new List<byte>();
        private int _current;
        private int _bitCount;

        internal void Write(long value, int count)
        {
            for (int i = count - 1; i >= 0; i--)
            {
                int bit = (int)((value >> i) & 1);
                _current = (_current << 1) | bit;
                _bitCount++;
                if (_bitCount == 8)
                {
                    _bytes.Add((byte)_current);
                    _current = 0;
                    _bitCount = 0;
                }
            }
        }

        internal byte[] ToArray()
        {
            if (_bitCount > 0)
            {
                _bytes.Add((byte)(_current << (8 - _bitCount)));
                _current = 0;
                _bitCount = 0;
            }

            return _bytes.ToArray();
        }
    }
}
