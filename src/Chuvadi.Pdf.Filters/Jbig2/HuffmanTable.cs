// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.88 (JBIG2) §B.3 (assigning prefix codes) and §B.4 (using a
//        Huffman table). CLEAN-ROOM: implemented from T.88 only; no third-party
//        JBIG2 source consulted.
// PHASE: 3.37.0 — JBIG2 Huffman cp1. A decoded Huffman table: a set of lines, each
//        a (prefix length, range length, range low) tuple with optional lower-range
//        / OOB markers. Prefix codes are assigned canonically from the lengths
//        (§B.3); DecodeValue reads a prefix then the range offset (§B.4).

using System;
using System.Collections.Generic;

namespace Chuvadi.Pdf.Filters.Jbig2;

/// <summary>
/// One line of a JBIG2 Huffman table (T.88 §B.1). A line maps a prefix code to a
/// value range: the decoder reads <see cref="RangeLength"/> offset bits after the
/// prefix and adds (or, for a lower-range line, subtracts) them from
/// <see cref="RangeLow"/>.
/// </summary>
internal readonly struct HuffmanLine
{
    /// <summary>Initialises a normal or range line.</summary>
    /// <param name="prefixLength">The number of prefix-code bits (0 = line unused).</param>
    /// <param name="rangeLength">The number of offset bits read after the prefix.</param>
    /// <param name="rangeLow">The low end of the value range.</param>
    /// <param name="isLowerRange">True for a lower-range line (offset is subtracted).</param>
    /// <param name="isOutOfBand">True for the out-of-band line (no offset bits).</param>
    internal HuffmanLine(int prefixLength, int rangeLength, long rangeLow, bool isLowerRange = false, bool isOutOfBand = false)
    {
        PrefixLength = prefixLength;
        RangeLength = rangeLength;
        RangeLow = rangeLow;
        IsLowerRange = isLowerRange;
        IsOutOfBand = isOutOfBand;
    }

    /// <summary>Gets the number of prefix-code bits for this line (0 = unused).</summary>
    internal int PrefixLength { get; }

    /// <summary>Gets the number of offset bits read after the prefix.</summary>
    internal int RangeLength { get; }

    /// <summary>Gets the low end of the value range.</summary>
    internal long RangeLow { get; }

    /// <summary>Gets a value indicating whether the offset is subtracted from <see cref="RangeLow"/>.</summary>
    internal bool IsLowerRange { get; }

    /// <summary>Gets a value indicating whether this is the out-of-band line.</summary>
    internal bool IsOutOfBand { get; }

    /// <summary>Gets the prefix code assigned to this line (set by <see cref="HuffmanTable"/>).</summary>
    internal int PrefixCode { get; init; }
}

/// <summary>
/// A JBIG2 Huffman table (T.88 Annex B). Built from a list of lines; assigns the
/// canonical prefix codes per §B.3 on construction and decodes values per §B.4.
/// A decoded result may be the out-of-band marker (<see cref="DecodeResult.IsOutOfBand"/>).
/// </summary>
internal sealed class HuffmanTable
{
    private readonly HuffmanLine[] _lines;

    /// <summary>Initialises the table from its lines and assigns prefix codes (§B.3).</summary>
    /// <param name="lines">The table lines, in table order.</param>
    internal HuffmanTable(IReadOnlyList<HuffmanLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        _lines = AssignPrefixCodes(lines);
    }

    /// <summary>The outcome of decoding one value: either a number or the out-of-band marker.</summary>
    internal readonly struct DecodeResult
    {
        /// <summary>Initialises a result.</summary>
        /// <param name="value">The decoded value (ignored when out of band).</param>
        /// <param name="isOutOfBand">Whether the out-of-band line matched.</param>
        internal DecodeResult(long value, bool isOutOfBand)
        {
            Value = value;
            IsOutOfBand = isOutOfBand;
        }

        /// <summary>Gets the decoded value.</summary>
        internal long Value { get; }

        /// <summary>Gets a value indicating whether the out-of-band line matched.</summary>
        internal bool IsOutOfBand { get; }
    }

    /// <summary>
    /// Assigns canonical prefix codes to the lines from their prefix lengths
    /// (T.88 §B.3). Lines with a prefix length of 0 are left unused.
    /// </summary>
    /// <param name="lines">The lines to assign codes to.</param>
    /// <returns>A copy of the lines with <see cref="HuffmanLine.PrefixCode"/> set.</returns>
    private static HuffmanLine[] AssignPrefixCodes(IReadOnlyList<HuffmanLine> lines)
    {
        int maxLength = 0;
        foreach (HuffmanLine line in lines)
        {
            if (line.PrefixLength > maxLength)
            {
                maxLength = line.PrefixLength;
            }
        }

        int[] lengthCount = new int[maxLength + 1];
        foreach (HuffmanLine line in lines)
        {
            if (line.PrefixLength > 0)
            {
                lengthCount[line.PrefixLength]++;
            }
        }

        int[] firstCode = new int[maxLength + 2];
        int[] curCode = new int[maxLength + 2];
        lengthCount[0] = 0;
        firstCode[0] = 0;
        for (int len = 1; len <= maxLength; len++)
        {
            firstCode[len] = (firstCode[len - 1] + lengthCount[len - 1]) << 1;
            curCode[len] = firstCode[len];
        }

        HuffmanLine[] assigned = new HuffmanLine[lines.Count];
        for (int i = 0; i < lines.Count; i++)
        {
            HuffmanLine line = lines[i];
            if (line.PrefixLength > 0)
            {
                assigned[i] = line with { PrefixCode = curCode[line.PrefixLength] };
                curCode[line.PrefixLength]++;
            }
            else
            {
                assigned[i] = line;
            }
        }

        return assigned;
    }

    /// <summary>
    /// Decodes one value from <paramref name="reader"/> (T.88 §B.4): reads prefix
    /// bits until a line matches, then the range offset bits.
    /// </summary>
    /// <param name="reader">The bit reader positioned at a code.</param>
    /// <returns>The decoded value, or the out-of-band marker.</returns>
    internal DecodeResult DecodeValue(HuffmanReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);

        int code = 0;
        int length = 0;
        while (length < 32)
        {
            code = (code << 1) | reader.ReadBit();
            length++;
            for (int i = 0; i < _lines.Length; i++)
            {
                HuffmanLine line = _lines[i];
                if (line.PrefixLength == length && line.PrefixCode == code)
                {
                    return ReadRange(reader, line);
                }
            }
        }

        throw new FilterException(FilterName, "JBIG2 Huffman: no table line matched the prefix code.");
    }

    /// <summary>Reads the range offset for a matched line and forms the value (§B.4).</summary>
    /// <param name="reader">The bit reader.</param>
    /// <param name="line">The matched line.</param>
    /// <returns>The value, or the out-of-band marker.</returns>
    private static DecodeResult ReadRange(HuffmanReader reader, HuffmanLine line)
    {
        if (line.IsOutOfBand)
        {
            return new DecodeResult(0, true);
        }

        long offset = line.RangeLength == 0 ? 0 : reader.ReadBits(line.RangeLength);
        long value = line.IsLowerRange ? line.RangeLow - offset : line.RangeLow + offset;
        return new DecodeResult(value, false);
    }

    /// <summary>The JBIG2 filter name, for exception context.</summary>
    private const string FilterName = "JBIG2Decode";
}
