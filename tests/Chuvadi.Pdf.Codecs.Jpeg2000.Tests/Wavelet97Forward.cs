// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// Test-only forward 9/7 analysis (ITU-T T.800 Annex F), the inverse of the
// shipped IrreversibleWavelet97. Chuvadi only decodes JPEG 2000; this exists to
// round-trip the inverse transform. Forward 2D is rows-then-columns so the
// shipped columns-then-rows synthesis reverses it.

namespace Chuvadi.Pdf.Codecs.Jpeg2000.Tests;

internal static class Wavelet97Forward
{
    private const double Alpha = -1.586134342059924;
    private const double Beta = -0.052980118572961;
    private const double Gamma = 0.882911075530934;
    private const double Delta = 0.443506852043971;
    private const double ScaleK = 1.230174104914001;

    internal static void Forward2D(double[] data, int width, int height)
    {
        Forward2DRegion(data, width, width, height);
    }

    internal static void Forward2DRegion(double[] data, int rowStride, int regionWidth, int regionHeight)
    {
        for (int x = 0; x < regionWidth; x++)
        {
            Forward1D(data, x, rowStride, regionHeight);
        }

        for (int y = 0; y < regionHeight; y++)
        {
            Forward1D(data, y * rowStride, 1, regionWidth);
        }
    }

    internal static void Forward1D(double[] data, int offset, int stride, int length)
    {
        if (length == 1)
        {
            // A single even-canvas sample is not scaled (ITU-T T.800 §F.3.6); this
            // mirrors the inverse so the round-trip tests reconstruct exactly.
            return;
        }

        double[] s = new double[length];
        for (int i = 0; i < length; i++)
        {
            s[i] = data[offset + (i * stride)];
        }

        for (int i = 1; i < length; i += 2)
        {
            s[i] += Alpha * (Symmetric(s, i - 1, length) + Symmetric(s, i + 1, length));
        }

        for (int i = 0; i < length; i += 2)
        {
            s[i] += Beta * (Symmetric(s, i - 1, length) + Symmetric(s, i + 1, length));
        }

        for (int i = 1; i < length; i += 2)
        {
            s[i] += Gamma * (Symmetric(s, i - 1, length) + Symmetric(s, i + 1, length));
        }

        for (int i = 0; i < length; i += 2)
        {
            s[i] += Delta * (Symmetric(s, i - 1, length) + Symmetric(s, i + 1, length));
        }

        for (int i = 0; i < length; i += 2)
        {
            s[i] /= ScaleK;
        }

        for (int i = 1; i < length; i += 2)
        {
            s[i] *= ScaleK;
        }

        int lowCount = (length + 1) / 2;
        for (int k = 0; k < lowCount; k++)
        {
            data[offset + (k * stride)] = s[2 * k];
        }

        int highCount = length / 2;
        for (int k = 0; k < highCount; k++)
        {
            data[offset + ((lowCount + k) * stride)] = s[(2 * k) + 1];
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
