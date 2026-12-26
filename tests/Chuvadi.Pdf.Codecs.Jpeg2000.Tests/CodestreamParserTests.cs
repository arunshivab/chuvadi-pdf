// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 1. The codestream/JP2
//        header parser reads SIZ/COD/QCD and the tile-part index, and rejects
//        malformed or bomb-sized headers (caps on by default).

using System.Collections.Generic;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Codecs.Jpeg2000.Tests;

public sealed class CodestreamParserTests
{
    [Fact]
    public void Parse_MinimalCodestream_ReadsSizCodQcdAndTilePart()
    {
        byte[] cs = new CodestreamBuilder().Build();

        Jpeg2000Codestream result = Jpeg2000CodestreamParser.Parse(cs);

        result.FromJp2.Should().BeFalse();
        result.Size.ImageWidth.Should().Be(256);
        result.Size.ImageHeight.Should().Be(256);
        result.Size.Components.Should().HaveCount(3);
        result.Size.Components[0].BitDepth.Should().Be(8);
        result.Size.Components[0].Signed.Should().BeFalse();
        result.Size.TileColumns.Should().Be(1);
        result.Size.TileRows.Should().Be(1);
        result.DefaultCodingStyle.Progression.Should().Be(ProgressionOrder.Lrcp);
        result.DefaultCodingStyle.Transform.Should().Be(WaveletTransform.Reversible53);
        result.DefaultCodingStyle.DecompositionLevels.Should().Be(5);
        result.DefaultQuantization.Style.Should().Be(QuantizationStyle.None);
        result.TileParts.Should().HaveCount(1);
        result.TileParts[0].TileIndex.Should().Be(0);
        result.TileParts[0].DataLength.Should().BeGreaterThan(0);
    }

    [Fact]
    public void Parse_Jp2Wrapped_ExtractsCodestreamAndFlagsJp2()
    {
        byte[] cs = new CodestreamBuilder().Build();
        byte[] jp2 = CodestreamBuilder.WrapJp2(cs);

        Jpeg2000Codestream result = Jpeg2000CodestreamParser.Parse(jp2);

        result.FromJp2.Should().BeTrue();
        result.Size.ImageWidth.Should().Be(256);
        result.Size.Components.Should().HaveCount(3);
    }

    [Fact]
    public void Parse_NoSocMarker_Throws()
    {
        byte[] notJ2k = new byte[] { 0x00, 0x01, 0x02, 0x03 };
        System.Action act = () => Jpeg2000CodestreamParser.Parse(notJ2k);
        act.Should().Throw<Jpeg2000Exception>();
    }

    [Fact]
    public void Parse_ImageTooLarge_Throws()
    {
        byte[] cs = new CodestreamBuilder { Width = 100_000, Height = 100_000 }.Build();
        System.Action act = () => Jpeg2000CodestreamParser.Parse(cs);
        act.Should().Throw<Jpeg2000Exception>().WithMessage("*exceeds*");
    }

    [Fact]
    public void Parse_TooManyComponents_Throws()
    {
        // Claim 20000 components (> default 16384); the count is rejected before
        // the per-component bytes are read, so none need be present.
        byte[] cs = new CodestreamBuilder { ComponentCount = 20_000, EmitComponentBytes = false }.Build();
        System.Action act = () => Jpeg2000CodestreamParser.Parse(cs);
        act.Should().Throw<Jpeg2000Exception>().WithMessage("*components*");
    }

    [Fact]
    public void Parse_SampleBomb_Throws()
    {
        // 65000x65000x3 samples: dimensions within the per-axis cap but the
        // sample product blows the MaxImageSamples bound.
        byte[] cs = new CodestreamBuilder { Width = 65_000, Height = 65_000 }.Build();
        System.Action act = () => Jpeg2000CodestreamParser.Parse(cs);
        act.Should().Throw<Jpeg2000Exception>().WithMessage("*exceeds*");
    }

    [Fact]
    public void Parse_TileBomb_Throws_UnderTightTileLimit()
    {
        // 1000x1000 with 1x1 tiles = 1,000,000 tiles; samples (1e6) are fine, so
        // only a tight MaxTiles trips. Isolates the tile-count guard.
        byte[] cs = new CodestreamBuilder { Width = 1000, Height = 1000, TileWidth = 1, TileHeight = 1 }.Build();
        Jpeg2000Limits tight = new Jpeg2000Limits { MaxTiles = 1000 };
        System.Action act = () => Jpeg2000CodestreamParser.Parse(cs, tight);
        act.Should().Throw<Jpeg2000Exception>().WithMessage("*tiles*");
    }

    [Fact]
    public void Parse_Truncated_Throws()
    {
        byte[] cs = new CodestreamBuilder().Build();
        byte[] half = new byte[cs.Length / 2];
        System.Array.Copy(cs, half, half.Length);
        System.Action act = () => Jpeg2000CodestreamParser.Parse(half);
        act.Should().Throw<Jpeg2000Exception>();
    }

    // A minimal, valid JPEG 2000 Part-1 codestream builder for the tests:
    // SOC, SIZ, COD, QCD, one SOT/SOD tile-part with a little data, EOC.
    private sealed class CodestreamBuilder
    {
        public long Width { get; init; } = 256;

        public long Height { get; init; } = 256;

        public long TileWidth { get; init; } = 256;

        public long TileHeight { get; init; } = 256;

        public int ComponentCount { get; init; } = 3;

        public int DecompositionLevels { get; init; } = 5;

        public bool EmitComponentBytes { get; init; } = true;

        public byte[] Build()
        {
            List<byte> b = new List<byte>();
            U16(b, MarkerCode.Soc);

            // SIZ
            U16(b, MarkerCode.Siz);
            int componentsWritten = EmitComponentBytes ? ComponentCount : 0;
            U16(b, 38 + (3 * componentsWritten)); // Lsiz
            U16(b, 0);                              // Rsiz
            U32(b, Width);                          // Xsiz
            U32(b, Height);                         // Ysiz
            U32(b, 0);                              // XOsiz
            U32(b, 0);                              // YOsiz
            U32(b, TileWidth);                      // XTsiz
            U32(b, TileHeight);                     // YTsiz
            U32(b, 0);                              // XTOsiz
            U32(b, 0);                              // YTOsiz
            U16(b, ComponentCount);                 // Csiz
            for (int c = 0; c < componentsWritten; c++)
            {
                b.Add(7);   // Ssiz: 8-bit unsigned (bitdepth-1 = 7)
                b.Add(1);   // XRsiz
                b.Add(1);   // YRsiz
            }

            // COD
            U16(b, MarkerCode.Cod);
            U16(b, 12);                 // Lcod
            b.Add(0);                   // Scod (no custom precincts)
            b.Add(0);                   // progression = LRCP
            U16(b, 1);                  // layers
            b.Add(0);                   // MCT
            b.Add((byte)DecompositionLevels);
            b.Add(4);                   // code-block width exp (2^(4+2)=64)
            b.Add(4);                   // code-block height exp
            b.Add(0);                   // code-block style
            b.Add(1);                   // transform = 5/3 reversible

            // QCD (style none: one byte per subband)
            int subbands = (3 * DecompositionLevels) + 1;
            U16(b, MarkerCode.Qcd);
            U16(b, 3 + subbands);       // Lqcd
            b.Add(0);                   // Sqcd: none, 0 guard bits
            for (int s = 0; s < subbands; s++)
            {
                b.Add(0x40);
            }

            // SOT / SOD / data / EOC
            int sotStart = b.Count;
            U16(b, MarkerCode.Sot);
            U16(b, 10);                 // Lsot
            U16(b, 0);                  // Isot
            int psotPos = b.Count;
            U32(b, 0);                  // Psot placeholder
            b.Add(0);                   // TPsot
            b.Add(1);                   // TNsot
            U16(b, MarkerCode.Sod);
            b.Add(0xAB);                // one byte of (undecoded) packet data
            b.Add(0xCD);
            long psot = b.Count - sotStart;
            // patch Psot
            b[psotPos] = (byte)((psot >> 24) & 0xFF);
            b[psotPos + 1] = (byte)((psot >> 16) & 0xFF);
            b[psotPos + 2] = (byte)((psot >> 8) & 0xFF);
            b[psotPos + 3] = (byte)(psot & 0xFF);

            U16(b, MarkerCode.Eoc);
            return b.ToArray();
        }

        public static byte[] WrapJp2(byte[] codestream)
        {
            List<byte> b = new List<byte>();
            // JP2 signature box.
            U32(b, 12);
            U32(b, 0x6A502020);
            b.Add(0x0D);
            b.Add(0x0A);
            b.Add(0x87);
            b.Add(0x0A);
            // jp2c contiguous code-stream box.
            U32(b, 8 + codestream.Length);
            U32(b, 0x6A703263);
            b.AddRange(codestream);
            return b.ToArray();
        }

        private static void U16(List<byte> b, int v)
        {
            b.Add((byte)((v >> 8) & 0xFF));
            b.Add((byte)(v & 0xFF));
        }

        private static void U32(List<byte> b, long v)
        {
            b.Add((byte)((v >> 24) & 0xFF));
            b.Add((byte)((v >> 16) & 0xFF));
            b.Add((byte)((v >> 8) & 0xFF));
            b.Add((byte)(v & 0xFF));
        }
    }
}
