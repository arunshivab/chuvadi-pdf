// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.800 Annex D.6 — selective arithmetic-coding bypass (lazy
//        coding): the raw bit reader. Bits are read most-significant first;
//        after a 0xFF byte the next byte's most significant bit is a stuffed
//        bit (so that byte carries only seven data bits) — the same byte-out
//        stuffing convention as the arithmetic coder (Annex C, C.3.4), which
//        keeps raw data from forging a marker.
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 18

using System;

namespace Chuvadi.Pdf.Codecs.Jpeg2000;

/// <summary>
/// A raw bit reader for the selective arithmetic-coding bypass mode (ITU-T T.800
/// §D.6). In a bypassed significance-propagation or magnitude-refinement pass the
/// coded bits are not MQ decisions but plain bits, read most-significant first;
/// after a <c>0xFF</c> byte the next byte's top bit is a stuffed bit and only its
/// low seven bits are data. Past the end of the segment the reader yields
/// <c>0xFF</c> padding bytes so a truncated or terminated segment drains cleanly.
/// </summary>
internal sealed class RawBitDecoder : ITier1BitSource
{
    private readonly byte[] _data;
    private readonly int _end;
    private int _bp;
    private int _current;
    private int _bitsLeft;
    private bool _previousWasFf;

    /// <summary>
    /// Initialises the raw reader over <paramref name="data"/>[<paramref name="start"/>
    /// .. start+<paramref name="length"/>).
    /// </summary>
    /// <param name="data">The buffer holding the raw-coded bytes.</param>
    /// <param name="start">The first byte offset of the segment.</param>
    /// <param name="length">The length of the segment in bytes.</param>
    internal RawBitDecoder(byte[] data, int start, int length)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (start < 0 || length < 0 || start + length > data.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(length), "Raw segment is out of range.");
        }

        _data = data;
        _bp = start;
        _end = start + length;
        _bitsLeft = 0;
        _previousWasFf = false;
    }

    /// <summary><see langword="true"/>: this is the raw bypass reader.</summary>
    public bool Raw => true;

    /// <summary>
    /// Returns the next raw bit. The context arguments are ignored; they exist so
    /// a raw reader is interchangeable with the MQ decoder across the coding
    /// passes.
    /// </summary>
    /// <param name="contexts">Ignored (present for interface compatibility).</param>
    /// <param name="index">Ignored (present for interface compatibility).</param>
    /// <returns>The next bit (0 or 1).</returns>
    public int Decode(MqContext[] contexts, int index)
    {
        if (_bitsLeft == 0)
        {
            int next = _bp < _end ? _data[_bp] : 0xFF;
            _bp++;

            // After a 0xFF byte, the top bit of the next byte is stuffed, so only
            // the low seven bits carry data (ITU-T T.800 §D.6 raw bit-stuffing,
            // mirroring the Annex C byte-out convention).
            _bitsLeft = _previousWasFf ? 7 : 8;
            _current = next;
            _previousWasFf = next == 0xFF;
        }

        _bitsLeft--;
        return (_current >> _bitsLeft) & 1;
    }
}
