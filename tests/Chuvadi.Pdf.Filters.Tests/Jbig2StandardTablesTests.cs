// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.88 (JBIG2) Annex B.5, tables B.1-B.15.
// PHASE: 3.37.0 — JBIG2 Huffman standard tables.
//
// Each case decodes a bit string taken directly from the spec's "Encoding" column
// (the canonical prefix the §B.3 algorithm must produce, followed by the range-offset
// bits) and checks the decoded value. This cross-checks the transcribed PREFLEN /
// RANGELEN / RANGELOW against the spec independently of the engine: a wrong prefix
// length shifts the canonical codes and a wrong range low/length yields a wrong value,
// so a transcription slip fails here.

using Chuvadi.Pdf.Filters.Jbig2;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Filters.Tests;

public sealed class Jbig2StandardTablesTests
{
    [Fact]
    public void StandardTables_DecodeSpecEncodings()
    {
        // B.1 (A)
        Value(StandardHuffmanTables.B1, "0", 0, 4).Should().Be(0);
        Value(StandardHuffmanTables.B1, "0", 10, 4).Should().Be(10);
        Value(StandardHuffmanTables.B1, "10", 5, 8).Should().Be(21);
        Value(StandardHuffmanTables.B1, "111", 0, 32).Should().Be(65808);

        // B.2 (B)
        Value(StandardHuffmanTables.B2, "0", 0, 0).Should().Be(0);
        Value(StandardHuffmanTables.B2, "1110", 2, 3).Should().Be(5);
        Value(StandardHuffmanTables.B2, "111110", 25, 32).Should().Be(100);
        Oob(StandardHuffmanTables.B2, "111111");

        // B.3 (C)
        Value(StandardHuffmanTables.B3, "11111110", 56, 8).Should().Be(-200);
        Value(StandardHuffmanTables.B3, "0", 0, 0).Should().Be(0);
        Value(StandardHuffmanTables.B3, "11111111", 43, 32).Should().Be(-300); // lower
        Value(StandardHuffmanTables.B3, "1111110", 25, 32).Should().Be(100);   // upper
        Oob(StandardHuffmanTables.B3, "111110");

        // B.4 (D)
        Value(StandardHuffmanTables.B4, "0", 0, 0).Should().Be(1);
        Value(StandardHuffmanTables.B4, "1110", 3, 3).Should().Be(7);
        Value(StandardHuffmanTables.B4, "11111", 0, 32).Should().Be(76);

        // B.5 (E)
        Value(StandardHuffmanTables.B5, "1111110", 0, 8).Should().Be(-255);
        Value(StandardHuffmanTables.B5, "0", 0, 0).Should().Be(1);
        Value(StandardHuffmanTables.B5, "1111111", 0, 32).Should().Be(-256); // lower
        Value(StandardHuffmanTables.B5, "111110", 0, 32).Should().Be(76);    // upper

        // B.6 (F)
        Value(StandardHuffmanTables.B6, "11100", 0, 10).Should().Be(-2048);
        Value(StandardHuffmanTables.B6, "00", 100, 7).Should().Be(100);
        Value(StandardHuffmanTables.B6, "111110", 0, 32).Should().Be(-2049); // lower
        Value(StandardHuffmanTables.B6, "111111", 0, 32).Should().Be(2048);  // upper

        // B.7 (G)
        Value(StandardHuffmanTables.B7, "1000", 0, 9).Should().Be(-1024);
        Value(StandardHuffmanTables.B7, "1011", 0, 5).Should().Be(0);
        Value(StandardHuffmanTables.B7, "11110", 0, 32).Should().Be(-1025); // lower
        Value(StandardHuffmanTables.B7, "11111", 0, 32).Should().Be(2048);  // upper

        // B.8 (H)
        Value(StandardHuffmanTables.B8, "00", 0, 1).Should().Be(0);
        Value(StandardHuffmanTables.B8, "100", 0, 4).Should().Be(4);
        Value(StandardHuffmanTables.B8, "111111110", 0, 32).Should().Be(-16);  // lower
        Value(StandardHuffmanTables.B8, "111111111", 0, 32).Should().Be(1670); // upper
        Oob(StandardHuffmanTables.B8, "01");

        // B.9 (I)
        Value(StandardHuffmanTables.B9, "100", 0, 5).Should().Be(7);
        Value(StandardHuffmanTables.B9, "111111110", 0, 32).Should().Be(-32);  // lower
        Value(StandardHuffmanTables.B9, "111111111", 0, 32).Should().Be(3339); // upper
        Oob(StandardHuffmanTables.B9, "00");

        // B.10 (J)
        Value(StandardHuffmanTables.B10, "01", 0, 6).Should().Be(6);
        Value(StandardHuffmanTables.B10, "11111110", 0, 32).Should().Be(-22);  // lower
        Value(StandardHuffmanTables.B10, "11111111", 0, 32).Should().Be(4166); // upper
        Oob(StandardHuffmanTables.B10, "10");

        // B.11 (K)
        Value(StandardHuffmanTables.B11, "0", 0, 0).Should().Be(1);
        Value(StandardHuffmanTables.B11, "1111111", 0, 32).Should().Be(141);

        // B.12 (L)
        Value(StandardHuffmanTables.B12, "0", 0, 0).Should().Be(1);
        Value(StandardHuffmanTables.B12, "11111111", 0, 32).Should().Be(73);

        // B.13 (M)
        Value(StandardHuffmanTables.B13, "0", 0, 0).Should().Be(1);
        Value(StandardHuffmanTables.B13, "1111111", 0, 32).Should().Be(141);

        // B.14 (N)
        Value(StandardHuffmanTables.B14, "100", 0, 0).Should().Be(-2);
        Value(StandardHuffmanTables.B14, "0", 0, 0).Should().Be(0);
        Value(StandardHuffmanTables.B14, "111", 0, 0).Should().Be(2);

        // B.15 (O)
        Value(StandardHuffmanTables.B15, "0", 0, 0).Should().Be(0);
        Value(StandardHuffmanTables.B15, "1111110", 0, 32).Should().Be(-25); // lower
        Value(StandardHuffmanTables.B15, "1111111", 0, 32).Should().Be(25);  // upper
    }

    [Fact]
    public void GetStandardTable_ReturnsRequestedTable()
    {
        StandardHuffmanTables.GetStandardTable(1).Should().BeSameAs(StandardHuffmanTables.B1);
        StandardHuffmanTables.GetStandardTable(14).Should().BeSameAs(StandardHuffmanTables.B14);
        StandardHuffmanTables.GetStandardTable(15).Should().BeSameAs(StandardHuffmanTables.B15);
    }

    private static long Value(HuffmanTable table, string prefix, long offset, int offsetLength)
    {
        HuffmanTable.DecodeResult result = Decode(table, prefix, offset, offsetLength);
        result.IsOutOfBand.Should().BeFalse();
        return result.Value;
    }

    private static void Oob(HuffmanTable table, string prefix)
    {
        Decode(table, prefix, 0, 0).IsOutOfBand.Should().BeTrue();
    }

    private static HuffmanTable.DecodeResult Decode(HuffmanTable table, string prefix, long offset, int offsetLength)
    {
        BitBuffer bits = new BitBuffer();
        foreach (char c in prefix)
        {
            bits.Write(c == '1' ? 1 : 0, 1);
        }

        if (offsetLength > 0)
        {
            bits.Write(offset, offsetLength);
        }

        return table.DecodeValue(new HuffmanReader(bits.ToArray()));
    }

    private sealed class BitBuffer
    {
        private readonly System.Collections.Generic.List<byte> _bytes = new System.Collections.Generic.List<byte>();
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
