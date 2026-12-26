// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 4. Validates the shipped
//        TagTreeDecoder + PacketBitReader against the independent, test-only
//        TagTreeEncoder + PacketBitWriter: full-value resolution and rising-
//        threshold (inclusion-style) queries round-trip exactly across grid
//        sizes. (Real-codestream conformance is the cp8 gate.)

using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Codecs.Jpeg2000.Tests;

public sealed class TagTreeRoundTripTests
{
    [Theory]
    [InlineData(1u, 1, 1, 7)]
    [InlineData(2u, 2, 2, 5)]
    [InlineData(3u, 3, 3, 9)]
    [InlineData(4u, 5, 4, 12)]
    [InlineData(5u, 8, 8, 20)]
    [InlineData(6u, 7, 1, 6)]
    [InlineData(7u, 1, 7, 6)]
    [InlineData(8u, 13, 9, 31)]
    public void FullValue_RoundTrips(uint seed, int width, int height, int maxValue)
    {
        int[] values = RandomValues(seed, width * height, maxValue);

        PacketBitWriter writer = new PacketBitWriter();
        TagTreeEncoder encoder = new TagTreeEncoder(width, height, values);
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                encoder.EncodeValue(writer, x, y);
            }
        }

        writer.ByteAlign();
        byte[] coded = writer.ToArray();

        PacketBitReader reader = new PacketBitReader(coded, 0, coded.Length);
        TagTreeDecoder decoder = new TagTreeDecoder(width, height);
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int got = decoder.DecodeValue(reader, x, y, maxValue);
                got.Should().Be(values[(y * width) + x], $"leaf ({x},{y}) value must round-trip");
            }
        }
    }

    [Theory]
    [InlineData(11u, 4, 4, 6)]
    [InlineData(12u, 8, 5, 8)]
    [InlineData(13u, 3, 7, 5)]
    [InlineData(14u, 16, 16, 10)]
    public void RisingThreshold_InclusionPattern_RoundTrips(uint seed, int width, int height, int layers)
    {
        // Leaf value = first-inclusion layer in [0, layers] (layers == never included).
        int[] firstLayer = RandomValues(seed, width * height, layers);

        PacketBitWriter writer = new PacketBitWriter();
        TagTreeEncoder encoder = new TagTreeEncoder(width, height, firstLayer);
        for (int layer = 0; layer < layers; layer++)
        {
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    encoder.Encode(writer, x, y, layer + 1);
                }
            }
        }

        writer.ByteAlign();
        byte[] coded = writer.ToArray();

        PacketBitReader reader = new PacketBitReader(coded, 0, coded.Length);
        TagTreeDecoder decoder = new TagTreeDecoder(width, height);
        for (int layer = 0; layer < layers; layer++)
        {
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    bool included = decoder.Decode(reader, x, y, layer + 1) <= layer;
                    bool expected = firstLayer[(y * width) + x] <= layer;
                    included.Should().Be(expected, $"leaf ({x},{y}) inclusion at layer {layer} must match");
                }
            }
        }
    }

    private static int[] RandomValues(uint seed, int count, int maxValue)
    {
        int[] values = new int[count];
        uint state = seed;
        for (int i = 0; i < count; i++)
        {
            state = (state * 1664525u) + 1013904223u;
            values[i] = (int)((state >> 8) % (uint)(maxValue + 1));
        }

        return values;
    }
}
