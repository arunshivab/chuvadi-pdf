// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.88 (JBIG2) §B.4 — reading bits for Huffman-coded segments.
// CLEAN-ROOM: implemented from T.88 only; no third-party JBIG2 source consulted.
// PHASE: 3.37.0 — JBIG2 Huffman cp1. MSB-first bit reader over a JBIG2 segment's
//        data, used by the Huffman table decoder (HuffmanTable) and, later, by the
//        Huffman symbol dictionary and text region. Bit position is exposed so the
//        caller can hand off to/from the byte-oriented Jbig2Reader at byte
//        boundaries.

using System;

namespace Chuvadi.Pdf.Filters.Jbig2;

/// <summary>
/// An MSB-first bit reader over a byte buffer, for JBIG2 Huffman-coded data
/// (T.88 §B.4). Bits are consumed most-significant-first within each byte; reads
/// past the end return 0 bits (the decoders bound their reads by the segment
/// length).
/// </summary>
internal sealed class HuffmanReader
{
    private readonly byte[] _data;
    private readonly int _end;
    private int _bytePos;
    private int _bitPos; // 0 = most significant bit of the current byte.

    /// <summary>Initialises a reader over <paramref name="data"/> starting at a byte offset.</summary>
    /// <param name="data">The buffer to read from.</param>
    /// <param name="byteOffset">The first byte to read.</param>
    /// <param name="length">The number of bytes available from the offset, or -1 for the rest.</param>
    internal HuffmanReader(byte[] data, int byteOffset = 0, int length = -1)
    {
        _data = data ?? throw new ArgumentNullException(nameof(data));
        _bytePos = byteOffset;
        _end = length < 0 ? data.Length : Math.Min(data.Length, byteOffset + length);
    }

    /// <summary>Gets the current byte position (rounded up when mid-byte).</summary>
    internal int BytePosition => _bitPos == 0 ? _bytePos : _bytePos + 1;

    /// <summary>Reads a single bit (0 or 1); 0 once the buffer is exhausted.</summary>
    /// <returns>The bit value.</returns>
    internal int ReadBit()
    {
        if (_bytePos >= _end)
        {
            return 0;
        }

        int bit = (_data[_bytePos] >> (7 - _bitPos)) & 1;
        _bitPos++;
        if (_bitPos == 8)
        {
            _bitPos = 0;
            _bytePos++;
        }

        return bit;
    }

    /// <summary>Reads <paramref name="count"/> bits MSB-first as an unsigned value (0 to 32 bits).</summary>
    /// <param name="count">The number of bits to read.</param>
    /// <returns>The unsigned value.</returns>
    internal long ReadBits(int count)
    {
        if (count < 0 || count > 32)
        {
            throw new ArgumentOutOfRangeException(nameof(count));
        }

        long value = 0;
        for (int i = 0; i < count; i++)
        {
            value = (value << 1) | (uint)ReadBit();
        }

        return value;
    }

    /// <summary>Advances to the next byte boundary (discarding any partial bits).</summary>
    internal void AlignToByte()
    {
        if (_bitPos != 0)
        {
            _bitPos = 0;
            _bytePos++;
        }
    }

    /// <summary>
    /// Reads <paramref name="count"/> whole bytes from the current byte-aligned
    /// position and advances past them. The caller must align to a byte boundary
    /// first (see <see cref="AlignToByte"/>); used to hand a run of raw bytes — an
    /// MMR-coded collective bitmap (T.88 §6.5.9) — to the byte-oriented G4 decoder.
    /// Bytes past the buffer end read as 0.
    /// </summary>
    /// <param name="count">The number of bytes to read.</param>
    /// <returns>The requested bytes, zero-padded past the buffer end.</returns>
    internal byte[] ReadAlignedBytes(int count)
    {
        if (count < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(count));
        }

        if (_bitPos != 0)
        {
            throw new InvalidOperationException("ReadAlignedBytes requires a byte-aligned position.");
        }

        byte[] slice = new byte[count];
        int available = Math.Max(0, Math.Min(count, _end - _bytePos));
        if (available > 0)
        {
            Array.Copy(_data, _bytePos, slice, 0, available);
        }

        _bytePos += count;
        return slice;
    }
}
