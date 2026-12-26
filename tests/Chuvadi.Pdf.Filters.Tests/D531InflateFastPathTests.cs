// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// D-531 (fix A): the inflate path now decodes Huffman symbols through a
// canonical-code index and expands back-references with a block copy, instead of
// a linear scan over every code and a per-byte list append. The decoded bytes
// must be byte-for-byte identical. These tests compress data with the runtime's
// own zlib writer and require DeflateFilter.Decode to reproduce the input
// exactly, over inputs that exercise long non-overlapping runs, overlapping
// short-distance runs, and many distinct literals (dynamic Huffman).

using System.IO;
using System.IO.Compression;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Filters.Tests;

public sealed class D531InflateFastPathTests
{
    [Fact]
    public void Inflate_LongRepeatingRuns_RoundTripsExactly() =>
        RoundTrip(RepeatingPattern(2 * 1024 * 1024));

    [Fact]
    public void Inflate_OverlappingShortDistanceRuns_RoundTripsExactly() =>
        RoundTrip(OverlappingRuns(1024 * 1024));

    [Fact]
    public void Inflate_ManyDistinctLiterals_RoundTripsExactly() =>
        RoundTrip(GradientWithNoise(1024 * 1024));

    private static void RoundTrip(byte[] original)
    {
        byte[] zlib = ZlibCompress(original);
        byte[] decoded;
        using (MemoryStream input = new MemoryStream(zlib))
        using (MemoryStream output = new MemoryStream())
        {
            new DeflateFilter().Decode(input, output);
            decoded = output.ToArray();
        }

        decoded.Should().Equal(original, "inflate must reproduce the input byte for byte");
    }

    private static byte[] ZlibCompress(byte[] data)
    {
        using MemoryStream ms = new MemoryStream();
        using (ZLibStream z = new ZLibStream(ms, CompressionLevel.Optimal, leaveOpen: true))
        {
            z.Write(data, 0, data.Length);
        }

        return ms.ToArray();
    }

    private static byte[] RepeatingPattern(int length)
    {
        byte[] data = new byte[length];
        byte[] unit = "The quick brown fox jumps over the lazy dog. "u8.ToArray();
        for (int i = 0; i < length; i++)
        {
            data[i] = unit[i % unit.Length];
        }

        return data;
    }

    private static byte[] OverlappingRuns(int length)
    {
        // Long runs of a single byte produce distance-1, length-258 overlapping
        // back-references — the overlapping path in the buffer.
        byte[] data = new byte[length];
        for (int i = 0; i < length; i++)
        {
            data[i] = (byte)((i / 5000) & 0xFF);
        }

        return data;
    }

    private static byte[] GradientWithNoise(int length)
    {
        byte[] data = new byte[length];
        int state = 0x1234567;
        for (int i = 0; i < length; i++)
        {
            state = (state * 1103515245) + 12345;
            data[i] = (byte)(((i & 0xFF) + ((state >> 16) & 0x1F)) & 0xFF);
        }

        return data;
    }
}
