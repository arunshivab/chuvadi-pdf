// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.800 Annex F — multi-level inverse DWT. The decomposition
//        pyramid is reconstructed from the coarsest resolution outward: for each
//        resolution r = 1..N, one inverse level is applied to the top-left
//        resolution-r rectangle (its LL quadrant is the resolution r−1 result).
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 7

namespace Chuvadi.Pdf.Codecs.Jpeg2000;

/// <summary>
/// Drives the multi-level inverse wavelet transform over a resolution pyramid
/// laid out in a single tile-component array (Mallat layout: the LL quadrant of
/// each resolution is the whole lower resolution). Reconstructs from resolution
/// 1 up to resolution N; on return the array holds the tile-component samples.
/// </summary>
internal static class InverseWaveletTransform
{
    /// <summary>
    /// Reconstructs a reversible (5/3) tile-component pyramid in place.
    /// </summary>
    /// <param name="data">The pyramid array (length = <paramref name="fullWidth"/> × <paramref name="fullHeight"/>).</param>
    /// <param name="fullWidth">The tile-component width (resolution N).</param>
    /// <param name="fullHeight">The tile-component height (resolution N).</param>
    /// <param name="numLevels">The number of decomposition levels N.</param>
    /// <param name="originX">The tile-component canvas x-origin (its position on the reference grid); its parity drives the wavelet phase.</param>
    /// <param name="originY">The tile-component canvas y-origin.</param>
    /// <param name="stopLevel">The resolution level to reconstruct up to (1..N); synthesis halts after it, leaving that resolution's image in the top-left rectangle (for a reduced-resolution decode). Defaults to N (full).</param>
    internal static void ReversibleMultiLevel(int[] data, int originX, int originY, int fullWidth, int fullHeight, int numLevels, int stopLevel = -1)
    {
        int last = stopLevel < 0 ? numLevels : stopLevel;
        for (int r = 1; r <= last; r++)
        {
            ResolutionGeometry g = Geometry(originX, originY, fullWidth, fullHeight, numLevels, r);
            ReversibleWavelet53.Inverse2DRegion(data, fullWidth, g.RegionWidth, g.RegionHeight, g.LowCountX, g.LowCountY, g.CasX, g.CasY);
        }
    }

    /// <summary>
    /// Reconstructs an irreversible (9/7) tile-component pyramid in place.
    /// </summary>
    /// <param name="data">The pyramid array (length = <paramref name="fullWidth"/> × <paramref name="fullHeight"/>).</param>
    /// <param name="fullWidth">The tile-component width (resolution N).</param>
    /// <param name="fullHeight">The tile-component height (resolution N).</param>
    /// <param name="numLevels">The number of decomposition levels N.</param>
    /// <param name="originX">The tile-component canvas x-origin (its position on the reference grid); its parity drives the wavelet phase.</param>
    /// <param name="originY">The tile-component canvas y-origin.</param>
    /// <param name="stopLevel">The resolution level to reconstruct up to (1..N); synthesis halts after it, leaving that resolution's image in the top-left rectangle (for a reduced-resolution decode). Defaults to N (full).</param>
    internal static void IrreversibleMultiLevel(double[] data, int originX, int originY, int fullWidth, int fullHeight, int numLevels, int stopLevel = -1)
    {
        int last = stopLevel < 0 ? numLevels : stopLevel;
        for (int r = 1; r <= last; r++)
        {
            ResolutionGeometry g = Geometry(originX, originY, fullWidth, fullHeight, numLevels, r);
            IrreversibleWavelet97.Inverse2DRegion(data, fullWidth, g.RegionWidth, g.RegionHeight, g.LowCountX, g.LowCountY, g.CasX, g.CasY);
        }
    }

    /// <summary>
    /// Reconstructs a reversible (5/3) pyramid for a tile-component at the
    /// reference-grid origin (even phase on both axes).
    /// </summary>
    /// <param name="data">The pyramid array.</param>
    /// <param name="fullWidth">The tile-component width.</param>
    /// <param name="fullHeight">The tile-component height.</param>
    /// <param name="numLevels">The number of decomposition levels.</param>
    /// <param name="stopLevel">The resolution level to reconstruct up to (default N).</param>
    internal static void ReversibleMultiLevel(int[] data, int fullWidth, int fullHeight, int numLevels, int stopLevel = -1)
    {
        ReversibleMultiLevel(data, 0, 0, fullWidth, fullHeight, numLevels, stopLevel);
    }

    /// <summary>
    /// Reconstructs an irreversible (9/7) pyramid for a tile-component at the
    /// reference-grid origin (even phase on both axes).
    /// </summary>
    /// <param name="data">The pyramid array.</param>
    /// <param name="fullWidth">The tile-component width.</param>
    /// <param name="fullHeight">The tile-component height.</param>
    /// <param name="numLevels">The number of decomposition levels.</param>
    /// <param name="stopLevel">The resolution level to reconstruct up to (default N).</param>
    internal static void IrreversibleMultiLevel(double[] data, int fullWidth, int fullHeight, int numLevels, int stopLevel = -1)
    {
        IrreversibleMultiLevel(data, 0, 0, fullWidth, fullHeight, numLevels, stopLevel);
    }

    // Canvas-anchored geometry for the level that reconstructs resolution r from
    // resolution r-1 (ITU-T T.800 §B.5): the resolution extents are the reference-
    // grid coordinates divided down and rounded up, so the low-pass count is the
    // coarser resolution's size and the canvas start parity is the finer
    // resolution's origin parity.
    private static ResolutionGeometry Geometry(int originX, int originY, int fullWidth, int fullHeight, int numLevels, int r)
    {
        int endX = originX + fullWidth;
        int endY = originY + fullHeight;
        int shift = numLevels - r;
        int shiftPrev = shift + 1;
        int rx0 = CeilShift(originX, shift);
        int ry0 = CeilShift(originY, shift);
        return new ResolutionGeometry
        {
            RegionWidth = CeilShift(endX, shift) - rx0,
            RegionHeight = CeilShift(endY, shift) - ry0,
            LowCountX = CeilShift(endX, shiftPrev) - CeilShift(originX, shiftPrev),
            LowCountY = CeilShift(endY, shiftPrev) - CeilShift(originY, shiftPrev),
            CasX = rx0 & 1,
            CasY = ry0 & 1,
        };
    }

    private static int CeilShift(int value, int shift)
    {
        return (int)(((long)value + (1L << shift) - 1) >> shift);
    }

    private struct ResolutionGeometry
    {
        internal int RegionWidth;
        internal int RegionHeight;
        internal int LowCountX;
        internal int LowCountY;
        internal int CasX;
        internal int CasY;
    }
}
