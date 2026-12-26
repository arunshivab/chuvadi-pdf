// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 8. Validates the LRCP
//        progression-order packet enumeration against hand-enumerated sequences
//        (ITU-T T.800 §B.12.1).

using System.Collections.Generic;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Codecs.Jpeg2000.Tests;

public sealed class PacketIteratorTests
{
    private static readonly int[] OnePrecinctEachOfTwo = { 1, 1 };
    private static readonly int[] PrecinctsOneThenTwo = { 1, 2 };

    [Fact]
    public void Lrcp_TwoLayers_OneComponent_TwoResolutions_IsLayerOutermost()
    {
        IReadOnlyList<PacketIndex> packets = PacketIterator.EnumerateLrcp(2, 1, 2, OnePrecinctEachOfTwo);

        packets.Should().HaveCount(4);
        Describe(packets[0]).Should().Be("L0 R0 C0 P0");
        Describe(packets[1]).Should().Be("L0 R1 C0 P0");
        Describe(packets[2]).Should().Be("L1 R0 C0 P0");
        Describe(packets[3]).Should().Be("L1 R1 C0 P0");
    }

    [Fact]
    public void Lrcp_MultipleComponentsAndPrecincts_NestInComponentThenPrecinct()
    {
        IReadOnlyList<PacketIndex> packets = PacketIterator.EnumerateLrcp(1, 2, 2, PrecinctsOneThenTwo);

        // layer0: R0 (1 precinct) × 2 comps = 2; R1 (2 precincts) × 2 comps = 4; total 6.
        packets.Should().HaveCount(6);
        Describe(packets[0]).Should().Be("L0 R0 C0 P0");
        Describe(packets[1]).Should().Be("L0 R0 C1 P0");
        Describe(packets[2]).Should().Be("L0 R1 C0 P0");
        Describe(packets[3]).Should().Be("L0 R1 C0 P1");
        Describe(packets[4]).Should().Be("L0 R1 C1 P0");
        Describe(packets[5]).Should().Be("L0 R1 C1 P1");
    }

    private static string Describe(PacketIndex p) => $"L{p.Layer} R{p.Resolution} C{p.Component} P{p.Precinct}";
}
