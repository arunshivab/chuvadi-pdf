// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 5. Validates the shipped
//        inverse reversible 5/3 wavelet against hand-computed spec values and by
//        exact round-trips through the independent test-only forward analysis,
//        across signal lengths and 2D sizes. (The subband layout and 2D pass
//        order as consumed from real codestreams are confirmed end to end at the
//        integration/conformance checkpoints.)

using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Codecs.Jpeg2000.Tests;

public sealed class ReversibleWavelet53Tests
{
    private static readonly int[] SpecInput = { 10, 20, 30, 40 };

    [Fact]
    public void Forward1D_MatchesHandComputedSpecValues()
    {
        // From the T.800 Annex F 5/3 lifting equations on [10,20,30,40]:
        // predict: d0 = 20-floor((10+30)/2)=0, d1 = 40-floor((30+30)/2)=10
        // update:  s0 = 10+floor((d(-1)+d0+2)/4)=10, s1 = 30+floor((d0+d1+2)/4)=33
        // deinterleaved (low||high) = [10, 33, 0, 10].
        int[] data = (int[])SpecInput.Clone();
        Wavelet53Forward.Forward1D(data, 0, 1, data.Length);
        data.Should().Equal(10, 33, 0, 10);
    }

    [Fact]
    public void Inverse1D_FromSpecSubbands_ReconstructsInput()
    {
        int[] data = { 10, 33, 0, 10 };
        ReversibleWavelet53.Inverse1D(data, 0, 1, data.Length);
        data.Should().Equal(SpecInput);
    }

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
        int[] original = RandomSignal(seed, length, 4000);
        int[] data = (int[])original.Clone();
        Wavelet53Forward.Forward1D(data, 0, 1, length);
        ReversibleWavelet53.Inverse1D(data, 0, 1, length);
        data.Should().Equal(original);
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
        int[] original = RandomSignal(seed, width * height, 2000);
        int[] data = (int[])original.Clone();
        Wavelet53Forward.Forward2D(data, width, height);
        ReversibleWavelet53.Inverse2DLevel(data, width, height);
        data.Should().Equal(original);
    }

    [Fact]
    public void Inverse1D_HandlesNegativeSamples_RoundTrip()
    {
        int[] original = { -500, 300, -200, 150, -75, 60, -10, 5, -1 };
        int[] data = (int[])original.Clone();
        Wavelet53Forward.Forward1D(data, 0, 1, original.Length);
        ReversibleWavelet53.Inverse1D(data, 0, 1, original.Length);
        data.Should().Equal(original);
    }

    private static int[] RandomSignal(uint seed, int count, int range)
    {
        int[] values = new int[count];
        uint state = seed;
        for (int i = 0; i < count; i++)
        {
            state = (state * 1664525u) + 1013904223u;
            values[i] = (int)((state >> 8) % (uint)(2 * range)) - range;
        }

        return values;
    }
}
