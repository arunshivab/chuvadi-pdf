// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.88 (JBIG2) §6.4.6-6.4.10 (Huffman text region), §7.4.3 (segment).
// PHASE: 3.37.0 — JBIG2 Huffman-coded text region (SBHUFF).

using System.Collections.Generic;
using System.IO;
using Chuvadi.Pdf.Filters.Jbig2;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Filters.Tests;

public sealed class Jbig2TextHuffmanTests
{
    [Fact]
    public void Huffman_PlacesSymbolSelectedByIdTable()
    {
        // Two symbols; the inline symbol-ID table gives both code length 1 (codes "0",
        // "1"). The single instance selects symbol 1 ("1") at S=0, T=0 with REFCORNER
        // TOPLEFT, so symbol 1's top-left pixel lands at (0, 0) and symbol 0 (blank) does not.
        Jbig2Bitmap symbol0 = new Jbig2Bitmap(2, 2);
        Jbig2Bitmap symbol1 = new Jbig2Bitmap(2, 2);
        symbol1.Set(0, 0, 1);
        List<Jbig2Bitmap> symbols = new List<Jbig2Bitmap> { symbol0, symbol1 };

        byte[] data = BuildSegment();
        RegionResult result = TextRegion.Decode(data, 0, data.Length, symbols);

        result.Bitmap.Get(0, 0).Should().Be(1); // symbol 1 placed at (0,0)
        result.Bitmap.Get(1, 1).Should().Be(0);
    }

    private static byte[] BuildSegment()
    {
        // Symbol-ID Huffman table (§7.4.3.1.7): 35 run-code lengths (RUNCODE1 = 1, rest 0),
        // then two RUNCODE1 codes ("0","0") giving symbol-ID code lengths [1,1]; byte-aligned.
        BitBuffer table = new BitBuffer();
        for (int i = 0; i < 35; i++)
        {
            table.Write(i == 1 ? 1 : 0, 4);
        }

        table.Write(0, 1); // RUNCODE1 -> codeLengths[0] = 1
        table.Write(0, 1); // RUNCODE1 -> codeLengths[1] = 1
        byte[] tableBytes = table.ToArray();

        // Huffman data: initial DT (B.11 value 1 = "0"), strip DT ("0"), FS (B.6 value 0 =
        // "00"+0000000), symbol ID 1 ("1"), DS OOB (B.8 = "01"). STRIPT = -1 + 1 = 0, T = 0.
        BitBuffer body = new BitBuffer();
        body.Write(0, 1);          // initial DT = 1
        body.Write(0, 1);          // strip DT = 1
        body.Write(0, 2);          // FS prefix "00"
        body.Write(0, 7);          // FS offset 0 (value 0)
        body.Write(1, 1);          // symbol ID = "1" -> symbol 1
        body.Write(0b01, 2);       // DS OOB "01" -> end of strip
        byte[] bodyBytes = body.ToArray();

        MemoryStream segment = new MemoryStream();
        WriteUInt32(segment, 8); // region width
        WriteUInt32(segment, 8); // region height
        WriteUInt32(segment, 0);
        WriteUInt32(segment, 0);
        segment.WriteByte(0); // external combination operator

        // flags: SBHUFF (bit 0) + REFCORNER TOPLEFT (bits 4-5 = 01).
        int flags = 0x0001 | 0x0010;
        segment.WriteByte((byte)(flags >> 8));
        segment.WriteByte((byte)(flags & 0xFF));

        // Huffman flags: SBHUFFFS=B.6(0), SBHUFFDS=B.8(0), SBHUFFDT=B.11(0), rest 0.
        segment.WriteByte(0x00);
        segment.WriteByte(0x00);

        WriteUInt32(segment, 1); // SBNUMINSTANCES
        segment.Write(tableBytes, 0, tableBytes.Length);
        segment.Write(bodyBytes, 0, bodyBytes.Length);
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
