// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ICC.1:2022 — lut16Type ('mft2') A2B0 CLUT; legacy 16-bit PCSLAB (Tables 42/43)
// PHASE: 3.37.0 (D-445) step 2 — the CMYK A2B0 lookup-table path (input tables →
//        4-D multilinear CLUT → output tables → legacy-Lab decode) is honoured,
//        instead of the pure-math CMYK fallback. Known-answer: a hand-built mft2
//        profile whose CLUT maps all-zero CMYK to a mid-grey (L*=50), which the
//        math fallback (white) never produces.

using System;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.ColorManagement.Tests;

public sealed class IccClutCmyk337Tests
{
    private static readonly IccProfile CmykLut = IccProfile.Parse(BuildCmykLutProfile());
    private static readonly IccProfile CmykNoLut = IccProfile.Parse(BuildCmykNoLutProfile());

    [Fact]
    public void AllZeroCmyk_UsesLut_NotMathFallback()
    {
        // The CLUT maps (0,0,0,0) to Lab(50,0,0) — a neutral mid-grey (~0.466),
        // whereas the CMYK math fallback would give white (1,1,1).
        (double R, double G, double B) = CmykLut.ToSrgb(new[] { 0.0, 0.0, 0.0, 0.0 });

        R.Should().BeLessThan(0.9, "the LUT grey must not be the white math-fallback");
        R.Should().BeInRange(0.3, 0.7);
        G.Should().BeApproximately(R, 0.02, "L*=50 a*=0 b*=0 is neutral");
        B.Should().BeApproximately(R, 0.02);
    }

    [Fact]
    public void FullBlack_DecodesToBlack_ThroughLut()
    {
        // (0,0,0,1) lands on the K=1 CLUT node, Lab(0,0,0).
        (double R, double G, double B) = CmykLut.ToSrgb(new[] { 0.0, 0.0, 0.0, 1.0 });

        R.Should().BeLessThan(0.05);
        G.Should().BeLessThan(0.05);
        B.Should().BeLessThan(0.05);
    }

    [Fact]
    public void MidK_InterpolatesBetweenNodes()
    {
        // Only the K dimension varies, so (0,0,0,0.5) multilinearly interpolates
        // the grey and black nodes — darker than all-zero, lighter than full black.
        double light = CmykLut.ToSrgb(new[] { 0.0, 0.0, 0.0, 0.0 }).R;
        double mid = CmykLut.ToSrgb(new[] { 0.0, 0.0, 0.0, 0.5 }).R;
        double dark = CmykLut.ToSrgb(new[] { 0.0, 0.0, 0.0, 1.0 }).R;

        mid.Should().BeLessThan(light);
        mid.Should().BeGreaterThan(dark);
    }

    [Fact]
    public void NoA2B0_FallsBackToMath()
    {
        // A CMYK profile without an A2B0 tag keeps the pure-math fallback intact:
        // (0,0,0,0) -> white.
        (double R, double G, double B) = CmykNoLut.ToSrgb(new[] { 0.0, 0.0, 0.0, 0.0 });

        R.Should().BeGreaterThan(0.99);
        G.Should().BeGreaterThan(0.99);
        B.Should().BeGreaterThan(0.99);
    }

    [Fact]
    public void ParsesAsCmyk_WithLabPcs()
    {
        CmykLut.ColorSpace.Should().Be(IccColorSpace.Cmyk);
        CmykLut.Channels.Should().Be(4);
    }

    // A minimal CMYK→Lab profile with an mft2 (lut16Type) A2B0 tag. The CLUT has
    // 2 grid points per dimension (2^4 = 16 nodes); a node's Lab depends only on
    // the K bit: K=0 -> Lab(50,0,0) grey, K=1 -> Lab(0,0,0) black. Input and
    // output tables are identity (2 entries each). Matrix is identity (unused for
    // device input).
    private static byte[] BuildCmykLutProfile()
    {
        const int header = 128;
        const int tagCount = 1;
        int bodyStart = header + 4 + (tagCount * 12);     // 144
        bodyStart = (bodyStart + 3) & ~3;

        const int inputChannels = 4;
        const int outputChannels = 3;
        const int grid = 2;
        const int entries = 2;                            // input/output table entries
        int nodes = 1 << inputChannels;                   // 16

        int matrixOff = bodyStart + 12;                   // 9 x s15Fixed16 = 36 bytes
        // mft2 header is 'mft2'(4) res(4) i(1) o(1) g(1) res(1) matrix(36) n(2) m(2)
        // so n/m sit at bodyStart+48 / +50 and the input tables at bodyStart+52.
        int inTableOff = bodyStart + 52;
        int inTableBytes = inputChannels * entries * 2;   // 16
        int clutOff = inTableOff + inTableBytes;          // +16
        int clutBytes = nodes * outputChannels * 2;       // 96
        int outTableOff = clutOff + clutBytes;
        int outTableBytes = outputChannels * entries * 2; // 12
        int bodyEnd = outTableOff + outTableBytes;

        byte[] d = new byte[bodyEnd];

        // Header.
        WriteAscii(d, 16, "CMYK");
        WriteAscii(d, 20, "Lab ");
        WriteAscii(d, 36, "acsp");

        // Tag table.
        WriteU32(d, header, tagCount);
        WriteAscii(d, header + 4, "A2B0");
        WriteU32(d, header + 8, bodyStart);
        WriteU32(d, header + 12, bodyEnd - bodyStart);

        // mft2 body.
        WriteAscii(d, bodyStart, "mft2");
        d[bodyStart + 8] = inputChannels;
        d[bodyStart + 9] = outputChannels;
        d[bodyStart + 10] = grid;

        // Identity 3x3 matrix (s15Fixed16; 1.0 = 0x00010000).
        for (int k = 0; k < 9; k++)
        {
            WriteU32(d, matrixOff + (k * 4), k % 4 == 0 ? 0x00010000 : 0);
        }

        WriteU16(d, bodyStart + 48, entries);             // n
        WriteU16(d, bodyStart + 50, entries);             // m

        // Input tables (identity): each channel [0, 65535].
        for (int c = 0; c < inputChannels; c++)
        {
            int baseOff = inTableOff + (c * entries * 2);
            WriteU16(d, baseOff, 0);
            WriteU16(d, baseOff + 2, 65535);
        }

        // CLUT: 16 nodes x 3 outputs; K bit is the fastest-varying (LSB of flat).
        (int L, int A, int B) black = LegacyLab(0.0, 0.0, 0.0);
        (int L, int A, int B) greyLab = LegacyLab(50.0, 0.0, 0.0);
        for (int node = 0; node < nodes; node++)
        {
            bool kOn = (node & 1) == 1;
            (int L, int A, int B) lab = kOn ? black : greyLab;
            int off = clutOff + (node * outputChannels * 2);
            WriteU16(d, off, lab.L);
            WriteU16(d, off + 2, lab.A);
            WriteU16(d, off + 4, lab.B);
        }

        // Output tables (identity): each channel [0, 65535].
        for (int c = 0; c < outputChannels; c++)
        {
            int baseOff = outTableOff + (c * entries * 2);
            WriteU16(d, baseOff, 0);
            WriteU16(d, baseOff + 2, 65535);
        }

        return d;
    }

    // A CMYK profile with no A2B0 tag (only a 'desc'-less empty tag table).
    private static byte[] BuildCmykNoLutProfile()
    {
        byte[] d = new byte[132];
        WriteAscii(d, 16, "CMYK");
        WriteAscii(d, 20, "Lab ");
        WriteAscii(d, 36, "acsp");
        WriteU32(d, 128, 0);  // zero tags
        return d;
    }

    // Encodes Lab to the legacy 16-bit PCSLAB integers (ICC.1:2022 Tables 42/43):
    // L* -> v = L**65280/100 ; a*/b* -> v = (x + 128)*256.
    private static (int L, int A, int B) LegacyLab(double l, double a, double b)
    {
        int el = Clamp16((int)Math.Round(l * 65280.0 / 100.0));
        int ea = Clamp16((int)Math.Round((a + 128.0) * 256.0));
        int eb = Clamp16((int)Math.Round((b + 128.0) * 256.0));
        return (el, ea, eb);
    }

    private static int Clamp16(int v) => v < 0 ? 0 : (v > 65535 ? 65535 : v);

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
}
