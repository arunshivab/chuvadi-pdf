// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// D-632 (F-3): the inflate output buffer's capacity growth used int doubling,
// which, once the capacity reached 2^30, overflowed to a negative value, then to
// 0, and spun forever on output past 1 GiB — a cancellation token could not stop
// it because the loop was inside the grow step. The growth is now computed in
// long, clamped to Array.MaxLength, and throws FilterException past it, so the
// decode always ends (it completes when the output fits a single array, or throws
// otherwise). DeflateInflater.ComputeGrownInflateCapacity is exercised directly
// here so the overflow boundary is pinned deterministically, in O(1) and without
// allocating gigabytes; the real end-to-end >1 GiB decode (which needs several
// GiB of RAM) is left to the integration corpus rather than the unit gate.

using System;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Filters.Tests;

public sealed class D532InflateCapacityTests
{
    [Fact]
    public void Grow_DoublesWhenRoomPermits()
    {
        DeflateInflater.ComputeGrownInflateCapacity(1000, 1001).Should().Be(2000);
    }

    [Fact]
    public void Grow_JumpsToRequiredWhenDoublingIsTooSmall()
    {
        DeflateInflater.ComputeGrownInflateCapacity(256, 1_000_000).Should().Be(1_000_000);
    }

    [Fact]
    public void Grow_PastTwoToThePowerThirty_DoesNotOverflow()
    {
        // The former int doubling looped forever here: 2^30 * 2 overflowed to a
        // negative value, then to 0. The result must be a valid positive capacity
        // that is at least the requested size and no larger than Array.MaxLength.
        const int oneGiB = 1 << 30;
        int result = DeflateInflater.ComputeGrownInflateCapacity(oneGiB, oneGiB + 1);
        result.Should().BeGreaterThan(0);
        result.Should().BeGreaterThanOrEqualTo(oneGiB + 1);
        result.Should().BeLessThanOrEqualTo(Array.MaxLength);
    }

    [Fact]
    public void Grow_AtTheCeiling_ClampsToArrayMaxLength()
    {
        DeflateInflater.ComputeGrownInflateCapacity(Array.MaxLength, Array.MaxLength)
            .Should().Be(Array.MaxLength);
    }

    [Fact]
    public void Grow_PastTheCeiling_ThrowsInsteadOfHanging()
    {
        Action act = () => DeflateInflater.ComputeGrownInflateCapacity(Array.MaxLength, (long)Array.MaxLength + 1);
        act.Should().Throw<FilterException>("output beyond a single array cannot be decoded and must not hang");
    }
}
