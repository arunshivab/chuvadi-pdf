// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.37.0 — D-453 / #70. Unit tests for the shared reading-orientation
//        helper that orders text by the direction it advances in page space.

using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Primitives.Tests;

public sealed class TextReadingOrientationTests
{
    private static readonly (double, double, double)[] NoSamples = System.Array.Empty<(double, double, double)>();

    [Fact]
    public void NoSamples_IsStandard()
    {
        TextReadingOrientation o = TextReadingOrientation.FromAdvances(NoSamples);

        o.IsStandard.Should().BeTrue();
        o.WritingDirection.Should().Be((1.0, 0.0));
    }

    [Fact]
    public void Standard_KeysEqualRawCoordinates()
    {
        // For +x text the along key is X and the line key is −Y, so ordering is
        // identical to the historical raw X / descending-Y sort.
        TextReadingOrientation o = TextReadingOrientation.Standard;

        o.IsStandard.Should().BeTrue();
        o.AlongKey(30.0, 700.0).Should().Be(30.0);
        o.LineKey(30.0, 700.0).Should().Be(-700.0);
    }

    [Theory]
    [InlineData(5.0, 0.2, 1.0, 0.0)]     // mostly +x -> +x
    [InlineData(-5.0, 0.3, -1.0, 0.0)]   // mostly -x -> -x (reversed layout)
    [InlineData(0.1, 7.0, 0.0, 1.0)]     // mostly +y -> +y
    [InlineData(-0.2, -7.0, 0.0, -1.0)]  // mostly -y -> -y
    public void SnapsToNearestCardinal(double dx, double dy, double ux, double uy)
    {
        (double, double, double)[] samples = { (dx, dy, 3.0) };

        TextReadingOrientation o = TextReadingOrientation.FromAdvances(samples);

        o.WritingDirection.Should().Be((ux, uy));
    }

    [Fact]
    public void ReversedX_PutsLargerXEarlierWithinLine()
    {
        (double, double, double)[] samples = { (-10.0, 0.0, 5.0) };
        TextReadingOrientation o = TextReadingOrientation.FromAdvances(samples);

        o.IsStandard.Should().BeFalse();
        // Along the −x writing direction, a larger X reads earlier: its along key
        // is smaller, so an ascending sort puts it first.
        o.AlongKey(500.0, 100.0).Should().BeLessThan(o.AlongKey(300.0, 100.0));
        // Lines stack the other way: a smaller Y is an earlier line.
        o.LineKey(0.0, 60.0).Should().BeLessThan(o.LineKey(0.0, 100.0));
    }

    [Fact]
    public void DegenerateAndZeroWeightSamples_AreIgnored()
    {
        (double, double, double)[] samples =
        {
            (0.0, 0.0, 10.0),   // degenerate (no direction)
            (3.0, 0.0, 0.0),    // zero weight
            (-4.0, 0.0, 2.0),   // the only usable sample
        };

        TextReadingOrientation.FromAdvances(samples).WritingDirection.Should().Be((-1.0, 0.0));
    }
}
