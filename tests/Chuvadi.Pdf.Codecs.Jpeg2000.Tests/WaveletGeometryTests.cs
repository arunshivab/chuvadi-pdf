// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 7. Validates resolution
//        sizing (ITU-T T.800 §B.5) against hand-computed values.

using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Codecs.Jpeg2000.Tests;

public sealed class WaveletGeometryTests
{
    [Theory]
    [InlineData(8, 2, 0, 2)]
    [InlineData(8, 2, 1, 4)]
    [InlineData(8, 2, 2, 8)]
    [InlineData(7, 2, 0, 2)]
    [InlineData(7, 2, 1, 4)]
    [InlineData(7, 2, 2, 7)]
    [InlineData(10, 3, 0, 2)]
    [InlineData(10, 3, 1, 3)]
    [InlineData(10, 3, 2, 5)]
    [InlineData(10, 3, 3, 10)]
    [InlineData(1, 0, 0, 1)]
    [InlineData(1, 3, 0, 1)]
    [InlineData(1, 3, 3, 1)]
    public void ResolutionSize_MatchesCeilFormula(int fullSize, int numLevels, int resolution, int expected)
    {
        WaveletGeometry.ResolutionSize(fullSize, numLevels, resolution).Should().Be(expected);
    }
}
