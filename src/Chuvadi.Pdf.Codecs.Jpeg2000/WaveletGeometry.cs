// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.800 §B.5 — resolution-level geometry. For a tile-component with
//        N decomposition levels there are N+1 resolution levels; the size of
//        resolution r is the tile-component size reduced by 2^(N-r), rounded up.
//        (This covers the tile-at-origin case; general tile offsets come with the
//        full precinct partition at the integration checkpoint.)
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 7

using System;

namespace Chuvadi.Pdf.Codecs.Jpeg2000;

/// <summary>
/// Resolution-level sizing for the inverse wavelet transform (ITU-T T.800 §B.5).
/// A tile-component of a given size, transformed with N decomposition levels,
/// has resolutions 0..N; resolution r has size ceil(size / 2^(N-r)). Resolution
/// N is the full tile-component and resolution 0 is the single LL band.
/// </summary>
internal static class WaveletGeometry
{
    /// <summary>
    /// The size of resolution <paramref name="resolution"/> along one axis:
    /// ceil(<paramref name="fullSize"/> / 2^(<paramref name="numLevels"/> −
    /// <paramref name="resolution"/>)).
    /// </summary>
    /// <param name="fullSize">The tile-component size along the axis (&gt; 0).</param>
    /// <param name="numLevels">The number of decomposition levels (0 or more).</param>
    /// <param name="resolution">The resolution level (0..<paramref name="numLevels"/>).</param>
    /// <returns>The resolution size along the axis.</returns>
    internal static int ResolutionSize(int fullSize, int numLevels, int resolution)
    {
        if (fullSize <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(fullSize), "Size must be positive.");
        }

        if (numLevels < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(numLevels), "Levels must be non-negative.");
        }

        if (resolution < 0 || resolution > numLevels)
        {
            throw new ArgumentOutOfRangeException(nameof(resolution), "Resolution must be 0..numLevels.");
        }

        int shift = numLevels - resolution;
        return (int)(((long)fullSize + (1L << shift) - 1) >> shift);
    }

    /// <summary>
    /// The low-pass part size of the split at resolution <paramref name="resolution"/>
    /// (≥ 1) along one axis — equal to resolution r−1's size (the LL quadrant).
    /// </summary>
    /// <param name="fullSize">The tile-component size along the axis.</param>
    /// <param name="numLevels">The number of decomposition levels.</param>
    /// <param name="resolution">The resolution level (1..numLevels).</param>
    /// <returns>The low-pass band size along the axis.</returns>
    internal static int SubbandLow(int fullSize, int numLevels, int resolution)
    {
        if (resolution < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(resolution), "Subband split applies to resolution 1 and up.");
        }

        return ResolutionSize(fullSize, numLevels, resolution - 1);
    }

    /// <summary>
    /// The high-pass part size of the split at resolution <paramref name="resolution"/>
    /// (≥ 1) along one axis — resolution r's size minus resolution r−1's.
    /// </summary>
    /// <param name="fullSize">The tile-component size along the axis.</param>
    /// <param name="numLevels">The number of decomposition levels.</param>
    /// <param name="resolution">The resolution level (1..numLevels).</param>
    /// <returns>The high-pass band size along the axis.</returns>
    internal static int SubbandHigh(int fullSize, int numLevels, int resolution)
    {
        if (resolution < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(resolution), "Subband split applies to resolution 1 and up.");
        }

        return ResolutionSize(fullSize, numLevels, resolution) - ResolutionSize(fullSize, numLevels, resolution - 1);
    }
}
