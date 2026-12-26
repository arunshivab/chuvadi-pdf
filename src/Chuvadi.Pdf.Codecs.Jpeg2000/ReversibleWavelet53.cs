// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.800 Annex F — the reversible 5/3 (LeGall) inverse discrete
//        wavelet transform by the lifting scheme, with whole-sample symmetric
//        boundary extension. Integer-exact: it reverses the forward transform
//        with no rounding loss (the lossless path).
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 5

namespace Chuvadi.Pdf.Codecs.Jpeg2000;

/// <summary>
/// The inverse reversible 5/3 wavelet (ITU-T T.800 Annex F) used for lossless
/// JPEG 2000. The 1D synthesis takes a deinterleaved low/high subband pair and
/// reconstructs the signal by lifting; the 2D synthesis reconstructs one
/// decomposition level of a Mallat-layout array (low-pass toward the origin on
/// each axis) by a vertical pass followed by a horizontal pass. Only decodes:
/// there is no forward transform here.
/// </summary>
internal static class ReversibleWavelet53
{
    /// <summary>
    /// Reconstructs one decomposition level in place. The array is in Mallat
    /// layout for this level: along each axis the first ceil(size/2) positions
    /// hold the low-pass coefficients and the remainder the high-pass. On return
    /// the whole array is the reconstructed (next-finer or final) sample band.
    /// </summary>
    /// <param name="data">The row-major level data (length = <paramref name="width"/> × <paramref name="height"/>).</param>
    /// <param name="width">The level width in samples.</param>
    /// <param name="height">The level height in samples.</param>
    internal static void Inverse2DLevel(int[] data, int width, int height)
    {
        Inverse2DRegion(data, width, width, height);
    }

    /// <summary>
    /// Reconstructs one decomposition level over the top-left
    /// <paramref name="regionWidth"/> × <paramref name="regionHeight"/> rectangle
    /// of an array whose full rows are <paramref name="rowStride"/> wide. Used by
    /// the multi-level driver, where each level occupies a growing sub-rectangle
    /// of the resolution pyramid.
    /// </summary>
    /// <param name="data">The backing pyramid array.</param>
    /// <param name="rowStride">The full row width of <paramref name="data"/>.</param>
    /// <param name="regionWidth">The level width to transform.</param>
    /// <param name="regionHeight">The level height to transform.</param>
    internal static void Inverse2DRegion(int[] data, int rowStride, int regionWidth, int regionHeight)
    {
        Inverse2DRegion(data, rowStride, regionWidth, regionHeight, (regionWidth + 1) / 2, (regionHeight + 1) / 2, 0, 0);
    }

    /// <summary>
    /// Reconstructs one decomposition level over a canvas-anchored region. The
    /// low-pass sample counts (<paramref name="lowCountX"/>,
    /// <paramref name="lowCountY"/>) and the canvas start parities
    /// (<paramref name="startParityX"/>, <paramref name="startParityY"/>) are taken from the tile-
    /// component's position on the reference grid, so odd tile-component origins
    /// reconstruct with the correct even/odd sample phase (ITU-T T.800 §F.3.4).
    /// </summary>
    /// <param name="data">The backing pyramid array.</param>
    /// <param name="rowStride">The full row width of <paramref name="data"/>.</param>
    /// <param name="regionWidth">The level width to transform.</param>
    /// <param name="regionHeight">The level height to transform.</param>
    /// <param name="lowCountX">The number of low-pass columns (the deinterleaved low part along x).</param>
    /// <param name="lowCountY">The number of low-pass rows (the deinterleaved low part along y).</param>
    /// <param name="startParityX">The canvas start parity along x (0 if the region's first column is an even canvas index, else 1).</param>
    /// <param name="startParityY">The canvas start parity along y.</param>
    internal static void Inverse2DRegion(int[] data, int rowStride, int regionWidth, int regionHeight, int lowCountX, int lowCountY, int startParityX, int startParityY)
    {
        for (int y = 0; y < regionHeight; y++)
        {
            Inverse1D(data, y * rowStride, 1, regionWidth, lowCountX, startParityX);
        }

        for (int x = 0; x < regionWidth; x++)
        {
            Inverse1D(data, x, rowStride, regionHeight, lowCountY, startParityY);
        }
    }

    /// <summary>
    /// Reconstructs one strided 1D signal in place. The <paramref name="length"/>
    /// positions start deinterleaved (low-pass first, then high-pass) and end as
    /// the reconstructed interleaved samples.
    /// </summary>
    /// <param name="data">The backing array.</param>
    /// <param name="offset">The index of the first sample.</param>
    /// <param name="stride">The step between consecutive samples.</param>
    /// <param name="length">The number of samples in the signal.</param>
    internal static void Inverse1D(int[] data, int offset, int stride, int length)
    {
        Inverse1D(data, offset, stride, length, (length + 1) / 2, 0);
    }

    /// <summary>
    /// Reconstructs one strided 1D signal whose first sample sits at canvas parity
    /// <paramref name="startParity"/> (0 = even canvas index, low-pass; 1 = odd, high-pass),
    /// with <paramref name="lowCount"/> low-pass samples stored first. The low-pass
    /// samples land on the even-canvas positions and the high-pass on the odd, so
    /// an odd tile-component origin reconstructs with the correct phase.
    /// </summary>
    /// <param name="data">The backing array.</param>
    /// <param name="offset">The index of the first sample.</param>
    /// <param name="stride">The step between consecutive samples.</param>
    /// <param name="length">The number of samples in the signal.</param>
    /// <param name="lowCount">The number of low-pass samples (stored first in the deinterleaved input).</param>
    /// <param name="startParity">The canvas start parity (0 if the first sample is an even canvas index, else 1).</param>
    internal static void Inverse1D(int[] data, int offset, int stride, int length, int lowCount, int startParity)
    {
        if (length == 1)
        {
            // A single coefficient passes through unchanged under the reversible
            // 5/3 kernel, whether it is the lone low-pass (startParity 0) or high-pass
            // (startParity 1) sample of the degenerate one-sample band.
            return;
        }

        int highCount = length - lowCount;
        int[] s = new int[length];
        for (int k = 0; k < lowCount; k++)
        {
            s[startParity + (2 * k)] = data[offset + (k * stride)];
        }

        for (int k = 0; k < highCount; k++)
        {
            s[(1 - startParity) + (2 * k)] = data[offset + ((lowCount + k) * stride)];
        }

        // Undo the update step on the even-canvas (low-pass) samples: local index
        // parity startParity.
        for (int i = startParity; i < length; i += 2)
        {
            s[i] -= (Symmetric(s, i - 1, length) + Symmetric(s, i + 1, length) + 2) >> 2;
        }

        // Undo the predict step on the odd-canvas (high-pass) samples.
        for (int i = 1 - startParity; i < length; i += 2)
        {
            s[i] += (Symmetric(s, i - 1, length) + Symmetric(s, i + 1, length)) >> 1;
        }

        for (int i = 0; i < length; i++)
        {
            data[offset + (i * stride)] = s[i];
        }
    }

    private static int Symmetric(int[] s, int index, int length)
    {
        if (length == 1)
        {
            return s[0];
        }

        int period = 2 * (length - 1);
        index %= period;
        if (index < 0)
        {
            index += period;
        }

        if (index >= length)
        {
            index = period - index;
        }

        return s[index];
    }
}
