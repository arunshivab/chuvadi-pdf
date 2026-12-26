// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// Test-only MQ arithmetic encoder (ITU-T T.800 Annex C software conventions),
// the inverse of the shipped MqDecoder. Chuvadi only ever *decodes* JPEG 2000,
// so this lives in the test project and exists purely to round-trip the decoder
// and the Tier-1 coding passes. Incremental: callers encode one decision at a
// time against evolving contexts, then Finish() flushes. (External conformance
// against real codestreams is the cp8 gate.)

using System.Collections.Generic;

namespace Chuvadi.Pdf.Codecs.Jpeg2000.Tests;

internal sealed class MqTestEncoder
{
    private static readonly int[] QeValue =
    {
        0x5601, 0x3401, 0x1801, 0x0AC1, 0x0521, 0x0221, 0x5601, 0x5401,
        0x4801, 0x3801, 0x3001, 0x2401, 0x1C01, 0x1601, 0x5601, 0x5401,
        0x5101, 0x4801, 0x3801, 0x3401, 0x3001, 0x2801, 0x2401, 0x2201,
        0x1C01, 0x1801, 0x1601, 0x1401, 0x1201, 0x1101, 0x0AC1, 0x09C1,
        0x08A1, 0x0521, 0x0441, 0x02A1, 0x0221, 0x0141, 0x0111, 0x0085,
        0x0049, 0x0025, 0x0015, 0x0009, 0x0005, 0x0001, 0x5601,
    };

    private static readonly byte[] NextMps =
    {
        1, 2, 3, 4, 5, 38, 7, 8, 9, 10, 11, 12, 13, 29, 15, 16,
        17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31, 32,
        33, 34, 35, 36, 37, 38, 39, 40, 41, 42, 43, 44, 45, 45, 46,
    };

    private static readonly byte[] NextLps =
    {
        1, 6, 9, 12, 29, 33, 6, 14, 14, 14, 17, 18, 20, 21, 14, 14,
        15, 16, 17, 18, 19, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29,
        30, 31, 32, 33, 34, 35, 36, 37, 38, 39, 40, 41, 42, 43, 46,
    };

    private static readonly byte[] SwitchMps =
    {
        1, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 1, 0,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
    };

    // buf[0] is the sentinel "previous byte"; real output starts at index 1.
    private readonly List<byte> _buf = new List<byte> { 0 };
    private long _a = 0x8000;
    private long _c;
    private int _ct = 12;
    private int _bp;

    /// <summary>
    /// Convenience batch entry: encodes a full bit/context sequence over
    /// freshly-initialised (index 0, MPS 0) contexts and returns the coded bytes.
    /// </summary>
    public static byte[] Encode(int[] bits, int[] contexts, int contextCount)
    {
        MqContext[] cx = new MqContext[contextCount];
        for (int i = 0; i < cx.Length; i++)
        {
            cx[i] = new MqContext(0, 0);
        }

        MqTestEncoder encoder = new MqTestEncoder();
        for (int i = 0; i < bits.Length; i++)
        {
            encoder.Encode(cx, contexts[i], bits[i]);
        }

        return encoder.Finish();
    }

    /// <summary>Encodes one binary decision against the given context, adapting it.</summary>
    public void Encode(MqContext[] contexts, int index, int bit)
    {
        ref MqContext ctx = ref contexts[index];
        int qe = QeValue[ctx.Index];

        if (bit == ctx.Mps)
        {
            _a -= qe;
            if ((_a & 0x8000) == 0)
            {
                if (_a < qe)
                {
                    _a = qe;
                }
                else
                {
                    _c += qe;
                }

                ctx.Index = NextMps[ctx.Index];
                Renorme();
            }
            else
            {
                _c += qe;
            }
        }
        else
        {
            _a -= qe;
            if (_a < qe)
            {
                _c += qe;
            }
            else
            {
                _a = qe;
            }

            if (SwitchMps[ctx.Index] == 1)
            {
                ctx.Mps = (byte)(1 - ctx.Mps);
            }

            ctx.Index = NextLps[ctx.Index];
            Renorme();
        }
    }

    /// <summary>Flushes the coder (T.800 Figure C.11) and returns the coded bytes.</summary>
    public byte[] Finish()
    {
        long tempc = _c + _a;
        _c |= 0xFFFF;
        if (_c >= tempc)
        {
            _c -= 0x8000;
        }

        _c <<= _ct;
        ByteOut();
        _c <<= _ct;
        ByteOut();

        return _buf.GetRange(1, _bp).ToArray();
    }

    private void Renorme()
    {
        do
        {
            if (_ct == 0)
            {
                ByteOut();
            }

            _a <<= 1;
            _c <<= 1;
            _ct--;
        }
        while ((_a & 0x8000) == 0);
    }

    private void ByteOut()
    {
        if (_buf[_bp] == 0xFF)
        {
            _bp++;
            WriteAt(_bp, (byte)((_c >> 20) & 0xFF));
            _c &= 0xFFFFF;
            _ct = 7;
        }
        else
        {
            if ((_c & 0x8000000) == 0)
            {
                _bp++;
                WriteAt(_bp, (byte)((_c >> 19) & 0xFF));
                _c &= 0x7FFFF;
                _ct = 8;
            }
            else
            {
                _buf[_bp] = (byte)(_buf[_bp] + 1);
                if (_buf[_bp] == 0xFF)
                {
                    _c &= 0x7FFFFFF;
                    _bp++;
                    WriteAt(_bp, (byte)((_c >> 20) & 0xFF));
                    _c &= 0xFFFFF;
                    _ct = 7;
                }
                else
                {
                    _bp++;
                    WriteAt(_bp, (byte)((_c >> 19) & 0xFF));
                    _c &= 0x7FFFF;
                    _ct = 8;
                }
            }
        }
    }

    private void WriteAt(int index, byte value)
    {
        while (_buf.Count <= index)
        {
            _buf.Add(0);
        }

        _buf[index] = value;
    }
}
