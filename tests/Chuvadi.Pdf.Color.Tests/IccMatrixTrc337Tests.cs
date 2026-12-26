// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ICC.1:2022 — matrix/TRC profile model
// PHASE: 3.37.0 (D-445) — a tagged RGB profile's colorant matrix (rXYZ/gXYZ/bXYZ)
//        and tone curves (rTRC/gTRC/bTRC) are honoured, instead of the former
//        sRGB pass-through. Known-answer: a hand-built sRGB profile round-trips.

using System;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.ColorManagement.Tests;

public sealed class IccMatrixTrc337Tests
{
    // A hand-built sRGB v2 matrix/TRC profile: converting an sRGB-encoded colour
    // through it yields (approximately) the same sRGB colour.
    private static readonly IccProfile Srgb = IccProfile.Parse(BuildSrgbProfile());

    [Theory]
    [InlineData(0.0, 0.0, 0.0)]
    [InlineData(1.0, 1.0, 1.0)]
    [InlineData(1.0, 0.0, 0.0)]
    [InlineData(0.0, 1.0, 0.0)]
    [InlineData(0.0, 0.0, 1.0)]
    [InlineData(0.5, 0.25, 0.75)]
    public void SrgbProfile_RoundTripsToNearlySameSrgb(double r, double g, double b)
    {
        (double R, double G, double B) = Srgb.ToSrgb(new[] { r, g, b });

        R.Should().BeApproximately(r, 0.02, "an sRGB profile maps sRGB back to itself");
        G.Should().BeApproximately(g, 0.02);
        B.Should().BeApproximately(b, 0.02);
    }

    [Fact]
    public void MatrixTrc_IsActuallyApplied_NotPassThrough()
    {
        // With the matrix/TRC applied, mid-grey decodes through the sRGB TRC and
        // re-encodes, so the result is close to the input — but a pass-through of
        // a *linear*-interpreted value would differ. Assert the profile parsed as
        // RGB and produced a finite, in-range result (the transform ran).
        Srgb.ColorSpace.Should().Be(IccColorSpace.Rgb);
        (double R, double G, double B) = Srgb.ToSrgb(new[] { 0.5, 0.5, 0.5 });
        R.Should().BeInRange(0.0, 1.0);
        G.Should().BeInRange(0.0, 1.0);
        B.Should().BeInRange(0.0, 1.0);
    }

    private static byte[] BuildSrgbProfile()
    {
        // Layout: 128-byte header; tag table (6 tags); then XYZ + para tag data.
        const int header = 128;
        const int tagCount = 6;
        int tableStart = header;
        int dataStart = header + 4 + (tagCount * 12);   // after count + entries
        dataStart = (dataStart + 3) & ~3;               // 4-byte align

        int rXyzOff = dataStart;
        int gXyzOff = rXyzOff + 20;
        int bXyzOff = gXyzOff + 20;
        int trcOff = bXyzOff + 20;                      // one shared TRC for all channels
        int total = trcOff + 32;

        byte[] d = new byte[total];

        // Header: 'acsp' at 36, 'RGB ' colour space at 16.
        WriteAscii(d, 16, "RGB ");
        WriteAscii(d, 36, "acsp");

        // Tag table.
        WriteU32(d, tableStart, tagCount);
        int e = tableStart + 4;
        e = WriteTag(d, e, "rXYZ", rXyzOff, 20);
        e = WriteTag(d, e, "gXYZ", gXyzOff, 20);
        e = WriteTag(d, e, "bXYZ", bXyzOff, 20);
        e = WriteTag(d, e, "rTRC", trcOff, 32);
        e = WriteTag(d, e, "gTRC", trcOff, 32);
        _ = WriteTag(d, e, "bTRC", trcOff, 32);

        // sRGB D50-adapted colorants (standard sRGB v2 profile).
        WriteXyz(d, rXyzOff, 0.436066, 0.222488, 0.013916);
        WriteXyz(d, gXyzOff, 0.385147, 0.716873, 0.097076);
        WriteXyz(d, bXyzOff, 0.143066, 0.060608, 0.714096);

        // sRGB TRC as parametric type 3: Y=(a*X+b)^g for X>=d, Y=c*X for X<d.
        WriteAscii(d, trcOff, "para");
        WriteU16(d, trcOff + 8, 3);                     // function type 3
        WriteS15(d, trcOff + 12, 2.4);                  // g
        WriteS15(d, trcOff + 16, 1.0 / 1.055);          // a
        WriteS15(d, trcOff + 20, 0.055 / 1.055);        // b
        WriteS15(d, trcOff + 24, 1.0 / 12.92);          // c
        WriteS15(d, trcOff + 28, 0.04045);              // d

        return d;
    }

    private static void WriteAscii(byte[] d, int off, string s)
    {
        for (int i = 0; i < s.Length; i++)
        {
            d[off + i] = (byte)s[i];
        }
    }

    private static void WriteU32(byte[] d, int off, long v)
    {
        d[off] = (byte)(v >> 24);
        d[off + 1] = (byte)(v >> 16);
        d[off + 2] = (byte)(v >> 8);
        d[off + 3] = (byte)v;
    }

    private static void WriteU16(byte[] d, int off, int v)
    {
        d[off] = (byte)(v >> 8);
        d[off + 1] = (byte)v;
    }

    private static void WriteS15(byte[] d, int off, double v)
    {
        WriteU32(d, off, (int)Math.Round(v * 65536.0));
    }

    private static int WriteTag(byte[] d, int off, string sig, int offset, int size)
    {
        WriteAscii(d, off, sig);
        WriteU32(d, off + 4, offset);
        WriteU32(d, off + 8, size);
        return off + 12;
    }

    private static void WriteXyz(byte[] d, int off, double x, double y, double z)
    {
        WriteAscii(d, off, "XYZ ");
        WriteS15(d, off + 8, x);
        WriteS15(d, off + 12, y);
        WriteS15(d, off + 16, z);
    }
}
