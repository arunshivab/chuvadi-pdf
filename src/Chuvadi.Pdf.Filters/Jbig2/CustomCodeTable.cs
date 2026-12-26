// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.88 (JBIG2) §B.2 and §7.4.13 — the code-table segment: a Huffman
//        table carried inline in the JBIG2 stream.
// CLEAN-ROOM: implemented from T.88 only; no third-party JBIG2 source consulted.
// PHASE: 3.37.0 — JBIG2 Huffman cp1. Builds a HuffmanTable from a code-table
//        segment's own bytes (flags, bounds, then per-line prefix/range lengths),
//        so streams that define their own tables need no standard-table data.

using System;
using System.Collections.Generic;

namespace Chuvadi.Pdf.Filters.Jbig2;

/// <summary>
/// Parses a JBIG2 code-table segment (T.88 §B.2) into a <see cref="HuffmanTable"/>.
/// The segment gives, byte-aligned, a flags byte (out-of-band flag, prefix-size
/// and range-size fields), a signed low and high bound, then a prefix length and
/// range length for each line from the low bound up to the high bound, followed by
/// a lower-range, an upper-range and (if flagged) an out-of-band line.
/// </summary>
internal static class CustomCodeTable
{
    /// <summary>The JBIG2 filter name, for exception context.</summary>
    private const string FilterName = "JBIG2Decode";

    /// <summary>
    /// Builds a Huffman table from the code-table segment data in
    /// <paramref name="reader"/>, positioned at the start of the segment body.
    /// </summary>
    /// <param name="reader">The bit reader at the segment body start.</param>
    /// <returns>The assembled Huffman table.</returns>
    internal static HuffmanTable Parse(HuffmanReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);

        int flags = (int)reader.ReadBits(8);
        bool hasOob = (flags & 0x01) != 0;
        int prefixSize = ((flags >> 1) & 0x07) + 1;
        int rangeSize = ((flags >> 4) & 0x07) + 1;

        int low = (int)reader.ReadBits(32);
        int high = (int)reader.ReadBits(32);
        if (high <= low)
        {
            throw new FilterException(FilterName, "JBIG2 code table: high bound must exceed low bound.");
        }

        List<HuffmanLine> lines = new List<HuffmanLine>();
        long current = low;
        while (current < high)
        {
            int prefixLength = (int)reader.ReadBits(prefixSize);
            int rangeLength = (int)reader.ReadBits(rangeSize);
            lines.Add(new HuffmanLine(prefixLength, rangeLength, current));
            long span = 1L << rangeLength;
            current += span;
            if (span <= 0 || lines.Count > 1_000_000)
            {
                throw new FilterException(FilterName, "JBIG2 code table: malformed range lengths.");
            }
        }

        int lowerPrefix = (int)reader.ReadBits(prefixSize);
        lines.Add(new HuffmanLine(lowerPrefix, 32, (long)low - 1, isLowerRange: true));

        int upperPrefix = (int)reader.ReadBits(prefixSize);
        lines.Add(new HuffmanLine(upperPrefix, 32, high));

        if (hasOob)
        {
            int oobPrefix = (int)reader.ReadBits(prefixSize);
            lines.Add(new HuffmanLine(oobPrefix, 0, 0, isOutOfBand: true));
        }

        return new HuffmanTable(lines);
    }
}
