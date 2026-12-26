// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 8. Validates precinct and
//        code-block partition sizing and the subband split against hand-computed
//        values (ITU-T T.800 §B.5–B.7). Spec-exactness of the partition against
//        real streams is confirmed at the conformance checkpoint.

using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Codecs.Jpeg2000.Tests;

public sealed class PartitionGeometryTests
{
    [Theory]
    [InlineData(8, 15, 1)]
    [InlineData(32, 4, 2)]
    [InlineData(64, 4, 4)]
    [InlineData(17, 4, 2)]
    [InlineData(10, 3, 2)]
    [InlineData(0, 4, 0)]
    public void PrecinctCount_IsCeilDivision(int resolutionSize, int precinctExp, int expected)
    {
        PartitionGeometry.PrecinctCount(resolutionSize, precinctExp).Should().Be(expected);
    }

    [Theory]
    [InlineData(4, 15, 0, 4)]
    [InlineData(4, 15, 2, 4)]
    [InlineData(4, 4, 0, 4)]
    [InlineData(4, 4, 2, 3)]
    [InlineData(6, 4, 1, 3)]
    public void EffectiveCodeBlockExp_CappedByPrecinct(int codeBlockExp, int precinctExp, int resolution, int expected)
    {
        PartitionGeometry.EffectiveCodeBlockExp(codeBlockExp, precinctExp, resolution).Should().Be(expected);
    }

    [Theory]
    [InlineData(32, 4, 2)]
    [InlineData(64, 4, 4)]
    [InlineData(16, 4, 1)]
    [InlineData(33, 4, 3)]
    [InlineData(0, 4, 0)]
    public void CodeBlockCount_IsCeilDivision(int bandSize, int codeBlockExp, int expected)
    {
        PartitionGeometry.CodeBlockCount(bandSize, codeBlockExp).Should().Be(expected);
    }

    [Theory]
    [InlineData(8, 2, 1, 2, 2)] // full=8, NL=2, res1: low=res0=2, high=res1-res0=4-2=2
    [InlineData(8, 2, 2, 4, 4)] // res2: low=res1=4, high=8-4=4
    [InlineData(7, 2, 2, 4, 3)] // res2: low=res1=ceil(7/2)=4, high=7-4=3
    public void SubbandSplit_MatchesResolutionDifference(int fullSize, int numLevels, int resolution, int expectedLow, int expectedHigh)
    {
        WaveletGeometry.SubbandLow(fullSize, numLevels, resolution).Should().Be(expectedLow);
        WaveletGeometry.SubbandHigh(fullSize, numLevels, resolution).Should().Be(expectedHigh);
    }
}
