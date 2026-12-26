// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 6. Validates the shipped
//        inverse 9/7 wavelet by exact (to float tolerance) round-trips through
//        the independent test-only forward analysis, across lengths and 2D
//        sizes, including negative and fractional coefficients. The standard CDF
//        9/7 lifting coefficients are used; the scaling convention and its
//        coupling to dequantisation are confirmed against real codestreams at
//        the conformance checkpoint.

using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Codecs.Jpeg2000.Tests;

public sealed class IrreversibleWavelet97Tests
{
    private const double Tolerance = 1e-6;

    [Theory]
    [InlineData(1u, 1)]
    [InlineData(2u, 2)]
    [InlineData(3u, 3)]
    [InlineData(4u, 8)]
    [InlineData(5u, 9)]
    [InlineData(6u, 17)]
    [InlineData(7u, 64)]
    public void Inverse1D_RoundTrips(uint seed, int length)
    {
        double[] original = RandomSignal(seed, length);
        double[] data = (double[])original.Clone();
        Wavelet97Forward.Forward1D(data, 0, 1, length);
        IrreversibleWavelet97.Inverse1D(data, 0, 1, length);
        AssertClose(data, original);
    }

    [Theory]
    [InlineData(11u, 2, 2)]
    [InlineData(12u, 8, 8)]
    [InlineData(13u, 7, 5)]
    [InlineData(14u, 5, 7)]
    [InlineData(15u, 16, 16)]
    [InlineData(16u, 13, 9)]
    [InlineData(17u, 1, 10)]
    [InlineData(18u, 10, 1)]
    public void Inverse2DLevel_RoundTrips(uint seed, int width, int height)
    {
        double[] original = RandomSignal(seed, width * height);
        double[] data = (double[])original.Clone();
        Wavelet97Forward.Forward2D(data, width, height);
        IrreversibleWavelet97.Inverse2DLevel(data, width, height);
        AssertClose(data, original);
    }

    [Fact]
    public void Inverse1D_ConstantSignal_IsRecovered()
    {
        double[] original = { 5, 5, 5, 5, 5, 5, 5, 5 };
        double[] data = (double[])original.Clone();
        Wavelet97Forward.Forward1D(data, 0, 1, original.Length);
        IrreversibleWavelet97.Inverse1D(data, 0, 1, original.Length);
        AssertClose(data, original);
    }

    private static void AssertClose(double[] actual, double[] expected)
    {
        actual.Length.Should().Be(expected.Length);
        for (int i = 0; i < expected.Length; i++)
        {
            actual[i].Should().BeApproximately(expected[i], Tolerance, $"sample {i}");
        }
    }

    private static double[] RandomSignal(uint seed, int count)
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
