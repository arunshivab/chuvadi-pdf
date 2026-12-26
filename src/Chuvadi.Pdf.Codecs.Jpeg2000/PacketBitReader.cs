// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.800 §B.10.1 — packet-header bit stuffing. Bits are read
//        most-significant-first; the byte following a 0xFF carries only its low
//        7 bits (its top bit is a stuffed 0) so a packet header can never form a
//        marker. At the end of a header the stream is byte-aligned, consuming the
//        stuffing byte after a trailing 0xFF.
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 4

namespace Chuvadi.Pdf.Codecs.Jpeg2000;

/// <summary>
/// The most-significant-bit-first reader EBCOT Tier-2 uses for packet headers,
/// with the T.800 §B.10.1 bit-stuffing rule: the byte after a 0xFF yields only
/// seven bits. <see cref="ByteAlign"/> realigns to a byte boundary at the end of
/// a packet header; <see cref="Position"/> then gives the offset of the packet
/// body. Reads past the supplied range yield zero bits.
/// </summary>
internal sealed class PacketBitReader
{
    private readonly byte[] _data;
    private readonly int _end;
    private int _bp;
    private int _buf;
    private int _ct;

    /// <summary>
    /// Creates a reader over <paramref name="data"/>[<paramref name="start"/> ..
    /// start + <paramref name="length"/>).
    /// </summary>
    /// <param name="data">The buffer holding packet-header bytes.</param>
    /// <param name="start">The first byte offset of the header.</param>
    /// <param name="length">The number of bytes available to the header and body.</param>
    internal PacketBitReader(byte[] data, int start, int length)
    {
        _data = data;
        _bp = start;
        _end = start + length;
        _buf = 0;
        _ct = 0;
    }

    /// <summary>The offset of the next unread byte (the packet body after <see cref="ByteAlign"/>).</summary>
    internal int Position => _bp;

    /// <summary>Reads one bit, most-significant-first, honouring the 0xFF stuffing rule.</summary>
    /// <returns>The bit (0 or 1).</returns>
    internal int ReadBit()
    {
        if (_ct == 0)
        {
            ByteIn();
        }

        _ct--;
        return (_buf >> _ct) & 1;
    }

    /// <summary>Reads <paramref name="count"/> bits most-significant-first as an unsigned value.</summary>
    /// <param name="count">The number of bits to read (0-31).</param>
    /// <returns>The assembled value.</returns>
    internal int ReadBits(int count)
    {
        int value = 0;
        for (int i = 0; i < count; i++)
        {
            value = (value << 1) | ReadBit();
        }

        return value;
    }

    /// <summary>
    /// At a byte boundary, skips an in-stream EPH marker (0xFF92) if one is
    /// present. Used when packet headers are packed (PPM/PPT) and each header is
    /// terminated by an EPH marker inside the packed stream.
    /// </summary>
    /// <returns><see langword="true"/> if an EPH marker was skipped.</returns>
    internal bool TrySkipEph()
    {
        if (_ct == 0 && _bp + 1 < _end && _data[_bp] == 0xFF && _data[_bp + 1] == 0x92)
        {
            _bp += 2;
            return true;
        }

        return false;
    }

    /// <summary>Realigns to the next byte boundary at the end of a packet header.</summary>
    internal void ByteAlign()
    {
        if (_buf == 0xFF)
        {
            ByteIn();
        }

        _ct = 0;
    }

    private void ByteIn()
    {
        _ct = _buf == 0xFF ? 7 : 8;
        _buf = _bp < _end ? _data[_bp] : 0;
        _bp++;
    }
}
