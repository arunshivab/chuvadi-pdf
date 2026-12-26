// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// Test-only inverse of PacketHeaderDecoder (ITU-T T.800 §B.10): given a plan of
// per-code-block inclusions, zero-bit-planes, pass counts and contribution
// lengths, it emits a full multi-packet tile stream (header + body filler per
// layer) that the shipped decoder must read back exactly. Chuvadi only decodes
// JPEG 2000; this exists to round-trip the Tier-2 machinery.

using System.Collections.Generic;

namespace Chuvadi.Pdf.Codecs.Jpeg2000.Tests;

internal sealed class PlanBlock
{
    internal int FirstLayer { get; set; }

    internal int ZeroBitPlanes { get; set; }

    internal Dictionary<int, (int Passes, int Length)> PerLayer { get; } = new Dictionary<int, (int, int)>();

    internal int Lblock { get; set; } = 3;

    internal bool IncludedEver { get; set; }
}

internal sealed class PlanSubband
{
    internal PlanSubband(int columns, int rows, int maxBitPlanes, PlanBlock[] blocks)
    {
        Columns = columns;
        Rows = rows;
        MaxBitPlanes = maxBitPlanes;
        Blocks = blocks;

        int[] firstLayers = new int[blocks.Length];
        int[] zeroBitPlanes = new int[blocks.Length];
        for (int i = 0; i < blocks.Length; i++)
        {
            firstLayers[i] = blocks[i].FirstLayer;
            zeroBitPlanes[i] = blocks[i].ZeroBitPlanes;
        }

        Inclusion = new TagTreeEncoder(columns, rows, firstLayers);
        ZeroBitPlaneTree = new TagTreeEncoder(columns, rows, zeroBitPlanes);
    }

    internal int Columns { get; }

    internal int Rows { get; }

    internal int MaxBitPlanes { get; }

    internal PlanBlock[] Blocks { get; }

    internal TagTreeEncoder Inclusion { get; }

    internal TagTreeEncoder ZeroBitPlaneTree { get; }
}

internal static class Tier2TestEncoder
{
    internal static byte[] Encode(IReadOnlyList<PlanSubband> bands, int layers)
    {
        PacketBitWriter writer = new PacketBitWriter();
        for (int layer = 0; layer < layers; layer++)
        {
            if (!AnyContribution(bands, layer))
            {
                writer.WriteBit(0);
                writer.ByteAlign();
                continue;
            }

            writer.WriteBit(1);
            int bodyBytes = 0;
            foreach (PlanSubband band in bands)
            {
                for (int row = 0; row < band.Rows; row++)
                {
                    for (int col = 0; col < band.Columns; col++)
                    {
                        PlanBlock block = band.Blocks[(row * band.Columns) + col];
                        bool includedNow = block.PerLayer.ContainsKey(layer);
                        if (!block.IncludedEver)
                        {
                            band.Inclusion.Encode(writer, col, row, layer + 1);
                        }
                        else
                        {
                            writer.WriteBit(includedNow ? 1 : 0);
                        }

                        if (!includedNow)
                        {
                            continue;
                        }

                        if (!block.IncludedEver)
                        {
                            band.ZeroBitPlaneTree.EncodeValue(writer, col, row);
                            block.IncludedEver = true;
                        }

                        (int passes, int length) = block.PerLayer[layer];
                        EncodePassCount(writer, passes);

                        int floorLog = FloorLog2(passes);
                        int increment = 0;
                        while (length >= (1 << (block.Lblock + increment + floorLog)))
                        {
                            increment++;
                        }

                        for (int i = 0; i < increment; i++)
                        {
                            writer.WriteBit(1);
                        }

                        writer.WriteBit(0);
                        block.Lblock += increment;
                        writer.WriteBits(length, block.Lblock + floorLog);
                        bodyBytes += length;
                    }
                }
            }

            writer.ByteAlign();
            writer.WriteBodyBytes(bodyBytes);
        }

        return writer.ToArray();
    }

    private static bool AnyContribution(IReadOnlyList<PlanSubband> bands, int layer)
    {
        foreach (PlanSubband band in bands)
        {
            foreach (PlanBlock block in band.Blocks)
            {
                if (block.PerLayer.ContainsKey(layer))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static void EncodePassCount(PacketBitWriter writer, int passes)
    {
        if (passes == 1)
        {
            writer.WriteBit(0);
            return;
        }

        writer.WriteBit(1);
        if (passes == 2)
        {
            writer.WriteBit(0);
            return;
        }

        writer.WriteBit(1);
        if (passes <= 5)
        {
            writer.WriteBits(passes - 3, 2);
            return;
        }

        writer.WriteBits(3, 2);
        if (passes <= 36)
        {
            writer.WriteBits(passes - 6, 5);
            return;
        }

        writer.WriteBits(31, 5);
        writer.WriteBits(passes - 37, 7);
    }

    private static int FloorLog2(int value)
    {
        int result = 0;
        while (value > 1)
        {
            value >>= 1;
            result++;
        }

        return result;
    }
}
