// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 5. Validates inverse DC
//        level shifting and range clamping (ITU-T T.800 §G.1).

using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Codecs.Jpeg2000.Tests;

public sealed class LevelShiftTests
{
    [Theory]
    [InlineData(0, 8, 128)]
    [InlineData(-128, 8, 0)]
    [InlineData(127, 8, 255)]
    [InlineData(-200, 8, 0)]
    [InlineData(200, 8, 255)]
    [InlineData(0, 1, 1)]
    [InlineData(0, 16, 32768)]
    public void InverseUnsigned_ShiftsAndClamps(int sample, int bitDepth, int expected)
    {
        LevelShift.InverseUnsigned(sample, bitDepth).Should().Be(expected);
    }

    [Theory]
    [InlineData(0, 8, 0)]
    [InlineData(-128, 8, -128)]
    [InlineData(127, 8, 127)]
    [InlineData(-200, 8, -128)]
    [InlineData(200, 8, 127)]
    public void ClampSigned_ClampsToRange(int sample, int bitDepth, int expected)
    {
        LevelShift.ClampSigned(sample, bitDepth).Should().Be(expected);
    }
}
