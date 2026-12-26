// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 8. Validates the subband
//        assembler: band placement at hand-computed Mallat positions, and an
//        end-to-end check that extracting the subbands of a forward-transformed
//        image and re-assembling them yields a pyramid that the inverse DWT turns
//        back into the original (so the assembler's offsets match the DWT layout).

using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Codecs.Jpeg2000.Tests;

public sealed class SubbandAssemblerTests
{
    [Fact]
    public void WriteBlock_PlacesBandsAtMallatQuadrants()
    {
        const int full = 8;
        int[] pyramid = new int[full * full];
        int low = WaveletGeometry.SubbandLow(full, 1, 1);  // 4
        int high = WaveletGeometry.SubbandHigh(full, 1, 1); // 4

        SubbandAssembler.WriteBlock(pyramid, full, Filled(low * low, 1), low, low, 0, 0);       // LL
        SubbandAssembler.WriteBlock(pyramid, full, Filled(high * low, 2), high, low, low, 0);   // HL
        SubbandAssembler.WriteBlock(pyramid, full, Filled(low * high, 3), low, high, 0, low);   // LH
        SubbandAssembler.WriteBlock(pyramid, full, Filled(high * high, 4), high, high, low, low); // HH

        pyramid[(0 * full) + 0].Should().Be(1, "LL quadrant");
        pyramid[(0 * full) + low].Should().Be(2, "HL quadrant");
        pyramid[(low * full) + 0].Should().Be(3, "LH quadrant");
        pyramid[(low * full) + low].Should().Be(4, "HH quadrant");
    }

    [Fact]
    public void ExtractThenAssemble_InvertsToOriginalImage()
    {
        const int full = 8;
        const int levels = 1;
        int[] original = new int[full * full];
        uint state = 999u;
        for (int i = 0; i < original.Length; i++)
        {
            state = (state * 1664525u) + 1013904223u;
            original[i] = (int)((state >> 8) % 500u) - 250;
        }

        // Forward one level → Mallat pyramid, then split into the four bands.
        int[] pyramid = (int[])original.Clone();
        Wavelet53Forward.Forward2D(pyramid, full, full);

        int low = WaveletGeometry.SubbandLow(full, levels, 1);
        int high = WaveletGeometry.SubbandHigh(full, levels, 1);
        int[] ll = Extract(pyramid, full, 0, 0, low, low);
        int[] hl = Extract(pyramid, full, low, 0, high, low);
        int[] lh = Extract(pyramid, full, 0, low, low, high);
        int[] hh = Extract(pyramid, full, low, low, high, high);

        // Re-assemble into a fresh pyramid and reconstruct.
        int[] rebuilt = new int[full * full];
        SubbandAssembler.WriteBlock(rebuilt, full, ll, low, low, 0, 0);
        SubbandAssembler.WriteBlock(rebuilt, full, hl, high, low, low, 0);
        SubbandAssembler.WriteBlock(rebuilt, full, lh, low, high, 0, low);
        SubbandAssembler.WriteBlock(rebuilt, full, hh, high, high, low, low);

        rebuilt.Should().Equal(pyramid);
        InverseWaveletTransform.ReversibleMultiLevel(rebuilt, full, full, levels);
        rebuilt.Should().Equal(original);
    }

    private static int[] Filled(int count, int value)
    {
        int[] array = new int[count];
        for (int i = 0; i < count; i++)
        {
            array[i] = value;
        }

        return array;
    }

    private static int[] Extract(int[] pyramid, int fullWidth, int originX, int originY, int width, int height)
    {
        int[] band = new int[width * height];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                band[(y * width) + x] = pyramid[((originY + y) * fullWidth) + originX + x];
            }
        }

        return band;
    }
}
