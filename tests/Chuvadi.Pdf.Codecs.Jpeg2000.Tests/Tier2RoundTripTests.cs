// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 4. Validates the shipped
//        PacketHeaderDecoder (+ PacketBitReader, TagTreeDecoder) by round-tripping
//        full multi-packet tile streams through the independent, test-only
//        Tier2TestEncoder: per-code-block inclusion, zero-bit-planes, coding-pass
//        counts and contribution lengths must decode back exactly, and the body
//        offsets must stay aligned across packets. (Real-codestream conformance
//        is the cp8 gate.)

using System.Collections.Generic;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Codecs.Jpeg2000.Tests;

public sealed class Tier2RoundTripTests
{
    [Theory]
    [InlineData(1u, 4)]
    [InlineData(2u, 6)]
    [InlineData(3u, 3)]
    [InlineData(4u, 8)]
    [InlineData(5u, 5)]
    public void RandomMultiBandPrecinct_RoundTrips(uint seed, int layers)
    {
        // Resolution-style precinct: one LL-like band plus three higher bands.
        (int Cols, int Rows, int MaxBitPlanes)[] specs =
        {
            (3, 3, 12),
            (5, 4, 14),
            (4, 5, 14),
            (6, 6, 16),
        };

        PlanSubband[] bands = BuildRandomBands(seed, specs, layers);
        AssertRoundTrips(bands, layers);
    }

    [Theory]
    [InlineData(21u, 10)]
    [InlineData(22u, 12)]
    public void SingleLargeBand_ManyLayers_RoundTrips(uint seed, int layers)
    {
        (int Cols, int Rows, int MaxBitPlanes)[] specs = { (12, 9, 20) };
        PlanSubband[] bands = BuildRandomBands(seed, specs, layers);
        AssertRoundTrips(bands, layers);
    }

    [Fact]
    public void PassCountCodewordRanges_RoundTrip()
    {
        // One 1x1 band, one block, a different edge-of-range pass count each layer.
        int[] passEdges = { 1, 2, 3, 5, 6, 36, 37, 100, 164 };
        PlanBlock block = new PlanBlock { FirstLayer = 0, ZeroBitPlanes = 2 };
        for (int layer = 0; layer < passEdges.Length; layer++)
        {
            block.PerLayer[layer] = (passEdges[layer], 1 + (layer * 17));
        }

        PlanSubband band = new PlanSubband(1, 1, 8, new[] { block });
        AssertRoundTrips(new[] { band }, passEdges.Length);
    }

    [Fact]
    public void EmptyMiddlePacket_AndReinclusionBit_RoundTrip()
    {
        // Block contributes at layers 0 and 2 only; layer 1 is an empty packet
        // (present bit 0) and layer 1's single re-inclusion bit is 0.
        PlanBlock block = new PlanBlock { FirstLayer = 0, ZeroBitPlanes = 3 };
        block.PerLayer[0] = (2, 40);
        block.PerLayer[2] = (5, 9000);
        PlanSubband band = new PlanSubband(2, 2, 10, new[]
        {
            block,
            new PlanBlock { FirstLayer = 3, ZeroBitPlanes = 0 },
            new PlanBlock { FirstLayer = 3, ZeroBitPlanes = 0 },
            new PlanBlock { FirstLayer = 3, ZeroBitPlanes = 0 },
        });
        AssertRoundTrips(new[] { band }, 3);
    }

    [Fact]
    public void LargeLengths_GrowLblock_RoundTrip()
    {
        // Lengths that force Lblock to grow well beyond its initial 3.
        PlanBlock block = new PlanBlock { FirstLayer = 0, ZeroBitPlanes = 1 };
        block.PerLayer[0] = (1, 7);
        block.PerLayer[1] = (3, 250_000);
        block.PerLayer[2] = (10, 16_000_000);
        PlanSubband band = new PlanSubband(1, 1, 24, new[] { block });
        AssertRoundTrips(new[] { band }, 3);
    }

    private static void AssertRoundTrips(IReadOnlyList<PlanSubband> bands, int layers)
    {
        byte[] stream = Tier2TestEncoder.Encode(bands, layers);

        List<Tier2Subband> decoderBands = new List<Tier2Subband>();
        foreach (PlanSubband band in bands)
        {
            decoderBands.Add(new Tier2Subband(band.Columns, band.Rows, band.MaxBitPlanes));
        }

        Tier2Precinct precinct = new Tier2Precinct(decoderBands);

        int offset = 0;
        for (int layer = 0; layer < layers; layer++)
        {
            PacketBitReader reader = new PacketBitReader(stream, offset, stream.Length - offset);
            int body = PacketHeaderDecoder.ReadPacketHeader(precinct, layer, reader);
            offset = reader.Position + body;
        }

        for (int b = 0; b < bands.Count; b++)
        {
            PlanSubband planBand = bands[b];
            Tier2Subband decoded = precinct.Subbands[b];
            for (int i = 0; i < planBand.Blocks.Length; i++)
            {
                PlanBlock plan = planBand.Blocks[i];
                Tier2CodeBlock got = decoded.CodeBlocks[i];
                bool shouldInclude = plan.PerLayer.Count > 0;
                got.IncludedEver.Should().Be(shouldInclude, $"band {b} block {i} inclusion");
                if (!shouldInclude)
                {
                    got.Contributions.Should().BeEmpty();
                    continue;
                }

                got.ZeroBitPlanes.Should().Be(plan.ZeroBitPlanes, $"band {b} block {i} zbp");

                List<(int, int, int)> expected = new List<(int, int, int)>();
                int totalPasses = 0;
                List<int> orderedLayers = new List<int>(plan.PerLayer.Keys);
                orderedLayers.Sort();
                foreach (int layer in orderedLayers)
                {
                    (int passes, int length) = plan.PerLayer[layer];
                    expected.Add((layer, passes, length));
                    totalPasses += passes;
                }

                List<(int, int, int)> actual = new List<(int, int, int)>();
                foreach (Tier2Segment seg in got.Contributions)
                {
                    actual.Add((seg.Layer, seg.NewPasses, seg.DataLength));
                }

                actual.Should().Equal(expected, $"band {b} block {i} contributions");
                got.TotalPasses.Should().Be(totalPasses, $"band {b} block {i} total passes");
            }
        }
    }

    private static PlanSubband[] BuildRandomBands(uint seed, (int Cols, int Rows, int MaxBitPlanes)[] specs, int layers)
    {
        uint state = seed;
        int Next(int mod)
        {
            state = (state * 1664525u) + 1013904223u;
            return (int)((state >> 8) % (uint)mod);
        }

        PlanSubband[] bands = new PlanSubband[specs.Length];
        for (int s = 0; s < specs.Length; s++)
        {
            (int cols, int rows, int maxbps) = specs[s];
            PlanBlock[] blocks = new PlanBlock[cols * rows];
            for (int i = 0; i < blocks.Length; i++)
            {
                PlanBlock block = new PlanBlock();
                int first = Next(layers + 2); // bias toward "never" so sparse inclusion is common
                if (first >= layers)
                {
                    block.FirstLayer = layers;
                    block.ZeroBitPlanes = 0;
                    blocks[i] = block;
                    continue;
                }

                block.FirstLayer = first;
                block.ZeroBitPlanes = Next(maxbps + 1);
                for (int layer = first; layer < layers; layer++)
                {
                    if (layer == first || Next(2) == 1)
                    {
                        int passes = 1 + Next(164);
                        int length = 1 + Next(6000);
                        block.PerLayer[layer] = (passes, length);
                    }
                }

                blocks[i] = block;
            }

            bands[s] = new PlanSubband(cols, rows, maxbps, blocks);
        }

        return bands;
    }
}
