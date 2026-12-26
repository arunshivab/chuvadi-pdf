// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// Deterministic, corpus-independent tests for custom precinct parsing (ITU-T
// T.800 §A.6.1, Scod bit 0) and the precinct partition count. Builds a
// header-only codestream by hand so these run in CI without the conformance
// corpus; the full multi-precinct decode is exercised by the p0_04 conformance
// test.

using System.Collections.Generic;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Codecs.Jpeg2000.Tests;

public sealed class Jpeg2000PrecinctTests
{
    [Fact]
    public void Parse_ReadsCustomPrecinctSizes()
    {
        Jpeg2000Codestream cs = Jpeg2000CodestreamParser.Parse(BuildHeaderWithPrecincts());

        cs.DefaultCodingStyle.HasCustomPrecincts.Should().BeTrue();
        cs.DefaultCodingStyle.DecompositionLevels.Should().Be(2);

        // Three precinct bytes (one per resolution): 64x64, 128x128, 128x128.
        // Low nibble = width exp, high nibble = height exp.
        cs.DefaultCodingStyle.PrecinctSizes.Should().HaveCount(3);
        (cs.DefaultCodingStyle.PrecinctSizes[0] & 0x0F).Should().Be(6);
        (cs.DefaultCodingStyle.PrecinctSizes[1] & 0x0F).Should().Be(7);
    }

    [Fact]
    public void PrecinctCount_PartitionsHighestResolutionIntoAGrid()
    {
        Jpeg2000Codestream cs = Jpeg2000CodestreamParser.Parse(BuildHeaderWithPrecincts());

        // Image 300x300, 2 decomposition levels -> highest resolution is the full
        // 300x300. With a 128-wide precinct (exp 7 at res 2) that is ceil(300/128)
        // = 3 precincts across, i.e. genuinely more than one precinct.
        int topPrecinctExpX = cs.DefaultCodingStyle.PrecinctSizes[2] & 0x0F;
        PartitionGeometry.PrecinctCount(300, topPrecinctExpX).Should().Be(3);
        PartitionGeometry.PrecinctCount(300, topPrecinctExpX).Should().BeGreaterThan(1);
    }

    private static byte[] BuildHeaderWithPrecincts()
    {
        List<byte> bytes = new List<byte>();
        AddMarker(bytes, 0xFF4F); // SOC

        // SIZ: 300x300, single tile, one 8-bit component.
        List<byte> siz = new List<byte>();
        AddUInt16(siz, 0);
        AddUInt32(siz, 300);
        AddUInt32(siz, 300);
        AddUInt32(siz, 0);
        AddUInt32(siz, 0);
        AddUInt32(siz, 300);
        AddUInt32(siz, 300);
        AddUInt32(siz, 0);
        AddUInt32(siz, 0);
        AddUInt16(siz, 1);
        siz.Add(7);
        siz.Add(1);
        siz.Add(1);
        AddSegment(bytes, 0xFF51, siz);

        // COD: Scod bit 0 set (custom precincts), LRCP, 1 layer, no MCT, 2 levels,
        // 64x64 code-blocks, reversible, then three precinct bytes.
        List<byte> cod = new List<byte> { 0x01, 0x00, 0x00, 0x01, 0x00, 0x02, 0x04, 0x04, 0x00, 0x01, 0x66, 0x77, 0x77 };
        AddSegment(bytes, 0xFF52, cod);

        // QCD: no quantisation; 1 + 3x2 = 7 subband exponents.
        List<byte> qcd = new List<byte> { 0x20 };
        for (int i = 0; i < 7; i++)
        {
            qcd.Add(0x48);
        }

        AddSegment(bytes, 0xFF5C, qcd);

        AddMarker(bytes, 0xFFD9); // EOC
        return bytes.ToArray();
    }

    private static void AddMarker(List<byte> target, int marker)
    {
        target.Add((byte)(marker >> 8));
        target.Add((byte)(marker & 0xFF));
    }

    private static void AddSegment(List<byte> target, int marker, List<byte> body)
    {
        AddMarker(target, marker);
        AddUInt16(target, body.Count + 2);
        target.AddRange(body);
    }

    private static void AddUInt16(List<byte> target, int value)
    {
        target.Add((byte)(value >> 8));
        target.Add((byte)(value & 0xFF));
    }

    private static void AddUInt32(List<byte> target, long value)
    {
        target.Add((byte)((value >> 24) & 0xFF));
        target.Add((byte)((value >> 16) & 0xFF));
        target.Add((byte)((value >> 8) & 0xFF));
        target.Add((byte)(value & 0xFF));
    }
}
