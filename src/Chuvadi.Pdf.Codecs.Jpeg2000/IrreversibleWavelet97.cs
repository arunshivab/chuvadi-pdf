// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.800 Annex F — the irreversible 9/7 (Daubechies CDF 9/7) inverse
//        discrete wavelet transform by the lifting scheme, with whole-sample
//        symmetric boundary extension. Floating point; used for lossy JPEG 2000.
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 6

namespace Chuvadi.Pdf.Codecs.Jpeg2000;

/// <summary>
/// The inverse irreversible 9/7 wavelet (ITU-T T.800 Annex F) by lifting. The
/// four lifting coefficients and the scaling factor are the standard CDF 9/7
/// values. The 1D synthesis reconstructs a deinterleaved low/high subband pair;
/// the 2D synthesis reconstructs one decomposition level of a Mallat-layout
/// array (vertical pass then horizontal). Only decodes: no forward transform.
/// </summary>
internal static class IrreversibleWavelet97
{
    private const double Alpha = -1.586134342059924;
    private const double Beta = -0.052980118572961;
    private const double Gamma = 0.882911075530934;
    private const double Delta = 0.443506852043971;
    private const double ScaleK = 1.230174104914001;

    /// <summary>
    /// Reconstructs one decomposition level in place (Mallat layout: along each
    /// axis the first ceil(size/2) positions hold low-pass coefficients, the rest
    /// high-pass). Vertical synthesis first, then horizontal.
    /// </summary>
    /// <param name="data">The row-major level data (length = <paramref name="width"/> × <paramref name="height"/>).</param>
    /// <param name="width">The level width in samples.</param>
    /// <param name="height">The level height in samples.</param>
    internal static void Inverse2DLevel(double[] data, int width, int height)
    {
        Inverse2DRegion(data, width, width, height);
    }

    /// <summary>
    /// Reconstructs one decomposition level over the top-left
    /// <paramref name="regionWidth"/> × <paramref name="regionHeight"/> rectangle
    /// of an array whose full rows are <paramref name="rowStride"/> wide.
    /// </summary>
    /// <param name="data">The backing pyramid array.</param>
    /// <param name="rowStride">The full row width of <paramref name="data"/>.</param>
    /// <param name="regionWidth">The level width to transform.</param>
    /// <param name="regionHeight">The level height to transform.</param>
    internal static void Inverse2DRegion(double[] data, int rowStride, int regionWidth, int regionHeight)
    {
        Inverse2DRegion(data, rowStride, regionWidth, regionHeight, (regionWidth + 1) / 2, (regionHeight + 1) / 2, 0, 0);
    }

    /// <summary>
    /// Reconstructs one decomposition level over a canvas-anchored region, with the
    /// low-pass sample counts and canvas start parities taken from the tile-
    /// component's position on the reference grid so odd origins reconstruct with
    /// the correct even/odd phase (ITU-T T.800 §F.3.4).
    /// </summary>
    /// <param name="data">The backing pyramid array.</param>
    /// <param name="rowStride">The full row width of <paramref name="data"/>.</param>
    /// <param name="regionWidth">The level width to transform.</param>
    /// <param name="regionHeight">The level height to transform.</param>
    /// <param name="lowCountX">The number of low-pass columns.</param>
    /// <param name="lowCountY">The number of low-pass rows.</param>
    /// <param name="startParityX">The canvas start parity along x.</param>
    /// <param name="startParityY">The canvas start parity along y.</param>
    internal static void Inverse2DRegion(double[] data, int rowStride, int regionWidth, int regionHeight, int lowCountX, int lowCountY, int startParityX, int startParityY)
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
    /// Reconstructs one strided 1D signal in place. The positions start
    /// deinterleaved (low-pass first, then high-pass) and end as the reconstructed
    /// interleaved samples.
    /// </summary>
    /// <param name="data">The backing array.</param>
    /// <param name="offset">The index of the first sample.</param>
    /// <param name="stride">The step between consecutive samples.</param>
    /// <param name="length">The number of samples in the signal.</param>
    internal static void Inverse1D(double[] data, int offset, int stride, int length)
    {
        Inverse1D(data, offset, stride, length, (length + 1) / 2, 0);
    }

    /// <summary>
    /// Reconstructs one strided 1D signal whose first sample sits at canvas parity
    /// <paramref name="startParity"/> (0 = even canvas index, low-pass; 1 = odd, high-pass),
    /// with <paramref name="lowCount"/> low-pass samples stored first, so an odd
    /// tile-component origin reconstructs with the correct phase.
    /// </summary>
    /// <param name="data">The backing array.</param>
    /// <param name="offset">The index of the first sample.</param>
    /// <param name="stride">The step between consecutive samples.</param>
    /// <param name="length">The number of samples in the signal.</param>
    /// <param name="lowCount">The number of low-pass samples (stored first in the deinterleaved input).</param>
    /// <param name="startParity">The canvas start parity (0 if the first sample is an even canvas index, else 1).</param>
    internal static void Inverse1D(double[] data, int offset, int stride, int length, int lowCount, int startParity)
    {
        if (length == 1)
        {
            // A single-sample band is not scaled by the lifting gain (ITU-T T.800
            // §F.3.6): an even-canvas (low) coefficient passes through unchanged, an
            // odd-canvas (high) coefficient is halved.
            if (startParity == 1)
            {
                data[offset] *= 0.5;
            }

            return;
        }

        int highCount = length - lowCount;
        double[] s = new double[length];
        for (int k = 0; k < lowCount; k++)
        {
            s[startParity + (2 * k)] = data[offset + (k * stride)];
        }

        for (int k = 0; k < highCount; k++)
        {
            s[(1 - startParity) + (2 * k)] = data[offset + ((lowCount + k) * stride)];
        }

        // Undo scaling: low-pass (even canvas) by K, high-pass (odd canvas) by 1/K.
        for (int i = startParity; i < length; i += 2)
        {
            s[i] *= ScaleK;
        }

        for (int i = 1 - startParity; i < length; i += 2)
        {
            s[i] /= ScaleK;
        }

        // Undo the lifting steps in reverse order (delta, gamma, beta, alpha). Delta
        // and beta act on the even-canvas (low) samples, gamma and alpha on the odd.
        for (int i = startParity; i < length; i += 2)
        {
            s[i] -= Delta * (Symmetric(s, i - 1, length) + Symmetric(s, i + 1, length));
        }

        for (int i = 1 - startParity; i < length; i += 2)
        {
            s[i] -= Gamma * (Symmetric(s, i - 1, length) + Symmetric(s, i + 1, length));
        }

        for (int i = startParity; i < length; i += 2)
        {
            s[i] -= Beta * (Symmetric(s, i - 1, length) + Symmetric(s, i + 1, length));
        }

        for (int i = 1 - startParity; i < length; i += 2)
        {
            s[i] -= Alpha * (Symmetric(s, i - 1, length) + Symmetric(s, i + 1, length));
        }

        for (int i = 0; i < length; i++)
        {
            data[offset + (i * stride)] = s[i];
        }
    }

    private static double Symmetric(double[] s, int index, int length)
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
