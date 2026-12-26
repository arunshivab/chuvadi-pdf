// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 7. Validates the
//        multi-level inverse DWT driver (geometry + per-level synthesis) by
//        forward-transforming a known image through N decomposition levels and
//        recovering it: exactly for the reversible 5/3 path (including a full
//        RCT + 5/3 lossless mini-image), and within tolerance for 9/7. This
//        proves the resolution pyramid is assembled and reconstructed correctly
//        end to end, independent of the entropy layer.

using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Codecs.Jpeg2000.Tests;

public sealed class MultiLevelWaveletTests
{
    [Theory]
    [InlineData(1u, 8, 8, 2)]
    [InlineData(2u, 8, 8, 3)]
    [InlineData(3u, 16, 16, 4)]
    [InlineData(4u, 12, 10, 3)]
    [InlineData(5u, 7, 5, 2)]
    [InlineData(6u, 5, 7, 3)]
    [InlineData(7u, 32, 32, 5)]
    [InlineData(8u, 6, 6, 1)]
    [InlineData(9u, 1, 1, 0)]
    public void Reversible_MultiLevel_RoundTripsExactly(uint seed, int width, int height, int levels)
    {
        int[] original = RandomInts(seed, width * height, 1000);
        int[] data = (int[])original.Clone();
        ForwardMultiLevel53(data, width, height, levels);
        InverseWaveletTransform.ReversibleMultiLevel(data, width, height, levels);
        data.Should().Equal(original);
    }

    [Theory]
    [InlineData(11u, 8, 8, 2)]
    [InlineData(12u, 16, 16, 4)]
    [InlineData(13u, 12, 10, 3)]
    [InlineData(14u, 5, 7, 2)]
    public void Irreversible_MultiLevel_RoundTripsWithinTolerance(uint seed, int width, int height, int levels)
    {
        double[] original = RandomDoubles(seed, width * height);
        double[] data = (double[])original.Clone();
        ForwardMultiLevel97(data, width, height, levels);
        InverseWaveletTransform.IrreversibleMultiLevel(data, width, height, levels);
        for (int i = 0; i < original.Length; i++)
        {
            data[i].Should().BeApproximately(original[i], 1e-6, $"sample {i}");
        }
    }

    [Fact]
    public void Rct_Plus_Reversible_MultiLevel_LosslessMiniImage()
    {
        // A full lossless colour path on a 16x16 3-component image:
        // forward RCT, forward 5/3 (3 levels) per plane, then the shipped inverse
        // 5/3 per plane and inverse RCT must reproduce the RGB exactly.
        const int width = 16;
        const int height = 16;
        const int levels = 3;
        const int count = width * height;
        int[] r = RandomInts(1234u, count, 256, 0);
        int[] g = RandomInts(5678u, count, 256, 0);
        int[] b = RandomInts(9012u, count, 256, 0);

        int[] y = new int[count];
        int[] cb = new int[count];
        int[] cr = new int[count];
        for (int i = 0; i < count; i++)
        {
            y[i] = (r[i] + (2 * g[i]) + b[i]) >> 2;
            cb[i] = b[i] - g[i];
            cr[i] = r[i] - g[i];
        }

        ForwardMultiLevel53(y, width, height, levels);
        ForwardMultiLevel53(cb, width, height, levels);
        ForwardMultiLevel53(cr, width, height, levels);

        InverseWaveletTransform.ReversibleMultiLevel(y, width, height, levels);
        InverseWaveletTransform.ReversibleMultiLevel(cb, width, height, levels);
        InverseWaveletTransform.ReversibleMultiLevel(cr, width, height, levels);

        ReversibleColorTransform.Inverse(y, cb, cr);

        y.Should().Equal(r);
        cb.Should().Equal(g);
        cr.Should().Equal(b);
    }

    private static void ForwardMultiLevel53(int[] data, int width, int height, int levels)
    {
        for (int r = levels; r >= 1; r--)
        {
            int rw = WaveletGeometry.ResolutionSize(width, levels, r);
            int rh = WaveletGeometry.ResolutionSize(height, levels, r);
            Wavelet53Forward.Forward2DRegion(data, width, rw, rh);
        }
    }

    private static void ForwardMultiLevel97(double[] data, int width, int height, int levels)
    {
        for (int r = levels; r >= 1; r--)
        {
            int rw = WaveletGeometry.ResolutionSize(width, levels, r);
            int rh = WaveletGeometry.ResolutionSize(height, levels, r);
            Wavelet97Forward.Forward2DRegion(data, width, rw, rh);
        }
    }

    private static int[] RandomInts(uint seed, int count, int range, int offset = -1)
    {
        int[] values = new int[count];
        uint state = seed;
        int bias = offset >= 0 ? offset : -range / 2;
        for (int i = 0; i < count; i++)
        {
            state = (state * 1664525u) + 1013904223u;
            values[i] = (int)((state >> 8) % (uint)range) + bias;
        }

        return values;
    }

    private static double[] RandomDoubles(uint seed, int count)
    {
        double[] values = new double[count];
        uint state = seed;
        for (int i = 0; i < count; i++)
        {
            state = (state * 1664525u) + 1013904223u;
            values[i] = (((state >> 8) % 20000u) / 10.0) - 1000.0;
        }

        return values;
    }
}
