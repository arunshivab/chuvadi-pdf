// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.88 (JBIG2) Annex D (file format) + the full decoder.
// PHASE: 3.37.0 — JBIG2 conformance harness (local verification against ITU's
//        official conformance data; the data is test-only and NOT shipped, so this
//        harness runs only when JBIG2_CONFORMANCE_DIR points at it and is otherwise
//        an inert no-op).

using System;
using System.IO;
using Chuvadi.Pdf.Filters.Jbig2;
using FluentAssertions;
using Xunit;
using Xunit.Abstractions;

namespace Chuvadi.Pdf.Filters.Tests;

public sealed class Jbig2ConformanceHarness
{
    private readonly ITestOutputHelper _output;

    public Jbig2ConformanceHarness(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public void DecodeAllConformanceStreams()
    {
        string? dir = Environment.GetEnvironmentVariable("JBIG2_CONFORMANCE_DIR");
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
        {
            _output.WriteLine("JBIG2_CONFORMANCE_DIR not set; harness skipped.");
            return;
        }

        string[] streams = Directory.GetFiles(dir, "*.jb2");
        Array.Sort(streams);
        int pass = 0;
        int fail = 0;

        foreach (string path in streams)
        {
            string name = Path.GetFileNameWithoutExtension(path);
            try
            {
                byte[] raw = File.ReadAllBytes(path);
                byte[] segments = StripFileHeader(raw, out int pageCount);
                Jbig2Decoder decoder = new Jbig2Decoder();
                Jbig2Bitmap page = decoder.Decode(segments, null);

                string bmpPath = Path.Combine(dir, name + "_TT00.bmp");
                if (!File.Exists(bmpPath))
                {
                    _output.WriteLine($"{name}: pages={pageCount} decoded {page.Width}x{page.Height} (no _TT00.bmp)");
                    continue;
                }

                Bitmap expected = ReadBmp(bmpPath);
                string diff = Compare(expected, page);
                if (diff == null!)
                {
                    pass++;
                    _output.WriteLine($"PASS {name}: {page.Width}x{page.Height} pages={pageCount}");
                }
                else
                {
                    fail++;
                    _output.WriteLine($"FAIL {name}: {diff} (decoded {page.Width}x{page.Height}, expected {expected.Width}x{expected.Height})");
                }
            }
            catch (Exception ex)
            {
                fail++;
                _output.WriteLine($"ERR  {name}: {ex.GetType().Name}: {ex.Message}");
            }
        }

        _output.WriteLine($"==== conformance: {pass} pass, {fail} fail ====");

        // D-501 §D: the harness counted failures but never asserted, so it was
        // green even when conformance streams failed. Require zero failures and
        // that at least one stream actually ran.
        (pass + fail).Should().BeGreaterThan(0, "the conformance directory was set but held no decodable streams");
        fail.Should().Be(0, "every JBIG2 conformance stream must decode and match its reference");
    }

    private static byte[] StripFileHeader(byte[] data, out int pageCount)
    {
        // JBIG2 file header (§D.4): 8-byte magic, 1 flags byte, optional 4-byte page count.
        if (data.Length < 9 || data[0] != 0x97 || data[1] != 0x4A || data[2] != 0x42 || data[3] != 0x32)
        {
            pageCount = -1;
            return data; // Already embedded (no file header).
        }

        int flags = data[8];
        int pos = 9;
        pageCount = 0;
        if ((flags & 0x02) == 0)
        {
            pageCount = (data[9] << 24) | (data[10] << 16) | (data[11] << 8) | data[12];
            pos = 13;
        }

        byte[] segments = new byte[data.Length - pos];
        Array.Copy(data, pos, segments, 0, segments.Length);
        return segments;
    }

    private static string Compare(Bitmap expected, Jbig2Bitmap actual)
    {
        if (actual.Width != expected.Width || actual.Height != expected.Height)
        {
            return "size mismatch";
        }

        int mismatches = 0;
        int firstX = -1;
        int firstY = -1;
        for (int y = 0; y < expected.Height; y++)
        {
            for (int x = 0; x < expected.Width; x++)
            {
                if (actual.Get(x, y) != expected.Pixels[(y * expected.Width) + x])
                {
                    mismatches++;
                    if (firstX < 0)
                    {
                        firstX = x;
                        firstY = y;
                    }
                }
            }
        }

        return mismatches == 0 ? null! : $"{mismatches} px differ, first at ({firstX},{firstY})";
    }

    private static Bitmap ReadBmp(string path)
    {
        byte[] b = File.ReadAllBytes(path);
        int offBits = b[10] | (b[11] << 8) | (b[12] << 16) | (b[13] << 24);
        int width = b[18] | (b[19] << 8) | (b[20] << 16) | (b[21] << 24);
        int rawHeight = b[22] | (b[23] << 8) | (b[24] << 16) | (b[25] << 24);
        bool topDown = rawHeight < 0;
        int height = Math.Abs(rawHeight);

        // Palette entry 0 colour decides polarity: JBIG2 uses 1 = black.
        int pal0 = b[54] | (b[55] << 8) | (b[56] << 16);
        bool index0IsBlack = pal0 == 0;

        int[] pixels = new int[width * height];
        int rowBytes = ((width + 31) / 32) * 4; // 1 bpp, 4-byte aligned.
        for (int row = 0; row < height; row++)
        {
            int srcRow = topDown ? row : height - 1 - row;
            int rowStart = offBits + (srcRow * rowBytes);
            for (int x = 0; x < width; x++)
            {
                int bit = (b[rowStart + (x >> 3)] >> (7 - (x & 7))) & 1;
                bool black = bit == 0 ? index0IsBlack : !index0IsBlack;
                pixels[(row * width) + x] = black ? 1 : 0;
            }
        }

        return new Bitmap(width, height, pixels);
    }

    private sealed class Bitmap
    {
        internal Bitmap(int width, int height, int[] pixels)
        {
            Width = width;
            Height = height;
            Pixels = pixels;
        }

        internal int Width { get; }

        internal int Height { get; }

        internal int[] Pixels { get; }
    }
}
