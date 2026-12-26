// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.88 (JBIG2) §6.5 (Huffman symbol dictionary), §6.5.9 (collective
//        bitmap, uncompressed case), §6.5.10 (export), §7.4.2 (segment).
// PHASE: 3.37.0 — JBIG2 Huffman-coded symbol dictionary (SDHUFF).

using System.Collections.Generic;
using System.IO;
using Chuvadi.Pdf.Filters.Jbig2;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Filters.Tests;

public sealed class Jbig2SymbolHuffmanTests
{
    [Fact]
    public void Huffman_Dictionary_DecodesUncompressedCollectiveBitmap()
    {
        // One height class, height 2, two symbols of width 2 and 3, coded as an
        // uncompressed 5x2 collective bitmap, both exported.
        byte[] data = BuildSegment();
        List<Jbig2Bitmap> exported = SymbolDictionary.Decode(
            data, 0, data.Length, new List<Jbig2Bitmap>());

        exported.Count.Should().Be(2);

        // symbol 0 (2x2 diagonal).
        exported[0].Width.Should().Be(2);
        exported[0].Height.Should().Be(2);
        exported[0].Get(0, 0).Should().Be(1);
        exported[0].Get(1, 0).Should().Be(0);
        exported[0].Get(0, 1).Should().Be(0);
        exported[0].Get(1, 1).Should().Be(1);

        // symbol 1 (3x2: top row set, bottom-right set).
        exported[1].Width.Should().Be(3);
        exported[1].Height.Should().Be(2);
        exported[1].Get(0, 0).Should().Be(1);
        exported[1].Get(2, 0).Should().Be(1);
        exported[1].Get(0, 1).Should().Be(0);
        exported[1].Get(2, 1).Should().Be(1);
    }

    private static byte[] BuildSegment()
    {
        BitBuffer bits = new BitBuffer();
        // Height-class delta height, SDHUFFDH = B.4: value 2 = "10" -> HCHEIGHT = 2.
        bits.Write(0b10, 2);
        // Delta widths, SDHUFFDW = B.2: value 2 = "110" (symWidth 2), value 1 = "10"
        // (symWidth 3), then OOB = "111111".
        bits.Write(0b110, 3);
        bits.Write(0b10, 2);
        bits.Write(0b111111, 6);
        // Collective bitmap size, SDHUFFBMSIZE = B.1: value 0 = "00000" (uncompressed).
        bits.Write(0, 5);
        bits.AlignToByte();

        // Uncompressed 5x2 collective bitmap, each row padded to a byte.
        bits.Write(0b10111, 5); // row 0
        bits.AlignToByte();
        bits.Write(0b01001, 5); // row 1
        bits.AlignToByte();

        // Export run lengths, Table B.1: 0 = "00000" (skip, flag 0), 2 = "00010" (export both).
        bits.Write(0, 5);
        bits.Write(0b00010, 5);
        byte[] body = bits.ToArray();

        MemoryStream segment = new MemoryStream();
        // flags: SDHUFF (bit 0); SDREFAGG 0, SDHUFFDH B.4 (0), SDHUFFDW B.2 (0),
        // SDHUFFBMSIZE B.1 (0), SDTEMPLATE 0, SDRTEMPLATE 0.
        segment.WriteByte(0x00);
        segment.WriteByte(0x01);
        WriteUInt32(segment, 2); // SDNUMEXSYMS
        WriteUInt32(segment, 2); // SDNUMNEWSYMS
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

        internal void AlignToByte()
        {
            if (_count > 0)
            {
                _bytes.Add((byte)(_current << (8 - _count)));
                _current = 0;
                _count = 0;
            }
        }

        internal byte[] ToArray()
        {
            AlignToByte();
            return _bytes.ToArray();
        }
    }
}
