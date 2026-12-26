// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 3. Validates the shipped
//        Tier1Decoder by round-tripping code-blocks through the independent,
//        test-only Tier1TestEncoder: encode signed coefficients, decode, and
//        require an exact match, across sizes, orientations and densities
//        (sparse blocks exercise the cleanup run-length mode; dense ones exercise
//        magnitude refinement). This validates the scan order, three-pass logic
//        and state evolution; the context-index values and real-codestream
//        pixels are the cp8 conformance gate.

using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Codecs.Jpeg2000.Tests;

public sealed class Tier1RoundTripTests
{
    [Theory]
    [InlineData(1u, 4, 4, SubbandOrientation.LL)]
    [InlineData(2u, 8, 8, SubbandOrientation.HL)]
    [InlineData(3u, 16, 16, SubbandOrientation.LH)]
    [InlineData(4u, 16, 16, SubbandOrientation.HH)]
    [InlineData(5u, 32, 32, SubbandOrientation.LL)]
    [InlineData(6u, 7, 5, SubbandOrientation.HL)]
    [InlineData(7u, 5, 7, SubbandOrientation.LH)]
    [InlineData(8u, 3, 3, SubbandOrientation.HH)]
    [InlineData(9u, 13, 1, SubbandOrientation.LL)]
    [InlineData(10u, 1, 13, SubbandOrientation.HL)]
    [InlineData(11u, 1, 1, SubbandOrientation.LH)]
    [InlineData(12u, 10, 6, SubbandOrientation.HH)]
    public void ModerateBlocks_RoundTrip(uint seed, int width, int height, SubbandOrientation orientation)
    {
        // ~30% zeros, magnitudes up to 200 → several bit-planes, refinement, and
        // a mix of run-length and individual cleanup coding.
        int[] coeffs = RandomCoefficients(seed, width * height, maxMagnitude: 200, zeroPercent: 30);
        RoundTrip(coeffs, width, height, orientation);
    }

    [Theory]
    [InlineData(101u, 16, 16, SubbandOrientation.LL)]
    [InlineData(102u, 16, 16, SubbandOrientation.HL)]
    [InlineData(103u, 16, 16, SubbandOrientation.LH)]
    [InlineData(104u, 16, 16, SubbandOrientation.HH)]
    [InlineData(105u, 32, 24, SubbandOrientation.LL)]
    public void SparseBlocks_ExerciseRunLength_RoundTrip(uint seed, int width, int height, SubbandOrientation orientation)
    {
        // 92% zeros → long insignificant columns, driving the cleanup run-length
        // (aggregation) path heavily.
        int[] coeffs = RandomCoefficients(seed, width * height, maxMagnitude: 64, zeroPercent: 92);
        RoundTrip(coeffs, width, height, orientation);
    }

    [Theory]
    [InlineData(201u, 16, 16, SubbandOrientation.LL)]
    [InlineData(202u, 16, 16, SubbandOrientation.HH)]
    [InlineData(203u, 24, 20, SubbandOrientation.HL)]
    public void DenseHighMagnitude_ExerciseRefinement_RoundTrip(uint seed, int width, int height, SubbandOrientation orientation)
    {
        // No zeros, large magnitudes → many planes and many refinement passes per
        // coefficient (magnitude contexts 14/15/16).
        int[] coeffs = RandomCoefficients(seed, width * height, maxMagnitude: 1_000_000, zeroPercent: 0);
        RoundTrip(coeffs, width, height, orientation);
    }

    [Fact]
    public void AllZeroBlock_ProducesNoBitPlanes_AndDecodesToZero()
    {
        int[] coeffs = new int[8 * 8];
        byte[] coded = Tier1TestEncoder.Encode(coeffs, 8, 8, SubbandOrientation.LL, out int numBitPlanes);
        numBitPlanes.Should().Be(0);
        coded.Should().BeEmpty();

        int[] decoded = Tier1Decoder.Decode(coded, 0, coded.Length, 8, 8, numBitPlanes, SubbandOrientation.LL);
        decoded.Should().OnlyContain(v => v == 0);
    }

    [Fact]
    public void SingleSignificantCoefficient_RoundTrips()
    {
        int[] coeffs = new int[8 * 8];
        coeffs[(3 * 8) + 5] = -37;
        RoundTrip(coeffs, 8, 8, SubbandOrientation.HL);
    }

    [Fact]
    public void NegativeAndPositiveNeighbours_SignContexts_RoundTrip()
    {
        // A small hand-built block with adjacent opposite signs exercises the
        // sign-coding contexts and the sign-prediction bit.
        int[] coeffs =
        {
            5, -5, 5, -5,
            -5, 5, -5, 5,
            5, -5, 5, -5,
            -5, 5, -5, 5,
        };
        RoundTrip(coeffs, 4, 4, SubbandOrientation.HH);
    }

    [Fact]
    public void PartialBottomStripe_RoundTrips()
    {
        // Height 6 → one full 4-row stripe and one 2-row stripe (run-length only
        // applies to the full stripe).
        int[] coeffs = RandomCoefficients(777u, 10 * 6, maxMagnitude: 90, zeroPercent: 50);
        RoundTrip(coeffs, 10, 6, SubbandOrientation.LH);
    }

    private static void RoundTrip(int[] coeffs, int width, int height, SubbandOrientation orientation)
    {
        byte[] coded = Tier1TestEncoder.Encode(coeffs, width, height, orientation, out int numBitPlanes);
        int[] decoded = Tier1Decoder.Decode(coded, 0, coded.Length, width, height, numBitPlanes, orientation);
        decoded.Should().Equal(coeffs);
    }

    private static int[] RandomCoefficients(uint seed, int count, int maxMagnitude, int zeroPercent)
    {
        int[] coeffs = new int[count];
        uint state = seed;
        for (int i = 0; i < count; i++)
        {
            state = (state * 1664525u) + 1013904223u;
            int roll = (int)((state >> 8) % 100);
            if (roll < zeroPercent)
            {
                coeffs[i] = 0;
                continue;
            }

            state = (state * 1664525u) + 1013904223u;
            int magnitude = (int)((state >> 8) % (uint)maxMagnitude) + 1;
            state = (state * 1664525u) + 1013904223u;
            bool negative = ((state >> 16) & 1) == 1;
            coeffs[i] = negative ? -magnitude : magnitude;
        }

        return coeffs;
    }
}
