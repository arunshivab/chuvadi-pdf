// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.88 (JBIG2) Annex B.5 — the standard Huffman tables (B.1-B.15).
// CLEAN-ROOM: implemented from T.88 only; no third-party JBIG2 source consulted.
// PROVENANCE: tables B.1-B.15 transcribed from ITU-T Rec. T.88 (02/2000),
//   file T-REC-T.88-200002-S-E.pdf, Annex B.5, pages 89-96,
//   SHA-256 a94850aa659f4c5267051d1e17081dc4ffd04531c3d659c6bc2835802035ec69.
//   Each line is (PREFLEN, RANGELEN, RANGELOW) in the exact table-row order the spec
//   lists (order is significant: §B.3 assigns canonical codes to equal-length lines in
//   that order). The lower-range line (encoding "(RANGELOW - VAL)") is marked
//   isLowerRange; the OOB line is marked isOutOfBand. (Amendments 1-3 (2003) do not
//   change these base tables.)
// PHASE: 3.37.0 — JBIG2 Huffman standard tables.

using System;
using System.Collections.Generic;

namespace Chuvadi.Pdf.Filters.Jbig2;

/// <summary>
/// The 15 standard JBIG2 Huffman tables (ITU-T T.88 Annex B.5, tables B.1-B.15), which
/// may be used in the appropriate contexts without being transmitted. Tables built from
/// custom code-table segments are handled by <see cref="CustomCodeTable"/>.
/// </summary>
internal static class StandardHuffmanTables
{
    /// <summary>Standard Huffman table B.1 (table A): non-negative values.</summary>
    internal static HuffmanTable B1 { get; } = new HuffmanTable(new List<HuffmanLine>
    {
        new HuffmanLine(1, 4, 0),
        new HuffmanLine(2, 8, 16),
        new HuffmanLine(3, 16, 272),
        new HuffmanLine(3, 32, 65808),
    });

    /// <summary>Standard Huffman table B.2 (table B): small non-negative values with OOB.</summary>
    internal static HuffmanTable B2 { get; } = new HuffmanTable(new List<HuffmanLine>
    {
        new HuffmanLine(1, 0, 0),
        new HuffmanLine(2, 0, 1),
        new HuffmanLine(3, 0, 2),
        new HuffmanLine(4, 3, 3),
        new HuffmanLine(5, 6, 11),
        new HuffmanLine(6, 32, 75),
        new HuffmanLine(6, 0, 0, isOutOfBand: true),
    });

    /// <summary>Standard Huffman table B.3 (table C): small signed values with OOB.</summary>
    internal static HuffmanTable B3 { get; } = new HuffmanTable(new List<HuffmanLine>
    {
        new HuffmanLine(8, 8, -256),
        new HuffmanLine(1, 0, 0),
        new HuffmanLine(2, 0, 1),
        new HuffmanLine(3, 0, 2),
        new HuffmanLine(4, 3, 3),
        new HuffmanLine(5, 6, 11),
        new HuffmanLine(8, 32, -257, isLowerRange: true),
        new HuffmanLine(7, 32, 75),
        new HuffmanLine(6, 0, 0, isOutOfBand: true),
    });

    /// <summary>Standard Huffman table B.4 (table D): small positive values.</summary>
    internal static HuffmanTable B4 { get; } = new HuffmanTable(new List<HuffmanLine>
    {
        new HuffmanLine(1, 0, 1),
        new HuffmanLine(2, 0, 2),
        new HuffmanLine(3, 0, 3),
        new HuffmanLine(4, 3, 4),
        new HuffmanLine(5, 6, 12),
        new HuffmanLine(5, 32, 76),
    });

    /// <summary>Standard Huffman table B.5 (table E): small signed values.</summary>
    internal static HuffmanTable B5 { get; } = new HuffmanTable(new List<HuffmanLine>
    {
        new HuffmanLine(7, 8, -255),
        new HuffmanLine(1, 0, 1),
        new HuffmanLine(2, 0, 2),
        new HuffmanLine(3, 0, 3),
        new HuffmanLine(4, 3, 4),
        new HuffmanLine(5, 6, 12),
        new HuffmanLine(7, 32, -256, isLowerRange: true),
        new HuffmanLine(6, 32, 76),
    });

    /// <summary>Standard Huffman table B.6 (table F): medium signed values.</summary>
    internal static HuffmanTable B6 { get; } = new HuffmanTable(new List<HuffmanLine>
    {
        new HuffmanLine(5, 10, -2048),
        new HuffmanLine(4, 9, -1024),
        new HuffmanLine(4, 8, -512),
        new HuffmanLine(4, 7, -256),
        new HuffmanLine(5, 6, -128),
        new HuffmanLine(5, 5, -64),
        new HuffmanLine(4, 5, -32),
        new HuffmanLine(2, 7, 0),
        new HuffmanLine(3, 7, 128),
        new HuffmanLine(3, 8, 256),
        new HuffmanLine(4, 9, 512),
        new HuffmanLine(4, 10, 1024),
        new HuffmanLine(6, 32, -2049, isLowerRange: true),
        new HuffmanLine(6, 32, 2048),
    });

    /// <summary>Standard Huffman table B.7 (table G): medium signed values.</summary>
    internal static HuffmanTable B7 { get; } = new HuffmanTable(new List<HuffmanLine>
    {
        new HuffmanLine(4, 9, -1024),
        new HuffmanLine(3, 8, -512),
        new HuffmanLine(4, 7, -256),
        new HuffmanLine(5, 6, -128),
        new HuffmanLine(5, 5, -64),
        new HuffmanLine(4, 5, -32),
        new HuffmanLine(4, 5, 0),
        new HuffmanLine(5, 5, 32),
        new HuffmanLine(5, 6, 64),
        new HuffmanLine(4, 7, 128),
        new HuffmanLine(3, 8, 256),
        new HuffmanLine(3, 9, 512),
        new HuffmanLine(3, 10, 1024),
        new HuffmanLine(5, 32, -1025, isLowerRange: true),
        new HuffmanLine(5, 32, 2048),
    });

    /// <summary>Standard Huffman table B.8 (table H): skewed signed values with OOB.</summary>
    internal static HuffmanTable B8 { get; } = new HuffmanTable(new List<HuffmanLine>
    {
        new HuffmanLine(8, 3, -15),
        new HuffmanLine(9, 1, -7),
        new HuffmanLine(8, 1, -5),
        new HuffmanLine(9, 0, -3),
        new HuffmanLine(7, 0, -2),
        new HuffmanLine(4, 0, -1),
        new HuffmanLine(2, 1, 0),
        new HuffmanLine(5, 0, 2),
        new HuffmanLine(6, 0, 3),
        new HuffmanLine(3, 4, 4),
        new HuffmanLine(6, 1, 20),
        new HuffmanLine(4, 4, 22),
        new HuffmanLine(4, 5, 38),
        new HuffmanLine(5, 6, 70),
        new HuffmanLine(5, 7, 134),
        new HuffmanLine(6, 7, 262),
        new HuffmanLine(7, 8, 390),
        new HuffmanLine(6, 10, 646),
        new HuffmanLine(9, 32, -16, isLowerRange: true),
        new HuffmanLine(9, 32, 1670),
        new HuffmanLine(2, 0, 0, isOutOfBand: true),
    });

    /// <summary>Standard Huffman table B.9 (table I): skewed signed values with OOB.</summary>
    internal static HuffmanTable B9 { get; } = new HuffmanTable(new List<HuffmanLine>
    {
        new HuffmanLine(8, 4, -31),
        new HuffmanLine(9, 2, -15),
        new HuffmanLine(8, 2, -11),
        new HuffmanLine(9, 1, -7),
        new HuffmanLine(7, 1, -5),
        new HuffmanLine(4, 1, -3),
        new HuffmanLine(3, 1, -1),
        new HuffmanLine(3, 1, 1),
        new HuffmanLine(5, 1, 3),
        new HuffmanLine(6, 1, 5),
        new HuffmanLine(3, 5, 7),
        new HuffmanLine(6, 2, 39),
        new HuffmanLine(4, 5, 43),
        new HuffmanLine(4, 6, 75),
        new HuffmanLine(5, 7, 139),
        new HuffmanLine(5, 8, 267),
        new HuffmanLine(6, 8, 523),
        new HuffmanLine(7, 9, 779),
        new HuffmanLine(6, 11, 1291),
        new HuffmanLine(9, 32, -32, isLowerRange: true),
        new HuffmanLine(9, 32, 3339),
        new HuffmanLine(2, 0, 0, isOutOfBand: true),
    });

    /// <summary>Standard Huffman table B.10 (table J): skewed signed values with OOB.</summary>
    internal static HuffmanTable B10 { get; } = new HuffmanTable(new List<HuffmanLine>
    {
        new HuffmanLine(7, 4, -21),
        new HuffmanLine(8, 0, -5),
        new HuffmanLine(7, 0, -4),
        new HuffmanLine(5, 0, -3),
        new HuffmanLine(2, 2, -2),
        new HuffmanLine(5, 0, 2),
        new HuffmanLine(6, 0, 3),
        new HuffmanLine(7, 0, 4),
        new HuffmanLine(8, 0, 5),
        new HuffmanLine(2, 6, 6),
        new HuffmanLine(5, 5, 70),
        new HuffmanLine(6, 5, 102),
        new HuffmanLine(6, 6, 134),
        new HuffmanLine(6, 7, 198),
        new HuffmanLine(6, 8, 326),
        new HuffmanLine(6, 9, 582),
        new HuffmanLine(6, 10, 1094),
        new HuffmanLine(7, 11, 2118),
        new HuffmanLine(8, 32, -22, isLowerRange: true),
        new HuffmanLine(8, 32, 4166),
        new HuffmanLine(2, 0, 0, isOutOfBand: true),
    });

    /// <summary>Standard Huffman table B.11 (table K): small positive values.</summary>
    internal static HuffmanTable B11 { get; } = new HuffmanTable(new List<HuffmanLine>
    {
        new HuffmanLine(1, 0, 1),
        new HuffmanLine(2, 1, 2),
        new HuffmanLine(4, 0, 4),
        new HuffmanLine(4, 1, 5),
        new HuffmanLine(5, 1, 7),
        new HuffmanLine(5, 2, 9),
        new HuffmanLine(6, 2, 13),
        new HuffmanLine(7, 2, 17),
        new HuffmanLine(7, 3, 21),
        new HuffmanLine(7, 4, 29),
        new HuffmanLine(7, 5, 45),
        new HuffmanLine(7, 6, 77),
        new HuffmanLine(7, 32, 141),
    });

    /// <summary>Standard Huffman table B.12 (table L): small positive values.</summary>
    internal static HuffmanTable B12 { get; } = new HuffmanTable(new List<HuffmanLine>
    {
        new HuffmanLine(1, 0, 1),
        new HuffmanLine(2, 0, 2),
        new HuffmanLine(3, 1, 3),
        new HuffmanLine(5, 0, 5),
        new HuffmanLine(5, 1, 6),
        new HuffmanLine(6, 1, 8),
        new HuffmanLine(7, 0, 10),
        new HuffmanLine(7, 1, 11),
        new HuffmanLine(7, 2, 13),
        new HuffmanLine(7, 3, 17),
        new HuffmanLine(7, 4, 25),
        new HuffmanLine(8, 5, 41),
        new HuffmanLine(8, 32, 73),
    });

    /// <summary>Standard Huffman table B.13 (table M): small positive values.</summary>
    internal static HuffmanTable B13 { get; } = new HuffmanTable(new List<HuffmanLine>
    {
        new HuffmanLine(1, 0, 1),
        new HuffmanLine(3, 0, 2),
        new HuffmanLine(4, 0, 3),
        new HuffmanLine(5, 0, 4),
        new HuffmanLine(4, 1, 5),
        new HuffmanLine(3, 3, 7),
        new HuffmanLine(6, 1, 15),
        new HuffmanLine(6, 2, 17),
        new HuffmanLine(6, 3, 21),
        new HuffmanLine(6, 4, 29),
        new HuffmanLine(6, 5, 45),
        new HuffmanLine(7, 6, 77),
        new HuffmanLine(7, 32, 141),
    });

    /// <summary>Standard Huffman table B.14 (table N): the values -2 to 2.</summary>
    internal static HuffmanTable B14 { get; } = new HuffmanTable(new List<HuffmanLine>
    {
        new HuffmanLine(3, 0, -2),
        new HuffmanLine(3, 0, -1),
        new HuffmanLine(1, 0, 0),
        new HuffmanLine(3, 0, 1),
        new HuffmanLine(3, 0, 2),
    });

    /// <summary>Standard Huffman table B.15 (table O): small signed values.</summary>
    internal static HuffmanTable B15 { get; } = new HuffmanTable(new List<HuffmanLine>
    {
        new HuffmanLine(7, 4, -24),
        new HuffmanLine(6, 2, -8),
        new HuffmanLine(5, 1, -4),
        new HuffmanLine(4, 0, -2),
        new HuffmanLine(3, 0, -1),
        new HuffmanLine(1, 0, 0),
        new HuffmanLine(3, 0, 1),
        new HuffmanLine(4, 0, 2),
        new HuffmanLine(5, 1, 3),
        new HuffmanLine(6, 2, 5),
        new HuffmanLine(7, 4, 9),
        new HuffmanLine(7, 32, -25, isLowerRange: true),
        new HuffmanLine(7, 32, 25),
    });

    /// <summary>
    /// Gets the standard Huffman table with the given 1-based number (1 = B.1 ... 15 = B.15).
    /// </summary>
    /// <param name="number">The table number, 1 to 15.</param>
    /// <returns>The requested standard table.</returns>
    internal static HuffmanTable GetStandardTable(int number)
    {
        return number switch
        {
            1 => B1,
            2 => B2,
            3 => B3,
            4 => B4,
            5 => B5,
            6 => B6,
            7 => B7,
            8 => B8,
            9 => B9,
            10 => B10,
            11 => B11,
            12 => B12,
            13 => B13,
            14 => B14,
            15 => B15,
            _ => throw new ArgumentOutOfRangeException(nameof(number)),
        };
    }
}
