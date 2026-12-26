// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ICC.1:2022 — lutAtoBType ('mAB ', clause 10.12, Tables 45/46); general
//        (v4) PCS encoding.
// PHASE: 3.37.0 (D-445) step 3 — the modern lutAtoBType A2B0 path ("A" curves →
//        CLUT → "M" curves → matrix → "B" curves) is honoured for CMYK profiles.
//        Known-answer: hand-built mAB profiles whose CLUT maps all-zero CMYK to a
//        mid-grey, and (second profile) a matrix that halves L*.

using System;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.ColorManagement.Tests;

public sealed class IccMabCmyk337Tests
{
    private static readonly IccProfile Plain = IccProfile.Parse(BuildMab(includeMatrix: false));
    private static readonly IccProfile WithMatrix = IccProfile.Parse(BuildMab(includeMatrix: true));

    [Fact]
    public void AllZeroCmyk_UsesMabClut_NotMathFallback()
    {
        // CLUT maps (0,0,0,0) -> Lab(50,0,0) mid-grey; the CMYK math fallback is white.
        (double R, double G, double B) = Plain.ToSrgb(new[] { 0.0, 0.0, 0.0, 0.0 });

        R.Should().BeLessThan(0.9, "the mAB CLUT grey must not be the white fallback");
        R.Should().BeInRange(0.3, 0.7);
        G.Should().BeApproximately(R, 0.02);
        B.Should().BeApproximately(R, 0.02);
    }

    [Fact]
    public void FullBlack_DecodesToBlack_ThroughMab()
    {
        (double R, double G, double B) = Plain.ToSrgb(new[] { 0.0, 0.0, 0.0, 1.0 });

        R.Should().BeLessThan(0.05);
        G.Should().BeLessThan(0.05);
        B.Should().BeLessThan(0.05);
    }

    [Fact]
    public void MidK_InterpolatesBetweenMabNodes()
    {
        double light = Plain.ToSrgb(new[] { 0.0, 0.0, 0.0, 0.0 }).R;
        double mid = Plain.ToSrgb(new[] { 0.0, 0.0, 0.0, 0.5 }).R;
        double dark = Plain.ToSrgb(new[] { 0.0, 0.0, 0.0, 1.0 }).R;

        mid.Should().BeLessThan(light);
        mid.Should().BeGreaterThan(dark);
    }

    [Fact]
    public void Matrix_IsApplied_HalvingLightness()
    {
        // The second profile is identical but inserts M-curves (identity) and a
        // matrix that halves the first PCS channel, so the grey node (L*=50)
        // decodes at L*=25 — markedly darker than the no-matrix profile.
        double plainR = Plain.ToSrgb(new[] { 0.0, 0.0, 0.0, 0.0 }).R;
        double matrixR = WithMatrix.ToSrgb(new[] { 0.0, 0.0, 0.0, 0.0 }).R;

        matrixR.Should().BeLessThan(plainR - 0.1, "halving L* darkens the grey");
        matrixR.Should().BeInRange(0.1, 0.35);
    }

    [Fact]
    public void ParsesAsCmyk()
    {
        Plain.ColorSpace.Should().Be(IccColorSpace.Cmyk);
    }

    // Builds a CMYK→Lab lutAtoBType ('mAB ') profile. "A" curves (4, identity),
    // a 2^4 CLUT -> 3 outputs (K bit selects grey Lab(50,0,0) vs black Lab(0,0,0)),
    // then "B" curves (3, identity). When includeMatrix is set, identity "M" curves
    // (3) and a 3x4 matrix that halves the first channel are inserted before the
    // "B" curves. CLUT values use the general (v4) Lab encoding.
    private static byte[] BuildMab(bool includeMatrix)
    {
        const int header = 128;
        const int tagCount = 1;
        int bodyStart = header + 4 + (tagCount * 12);
        bodyStart = (bodyStart + 3) & ~3;                 // 144

        const int inputChannels = 4;
        const int outputChannels = 3;
        const int clutHeader = 20;                        // 16 grid + 1 precision + 3 reserved
        int nodes = 1 << inputChannels;                   // 16
        int clutData = nodes * outputChannels * 2;        // 96

        // Element layout within the tag (relative offsets).
        int aOff = 32;
        int aLen = inputChannels * 12;                    // 48
        int clutOff = aOff + aLen;                        // 80
        int clutLen = clutHeader + clutData;              // 116
        int mOff = clutOff + clutLen;                     // 196
        int mLen = includeMatrix ? outputChannels * 12 : 0;
        int matOff = mOff + mLen;
        int matLen = includeMatrix ? 48 : 0;              // 12 s15Fixed16
        int bOff = matOff + matLen;
        int bLen = outputChannels * 12;                   // 36
        int bodyLen = bOff + bLen;

        int total = bodyStart + bodyLen;
        byte[] d = new byte[total];

        // Header.
        WriteAscii(d, 16, "CMYK");
        WriteAscii(d, 20, "Lab ");
        WriteAscii(d, 36, "acsp");

        // Tag table.
        WriteU32(d, header, tagCount);
        WriteAscii(d, header + 4, "A2B0");
        WriteU32(d, header + 8, bodyStart);
        WriteU32(d, header + 12, bodyLen);

        // mAB header.
        WriteAscii(d, bodyStart, "mAB ");
        d[bodyStart + 8] = inputChannels;
        d[bodyStart + 9] = outputChannels;
        WriteU32(d, bodyStart + 12, bOff);
        WriteU32(d, bodyStart + 16, includeMatrix ? matOff : 0);
        WriteU32(d, bodyStart + 20, includeMatrix ? mOff : 0);
        WriteU32(d, bodyStart + 24, clutOff);
        WriteU32(d, bodyStart + 28, aOff);

        // "A" curves: identity curveType (count = 0).
        for (int c = 0; c < inputChannels; c++)
        {
            WriteAscii(d, bodyStart + aOff + (c * 12), "curv");
        }

        // CLUT.
        int clutBase = bodyStart + clutOff;
        for (int dim = 0; dim < inputChannels; dim++)
        {
            d[clutBase + dim] = 2;                        // 2 grid points per dim
        }
        d[clutBase + 16] = 2;                             // precision: 2 bytes
        int dataStart = clutBase + clutHeader;
        (int L, int A, int B) grey = GeneralLab(50.0, 0.0, 0.0);
        (int L, int A, int B) black = GeneralLab(0.0, 0.0, 0.0);
        for (int node = 0; node < nodes; node++)
        {
            (int L, int A, int B) lab = (node & 1) == 1 ? black : grey;
            int off = dataStart + (node * outputChannels * 2);
            WriteU16(d, off, lab.L);
            WriteU16(d, off + 2, lab.A);
            WriteU16(d, off + 4, lab.B);
        }

        if (includeMatrix)
        {
            // "M" curves: identity.
            for (int c = 0; c < outputChannels; c++)
            {
                WriteAscii(d, bodyStart + mOff + (c * 12), "curv");
            }

            // Matrix: halve channel 0, pass channels 1 and 2; zero offsets.
            int m = bodyStart + matOff;
            WriteS15(d, m, 0.5);
            WriteS15(d, m + 16, 1.0);                     // e5
            WriteS15(d, m + 32, 1.0);                     // e9
        }

        // "B" curves: identity.
        for (int c = 0; c < outputChannels; c++)
        {
            WriteAscii(d, bodyStart + bOff + (c * 12), "curv");
        }

        return d;
    }

    // General (v4) Lab -> normalized 16-bit: L* -> L/100, a*/b* -> (x+128)/255.
    private static (int L, int A, int B) GeneralLab(double l, double a, double b)
    {
        int el = Clamp16((int)Math.Round(l / 100.0 * 65535.0));
        int ea = Clamp16((int)Math.Round((a + 128.0) / 255.0 * 65535.0));
        int eb = Clamp16((int)Math.Round((b + 128.0) / 255.0 * 65535.0));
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

    private static void WriteS15(byte[] d, int off, double v)
    {
        WriteU32(d, off, (int)Math.Round(v * 65536.0));
    }
}
