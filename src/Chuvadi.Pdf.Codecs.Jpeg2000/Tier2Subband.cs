// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.800 §B.10 — a subband's code-block grid within one precinct,
//        with its two tag trees (inclusion and zero-bit-plane).
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 4

using System;

namespace Chuvadi.Pdf.Codecs.Jpeg2000;

/// <summary>
/// One subband's code-block grid inside a precinct, together with the two tag
/// trees a packet header uses for it: the inclusion tree (first-inclusion layer)
/// and the zero-bit-plane tree. The code-block state array is row-major.
/// </summary>
internal sealed class Tier2Subband
{
    /// <summary>Creates a subband with a <paramref name="columns"/> × <paramref name="rows"/> code-block grid.</summary>
    /// <param name="columns">Code-blocks across (&gt; 0).</param>
    /// <param name="rows">Code-blocks down (&gt; 0).</param>
    /// <param name="maxBitPlanes">The maximum magnitude bit-planes for this subband (bounds the zero-bit-plane count).</param>
    internal Tier2Subband(int columns, int rows, int maxBitPlanes)
    {
        if (columns <= 0 || rows <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(columns), "Code-block grid must be positive.");
        }

        Columns = columns;
        Rows = rows;
        MaxBitPlanes = maxBitPlanes;
        Inclusion = new TagTreeDecoder(columns, rows);
        ZeroBitPlanes = new TagTreeDecoder(columns, rows);
        CodeBlocks = new Tier2CodeBlock[columns * rows];
        for (int i = 0; i < CodeBlocks.Length; i++)
        {
            CodeBlocks[i] = new Tier2CodeBlock();
        }
    }

    /// <summary>Code-blocks across the subband's precinct.</summary>
    internal int Columns { get; }

    /// <summary>Code-blocks down the subband's precinct.</summary>
    internal int Rows { get; }

    /// <summary>The maximum magnitude bit-planes for this subband.</summary>
    internal int MaxBitPlanes { get; }

    /// <summary>The inclusion tag tree (leaf value = first-inclusion layer).</summary>
    internal TagTreeDecoder Inclusion { get; }

    /// <summary>The zero-bit-plane tag tree (leaf value = count of all-zero top planes).</summary>
    internal TagTreeDecoder ZeroBitPlanes { get; }

    /// <summary>The row-major code-block state (<see cref="Columns"/> × <see cref="Rows"/>).</summary>
    internal Tier2CodeBlock[] CodeBlocks { get; }
}
