// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.88 (JBIG2) §7.4.13 (code table segment) and Annex B.2 (code table
//        structure). CLEAN-ROOM: built from T.88 only.
//
// Verifies the user-supplied Huffman table parser (CustomCodeTable) by building a
// code-table segment that reproduces a STANDARD table's codes exactly and confirming the
// parsed table decodes identically to the standard one. Two tables are reproduced: B.1
// (non-negative, no OOB, the lower-range line suppressed with a zero-length prefix) and
// B.3 (small signed values exercising the lower-range line and the out-of-band line).

using System;
using System.Collections.Generic;
using Chuvadi.Pdf.Filters.Jbig2;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Filters.Tests;

/// <summary>Tests the Annex B.2 user-supplied Huffman code-table parser.</summary>
public sealed class Jbig2CustomTableTests
{
    // A code-table segment that reproduces standard table B.1 (§B.5, table A). B.1 has no
    // lower-range line, so §B.2 (which always carries one) encodes it with a zero-length
    // prefix, which the parser drops (§B.3). HTLOW = 0, HTHIGH = 65808 (0 + 16 + 256 + 65536).
    [Fact]
    public void ParsedTable_ReproducingB1_DecodesIdenticallyToB1()
    {
        byte[] segment = BuildCodeTableSegment(
            htoob: false,
            htps: 3,
            htrs: 5,
            htlow: 0,
            hthigh: 65808,
            normalLines: new[] { (1, 4), (2, 8), (3, 16) },
            lowerPrefixLength: 0,
            upperPrefixLength: 3,
            oobPrefixLength: 0);

        HuffmanTable parsed = CustomCodeTable.Parse(new HuffmanReader(segment));
        HuffmanTable standard = StandardHuffmanTables.GetStandardTable(1);

        // Anchor: specific hand-encoded values decode to the expected absolute numbers.
        DecodeOne(parsed, Bits((0b0, 1), (5, 4))).Value.Should().Be(5);           // line 1
        DecodeOne(parsed, Bits((0b10, 2), (3, 8))).Value.Should().Be(16 + 3);     // line 2
        DecodeOne(parsed, Bits((0b110, 3), (28, 16))).Value.Should().Be(272 + 28); // line 3
        DecodeOne(parsed, Bits((0b111, 3), (7, 32))).Value.Should().Be(65808 + 7); // line 4 (upper)

        AssertDecodesIdentically(parsed, standard);
    }

    // A code-table segment that reproduces standard table B.3 (§B.5, table C): a lower-range
    // line (value < HTLOW), normal lines, an upper-range line, and an out-of-band line.
    // HTLOW = -256, HTHIGH = 75 (-256 + 256 + 1 + 1 + 1 + 8 + 64).
    [Fact]
    public void ParsedTable_ReproducingB3_WithLowerRangeAndOob_DecodesIdenticallyToB3()
    {
        byte[] segment = BuildCodeTableSegment(
            htoob: true,
            htps: 4,
            htrs: 4,
            htlow: -256,
            hthigh: 75,
            normalLines: new[] { (8, 8), (1, 0), (2, 0), (3, 0), (4, 3), (5, 6) },
            lowerPrefixLength: 8,
            upperPrefixLength: 7,
            oobPrefixLength: 6);

        HuffmanTable parsed = CustomCodeTable.Parse(new HuffmanReader(segment));
        HuffmanTable standard = StandardHuffmanTables.GetStandardTable(3);

        AssertDecodesIdentically(parsed, standard);
    }

    // Decoding the SAME bit stream with both tables must yield the same value and OOB flag
    // at every step. Several pseudo-random streams, consumed in lock-step from fresh readers,
    // exercise every prefix code (including the lower-range and out-of-band lines).
    private static void AssertDecodesIdentically(HuffmanTable parsed, HuffmanTable standard)
    {
        int[] seeds = new[] { 1, 7, 42, 1009, 65535 };
        foreach (int seed in seeds)
        {
            Random random = new Random(seed);
            byte[] stream = new byte[96];
            random.NextBytes(stream);

            HuffmanReader a = new HuffmanReader(stream);
            HuffmanReader b = new HuffmanReader(stream);
            for (int i = 0; i < 64; i++)
            {
                HuffmanTable.DecodeResult ra = parsed.DecodeValue(a);
                HuffmanTable.DecodeResult rb = standard.DecodeValue(b);
                ra.IsOutOfBand.Should().Be(rb.IsOutOfBand);
                if (!ra.IsOutOfBand)
                {
                    ra.Value.Should().Be(rb.Value);
                }
            }
        }
    }

    // Builds a code-table segment (§B.2): flags byte, HTLOW and HTHIGH (32-bit signed), then
    // the normal lines (PREFLEN in HTPS bits, RANGELEN in HTRS bits), the lower-range line
    // (PREFLEN only), the upper-range line (PREFLEN only), and the OOB line (PREFLEN only).
    private static byte[] BuildCodeTableSegment(
        bool htoob,
        int htps,
        int htrs,
        long htlow,
        long hthigh,
        (int Prefix, int Range)[] normalLines,
        int lowerPrefixLength,
        int upperPrefixLength,
        int oobPrefixLength)
    {
        BitBuffer bits = new BitBuffer();

        int flags = (htoob ? 1 : 0) | ((htps - 1) << 1) | ((htrs - 1) << 4);
        bits.Write(flags, 8);
        bits.Write(htlow, 32);
        bits.Write(hthigh, 32);

        foreach ((int prefix, int range) in normalLines)
        {
            bits.Write(prefix, htps);
            bits.Write(range, htrs);
        }

        bits.Write(lowerPrefixLength, htps);
        bits.Write(upperPrefixLength, htps);
        if (htoob)
        {
            bits.Write(oobPrefixLength, htps);
        }

        return bits.ToArray();
    }

    // Decodes one value from a bit stream through a fresh reader.
    private static HuffmanTable.DecodeResult DecodeOne(HuffmanTable table, byte[] stream)
    {
        HuffmanReader reader = new HuffmanReader(stream);
        return table.DecodeValue(reader);
    }

    // Packs a sequence of (value, bitCount) fields MSB-first into a byte array.
    private static byte[] Bits(params (long Value, int Count)[] fields)
    {
        BitBuffer bits = new BitBuffer();
        foreach ((long value, int count) in fields)
        {
            bits.Write(value, count);
        }

        return bits.ToArray();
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
