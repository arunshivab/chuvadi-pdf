// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// Test-only inverse of PacketBitReader (ITU-T T.800 §B.10.1 bit stuffing): packs
// bits most-significant-first, forces the top bit of the byte after a 0xFF to
// zero, and on ByteAlign flushes the partial byte and emits a stuffing byte
// after a trailing 0xFF so the reader realigns identically. Chuvadi only decodes
// JPEG 2000; this exists to round-trip the Tier-2 packet-header machinery.

using System.Collections.Generic;

namespace Chuvadi.Pdf.Codecs.Jpeg2000.Tests;

internal sealed class PacketBitWriter
{
    private readonly List<byte> _out = new List<byte>();
    private int _buf;
    private int _ct = 8;
    private bool _dirty;

    internal void WriteBit(int bit)
    {
        _ct--;
        _buf |= (bit & 1) << _ct;
        _dirty = true;
        if (_ct == 0)
        {
            ByteOut();
        }
    }

    internal void WriteBits(int value, int count)
    {
        for (int i = count - 1; i >= 0; i--)
        {
            WriteBit((value >> i) & 1);
        }
    }

    internal void ByteAlign()
    {
        if (_dirty)
        {
            ByteOut();
        }

        if (_out.Count > 0 && _out[_out.Count - 1] == 0xFF)
        {
            _out.Add(0x00);
        }
    }

    internal void WriteBodyBytes(int count)
    {
        for (int i = 0; i < count; i++)
        {
            _out.Add(0x00);
        }
    }

    internal byte[] ToArray() => _out.ToArray();

    private void ByteOut()
    {
        _out.Add((byte)(_buf & 0xFF));
        _ct = (_buf & 0xFF) == 0xFF ? 7 : 8;
        _buf = 0;
        _dirty = false;
    }
}
