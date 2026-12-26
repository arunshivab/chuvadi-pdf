// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// Test-only forward 5/3 analysis (ITU-T T.800 Annex F), the inverse of the
// shipped ReversibleWavelet53. Chuvadi only decodes JPEG 2000; this exists to
// round-trip the inverse transform. Forward 2D is rows-then-columns so the
// shipped columns-then-rows synthesis reverses it exactly.

namespace Chuvadi.Pdf.Codecs.Jpeg2000.Tests;

internal static class Wavelet53Forward
{
    internal static void Forward2D(int[] data, int width, int height)
    {
        Forward2DRegion(data, width, width, height);
    }

    internal static void Forward2DRegion(int[] data, int rowStride, int regionWidth, int regionHeight)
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

    internal static void Forward1D(int[] data, int offset, int stride, int length)
    {
        if (length == 1)
        {
            return;
        }

        int[] s = new int[length];
        for (int i = 0; i < length; i++)
        {
            s[i] = data[offset + (i * stride)];
        }

        // Predict the odd (high-pass) samples from their even neighbours.
        for (int i = 1; i < length; i += 2)
        {
            s[i] -= (Symmetric(s, i - 1, length) + Symmetric(s, i + 1, length)) >> 1;
        }

        // Update the even (low-pass) samples from the new odd samples.
        for (int i = 0; i < length; i += 2)
        {
            s[i] += (Symmetric(s, i - 1, length) + Symmetric(s, i + 1, length) + 2) >> 2;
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
