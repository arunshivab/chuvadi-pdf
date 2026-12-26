// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// Deterministic, corpus-independent tests for COC (ITU-T T.800 §A.6.2) and QCC
// (§A.6.5) per-component override parsing. Builds a header-only codestream
// (SOC/SIZ/COD/QCD/COC/QCC/EOC) by hand so these run in CI without the
// TEST-ONLY conformance corpus.

using System.Collections.Generic;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Codecs.Jpeg2000.Tests;

public sealed class Jpeg2000CocQccTests
{
    [Fact]
    public void Parse_ReadsPerComponentCocOverrides()
    {
        Jpeg2000Codestream cs = Jpeg2000CodestreamParser.Parse(BuildHeader());

        cs.Size.Components.Count.Should().Be(3);
        cs.DefaultCodingStyle.DecompositionLevels.Should().Be(5);

        cs.ComponentCodingStyles.Count.Should().Be(3);
        cs.ComponentCodingStyles[0].Should().BeNull("component 0 has no COC");
        cs.ComponentCodingStyles[1].Should().BeNull("component 1 has no COC");

        CodingStyleParameters? coc2 = cs.ComponentCodingStyles[2];
        coc2.Should().NotBeNull("component 2 carries a COC override");
        coc2!.DecompositionLevels.Should().Be(3);
        coc2.CodeBlockWidthExp.Should().Be(3);
        coc2.CodeBlockHeightExp.Should().Be(3);
        coc2.Transform.Should().Be(WaveletTransform.Reversible53);
    }

    [Fact]
    public void Parse_ReadsPerComponentQccOverrides()
    {
        Jpeg2000Codestream cs = Jpeg2000CodestreamParser.Parse(BuildHeader());

        cs.ComponentQuantizations.Count.Should().Be(3);
        cs.ComponentQuantizations[0].Should().BeNull("component 0 has no QCC");
        cs.ComponentQuantizations[2].Should().BeNull("component 2 has no QCC");

        QuantizationParameters? qcc1 = cs.ComponentQuantizations[1];
        qcc1.Should().NotBeNull("component 1 carries a QCC override");
        qcc1!.Style.Should().Be(QuantizationStyle.None);
        qcc1.StepSizes.Count.Should().Be(10, "1 + 3 x 3 subbands for a 3-level component");
    }

    private static byte[] BuildHeader()
    {
        List<byte> bytes = new List<byte>();

        // SOC.
        AddMarker(bytes, 0xFF4F);

        // SIZ: 64x64, single tile, three 8-bit unsigned components, no sub-sampling.
        List<byte> siz = new List<byte>();
        AddUInt16(siz, 0);        // Rsiz
        AddUInt32(siz, 64);       // Xsiz
        AddUInt32(siz, 64);       // Ysiz
        AddUInt32(siz, 0);        // XOsiz
        AddUInt32(siz, 0);        // YOsiz
        AddUInt32(siz, 64);       // XTsiz
        AddUInt32(siz, 64);       // YTsiz
        AddUInt32(siz, 0);        // XTOsiz
        AddUInt32(siz, 0);        // YTOsiz
        AddUInt16(siz, 3);        // Csiz
        for (int c = 0; c < 3; c++)
        {
            siz.Add(7);           // Ssiz: 8-bit unsigned
            siz.Add(1);           // XRsiz
            siz.Add(1);           // YRsiz
        }

        AddSegment(bytes, 0xFF51, siz);

        // COD: LRCP, 1 layer, no MCT, 5 levels, 64x64 code-blocks, reversible 5/3.
        List<byte> cod = new List<byte> { 0x00, 0x00, 0x00, 0x01, 0x00, 0x05, 0x04, 0x04, 0x00, 0x01 };
        AddSegment(bytes, 0xFF52, cod);

        // QCD: no quantisation (reversible); 1 + 3x5 = 16 subband exponents.
        List<byte> qcd = new List<byte> { 0x20 };
        for (int i = 0; i < 16; i++)
        {
            qcd.Add(0x50);
        }

        AddSegment(bytes, 0xFF5C, qcd);

        // COC on component 2: 3 levels, 32x32 code-blocks, reversible.
        List<byte> coc = new List<byte> { 0x02, 0x00, 0x03, 0x03, 0x03, 0x00, 0x01 };
        AddSegment(bytes, 0xFF53, coc);

        // QCC on component 1: no quantisation; 1 + 3x3 = 10 subband exponents.
        List<byte> qcc = new List<byte> { 0x01, 0x20 };
        for (int i = 0; i < 10; i++)
        {
            qcc.Add(0x50);
        }

        AddSegment(bytes, 0xFF5D, qcc);

        // EOC.
        AddMarker(bytes, 0xFFD9);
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
