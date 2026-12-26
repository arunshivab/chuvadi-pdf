// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §8.6.5.5 (ICCBased); ICC.1:2022
// PHASE: 3.37.0 (D-445/D-448) step 3b — an ICCBased colour space now resolves its
//        sc/scn operands through the embedded ICC profile
//        (Chuvadi.Pdf.ColorManagement.IccProfile) instead of the DeviceCMYK/RGB
//        math alternate. A hand-built mft2 CMYK→Lab profile maps all-zero CMYK to a
//        mid-grey, which the math alternate (white) never produces; a stream with
//        no usable profile keeps the alternate.

using System;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Content.Tests;

public sealed class IccBasedWiring337Tests
{
    [Fact]
    public void IccBasedCmyk_UsesEmbeddedProfile_NotMathAlternate()
    {
        ResolvedColorSpace cs = IccBased(4, BuildCmykLutProfile());
        cs.ComponentCount.Should().Be(4);

        double[] rgb = cs.ToRgb(new[] { 0.0, 0.0, 0.0, 0.0 });

        rgb[0].Should().BeLessThan(0.9, "the embedded profile maps all-zero CMYK to grey, not white");
        rgb[0].Should().BeInRange(0.3, 0.7);
        rgb[1].Should().BeApproximately(rgb[0], 0.02);
        rgb[2].Should().BeApproximately(rgb[0], 0.02);
    }

    [Fact]
    public void IccBasedCmyk_FullBlack_IsBlack()
    {
        ResolvedColorSpace cs = IccBased(4, BuildCmykLutProfile());
        double[] rgb = cs.ToRgb(new[] { 0.0, 0.0, 0.0, 1.0 });

        rgb.Should().AllSatisfy(v => v.Should().BeLessThan(0.05));
    }

    [Fact]
    public void IccBasedCmyk_GarbageProfile_FallsBackToMathAlternate()
    {
        // A stream whose bytes are not a valid ICC profile: the alternate
        // (DeviceCMYK math) still applies, so all-zero CMYK is white.
        byte[] junk = new byte[256];
        ResolvedColorSpace cs = IccBased(4, junk);

        double[] rgb = cs.ToRgb(new[] { 0.0, 0.0, 0.0, 0.0 });
        rgb.Should().AllSatisfy(v => v.Should().BeGreaterThan(0.99));
    }

    private static ResolvedColorSpace IccBased(int n, byte[] profile)
    {
        PdfDictionary streamDict = new PdfDictionary();
        streamDict.Set(PdfName.Intern("N"), n);
        streamDict.Set(PdfName.Length, profile.Length);
        PdfStream stream = new PdfStream(streamDict, profile);

        PdfArray array = new PdfArray(new PdfPrimitive[]
        {
            PdfName.Intern("ICCBased"), stream,
        });

        return ResolvedColorSpace.Parse(array, new PdfObjectStore())!;
    }

    // A minimal CMYK→Lab mft2 (lut16Type) profile: 2^4 CLUT, K bit selects
    // grey Lab(50,0,0) vs black Lab(0,0,0); identity input/output tables.
    private static byte[] BuildCmykLutProfile()
    {
        const int header = 128;
        int bodyStart = (header + 4 + 12 + 3) & ~3;       // 144
        const int inputChannels = 4;
        const int outputChannels = 3;
        const int entries = 2;
        int nodes = 1 << inputChannels;

        int matrixOff = bodyStart + 12;
        int inTableOff = bodyStart + 52;
        int inTableBytes = inputChannels * entries * 2;
        int clutOff = inTableOff + inTableBytes;
        int clutBytes = nodes * outputChannels * 2;
        int outTableOff = clutOff + clutBytes;
        int outTableBytes = outputChannels * entries * 2;
        int bodyEnd = outTableOff + outTableBytes;

        byte[] d = new byte[bodyEnd];

        WriteAscii(d, 16, "CMYK");
        WriteAscii(d, 20, "Lab ");
        WriteAscii(d, 36, "acsp");

        WriteU32(d, header, 1);
        WriteAscii(d, header + 4, "A2B0");
        WriteU32(d, header + 8, bodyStart);
        WriteU32(d, header + 12, bodyEnd - bodyStart);

        WriteAscii(d, bodyStart, "mft2");
        d[bodyStart + 8] = inputChannels;
        d[bodyStart + 9] = outputChannels;
        d[bodyStart + 10] = 2;                            // grid points
        for (int k = 0; k < 9; k++)
        {
            WriteU32(d, matrixOff + (k * 4), k % 4 == 0 ? 0x00010000 : 0);
        }

        WriteU16(d, bodyStart + 48, entries);
        WriteU16(d, bodyStart + 50, entries);

        for (int c = 0; c < inputChannels; c++)
        {
            int baseOff = inTableOff + (c * entries * 2);
            WriteU16(d, baseOff, 0);
            WriteU16(d, baseOff + 2, 65535);
        }

        (int L, int A, int B) grey = LegacyLab(50.0);
        (int L, int A, int B) black = LegacyLab(0.0);
        for (int node = 0; node < nodes; node++)
        {
            (int L, int A, int B) lab = (node & 1) == 1 ? black : grey;
            int off = clutOff + (node * outputChannels * 2);
            WriteU16(d, off, lab.L);
            WriteU16(d, off + 2, lab.A);
            WriteU16(d, off + 4, lab.B);
        }

        for (int c = 0; c < outputChannels; c++)
        {
            int baseOff = outTableOff + (c * entries * 2);
            WriteU16(d, baseOff, 0);
            WriteU16(d, baseOff + 2, 65535);
        }

        return d;
    }

    // Legacy 16-bit PCSLAB (ICC.1:2022 Tables 42/43) for a neutral grey of
    // lightness l: L* = l*65280/100, a*/b* = 0 -> 0x8000.
    private static (int L, int A, int B) LegacyLab(double l)
    {
        int el = (int)Math.Round(l * 65280.0 / 100.0);
        return (el, 32768, 32768);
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
}
