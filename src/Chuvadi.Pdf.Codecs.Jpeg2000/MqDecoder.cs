// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.800 Annex C (= T.88 Annex E) — MQ arithmetic decoder,
//        software conventions (INITDEC/DECODE/MPS-LPS exchange/RENORMD/BYTEIN).
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 2

using System;

namespace Chuvadi.Pdf.Codecs.Jpeg2000;

/// <summary>
/// The MQ arithmetic decoder (ITU-T T.800 Annex C), the entropy engine EBCOT
/// Tier-1 drives. Decisions are decoded against an adaptive <see cref="MqContext"/>;
/// the probability-estimation state machine (the Qe table) is built in. Reads
/// a byte range of the codestream, feeding <c>0xFF</c> past the end as the
/// standard's marker padding so a terminated segment decodes cleanly.
/// </summary>
public sealed class MqDecoder : ITier1BitSource
{
    // T.800 Table C.2 — Qe value, next-MPS index, next-LPS index, switch.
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

    private readonly byte[] _data;
    private readonly int _end;
    private int _bp;
    private long _c;
    private int _a;
    private int _ct;

    /// <summary>
    /// Initialises the decoder over <paramref name="data"/>[<paramref name="start"/>
    /// .. start+<paramref name="length"/>) and runs INITDEC.
    /// </summary>
    /// <param name="data">The buffer holding the arithmetically-coded bytes.</param>
    /// <param name="start">The first byte offset of the coded segment.</param>
    /// <param name="length">The length of the coded segment in bytes.</param>
    public MqDecoder(byte[] data, int start, int length)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (start < 0 || length < 0 || start + length > data.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(length), "MQ segment is out of range.");
        }

        _data = data;
        _bp = start;
        _end = start + length;
        InitDec();
    }

    // Explicit interface implementation keeps this off the public surface: the
    // MQ decoder is not the raw bypass reader.
    bool ITier1BitSource.Raw => false;

    /// <summary>
    /// Decodes one binary decision against context <paramref name="index"/> in
    /// <paramref name="contexts"/>, adapting that context's state.
    /// </summary>
    /// <param name="contexts">The context-state array.</param>
    /// <param name="index">The context to decode against.</param>
    /// <returns>The decoded bit (0 or 1).</returns>
    public int Decode(MqContext[] contexts, int index)
    {
        ArgumentNullException.ThrowIfNull(contexts);
        ref MqContext ctx = ref contexts[index];
        int qe = QeValue[ctx.Index];
        _a -= qe;

        int d;
        if (((_c >> 16) & 0xFFFF) < qe)
        {
            // LPS exchange (T.800 Figure C.17).
            if (_a < qe)
            {
                d = ctx.Mps;
                ctx.Index = NextMps[ctx.Index];
            }
            else
            {
                d = 1 - ctx.Mps;
                if (SwitchMps[ctx.Index] == 1)
                {
                    ctx.Mps = (byte)(1 - ctx.Mps);
                }

                ctx.Index = NextLps[ctx.Index];
            }

            _a = qe;
            RenormD();
        }
        else
        {
            _c -= (long)qe << 16;
            if ((_a & 0x8000) == 0)
            {
                // MPS exchange (T.800 Figure C.16).
                if (_a < qe)
                {
                    d = 1 - ctx.Mps;
                    if (SwitchMps[ctx.Index] == 1)
                    {
                        ctx.Mps = (byte)(1 - ctx.Mps);
                    }

                    ctx.Index = NextLps[ctx.Index];
                }
                else
                {
                    d = ctx.Mps;
                    ctx.Index = NextMps[ctx.Index];
                }

                RenormD();
            }
            else
            {
                d = ctx.Mps;
            }
        }

        return d;
    }

    private void InitDec()
    {
        _c = (long)CurrentByte() << 16;
        ByteIn();
        _c <<= 7;
        _ct -= 7;
        _a = 0x8000;
    }

    private void RenormD()
    {
        do
        {
            if (_ct == 0)
            {
                ByteIn();
            }

            _a <<= 1;
            _c <<= 1;
            _ct--;
        }
        while ((_a & 0x8000) == 0);
    }

    private void ByteIn()
    {
        if (CurrentByte() == 0xFF)
        {
            if (NextByte() > 0x8F)
            {
                _c += 0xFF00;
                _ct = 8;
            }
            else
            {
                _bp++;
                _c += (long)CurrentByte() << 9;
                _ct = 7;
            }
        }
        else
        {
            _bp++;
            _c += (long)CurrentByte() << 8;
            _ct = 8;
        }
    }

    private int CurrentByte() => _bp < _end ? _data[_bp] : 0xFF;

    private int NextByte() => _bp + 1 < _end ? _data[_bp + 1] : 0xFF;
}
