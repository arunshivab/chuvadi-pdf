// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.800 §B.6 — precinct partition, §B.7 — code-block partition.
//        A resolution is tiled into precincts of 2^PPx × 2^PPy; each subband is
//        tiled into code-blocks whose size is the COD code-block size capped by
//        the precinct size (halved for resolution > 0, where a precinct spans the
//        low and high bands). This covers the tile-at-origin case; general tile
//        offsets come with the full Decode wiring at the integration checkpoint.
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 8

using System;

namespace Chuvadi.Pdf.Codecs.Jpeg2000;

/// <summary>
/// Precinct and code-block partition sizing (ITU-T T.800 §B.6–B.7) for a tile at
/// the image origin. All exponents are log2 sizes (a precinct is 2^exp wide).
/// </summary>
internal static class PartitionGeometry
{
    /// <summary>
    /// The number of precincts spanning a resolution of size
    /// <paramref name="resolutionSize"/> along one axis, with precinct size
    /// 2^<paramref name="precinctExp"/>: ceil(size / 2^exp), or 0 when empty.
    /// </summary>
    /// <param name="resolutionSize">The resolution size along the axis.</param>
    /// <param name="precinctExp">The precinct size exponent (PPx or PPy).</param>
    /// <returns>The precinct count along the axis.</returns>
    internal static int PrecinctCount(int resolutionSize, int precinctExp)
    {
        if (resolutionSize < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(resolutionSize), "Size must be non-negative.");
        }

        return resolutionSize == 0 ? 0 : CeilShift(resolutionSize, precinctExp);
    }

    /// <summary>
    /// The effective code-block size exponent for a subband: the COD code-block
    /// exponent, capped by the precinct exponent (by precinctExp at resolution 0,
    /// by precinctExp − 1 at higher resolutions, per §B.7).
    /// </summary>
    /// <param name="codeBlockExp">The COD code-block exponent (log2 size, i.e. CodeBlockWidthExp + 2).</param>
    /// <param name="precinctExp">The precinct size exponent for the resolution.</param>
    /// <param name="resolution">The resolution level.</param>
    /// <returns>The effective code-block exponent for the subband.</returns>
    internal static int EffectiveCodeBlockExp(int codeBlockExp, int precinctExp, int resolution)
    {
        int cap = resolution == 0 ? precinctExp : precinctExp - 1;
        return codeBlockExp < cap ? codeBlockExp : cap;
    }

    /// <summary>
    /// The number of code-blocks spanning a subband of size
    /// <paramref name="bandSize"/> along one axis, with code-block size
    /// 2^<paramref name="codeBlockExp"/>: ceil(size / 2^exp), or 0 when empty.
    /// </summary>
    /// <param name="bandSize">The subband size along the axis.</param>
    /// <param name="codeBlockExp">The effective code-block exponent.</param>
    /// <returns>The code-block count along the axis.</returns>
    internal static int CodeBlockCount(int bandSize, int codeBlockExp)
    {
        if (bandSize < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(bandSize), "Size must be non-negative.");
        }

        return bandSize == 0 ? 0 : CeilShift(bandSize, codeBlockExp);
    }

    private static int CeilShift(int value, int exp)
    {
        return (int)(((long)value + (1L << exp) - 1) >> exp);
    }
}
