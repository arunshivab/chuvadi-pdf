// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode). Decodes ITU-T T.803 conformance
//        codestreams and compares each component against the class-1 baseline
//        reference, within the class-1 peak-absolute-error (PEAK) tolerance for
//        that file. Lossless files have PEAK 0 (exact match). The per-file,
//        per-component PEAK limits and resolution factors are the ITU-T T.803
//        Table C.6/C.7 values, taken from the OpenJPEG conformance suite
//        (github.com/uclouvain/openjpeg, tests/conformance/CMakeLists.txt,
//        BSD-2-Clause) — TEST-ONLY, never shipped. TEST-ONLY corpus (D-437):
//        skips cleanly when test-assets/ is absent.

using System;
using System.Globalization;
using System.IO;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Codecs.Jpeg2000.Tests;

public sealed class Jpeg2000ConformanceTests
{
    // fileName, component count, resolution reduction (-r), per-component PEAK
    // limit (colon-separated; a single value applies to every component).
    [Theory]
    [InlineData("p0_01.j2k", 1, 0, "0")] // 128x128 mono, reversible, single layer
    [InlineData("p0_14.j2k", 3, 0, "0")] // 49x49 RGB, reversible component transform
    [InlineData("p0_16.j2k", 1, 0, "0")] // 128x128 mono, reversible, three quality layers (RLCP)
    [InlineData("p0_09.j2k", 1, 0, "0")] // 17x37 mono, irreversible 9/7 + scalar dequant
    [InlineData("p0_12.j2k", 1, 0, "0")] // 3x5 mono, SOP markers + termination on each pass
    [InlineData("p0_03.j2k", 1, 0, "0")] // 256x256 4-bit signed, PCRL->LRCP via POC, 4 tiles, ROI max-shift
    [InlineData("p0_15.j2k", 1, 0, "0")] // 256x256 4-bit signed, PCRL->LRCP via POC, 4 tiles, ROI max-shift
    [InlineData("p0_08.j2k", 3, 1, "0")] // 513x3072 12-bit signed, CPRL, per-component COC/QCC levels 6/7/8, reduced-resolution decode (r=1)
    [InlineData("p0_10.j2k", 3, 0, "0")] // 256x256 RGB, 4 tiles, reversible RCT, 4x component sub-sampling (64x64 components)
    [InlineData("p0_11.j2k", 1, 0, "0")] // 128x1 mono, zero decomposition levels, segmentation symbols
    [InlineData("p0_13.j2k", 257, 0, "0")] // 1x1, 257 components, RLCP, RGN + POC, predictable termination
    [InlineData("p0_04.j2k", 3, 0, "5:4:6")] // 640x480 RGB, irreversible 9/7, RLCP, multiple precincts (128x128), QCC
    [InlineData("p1_04.j2k", 1, 0, "624")] // 1024x1024 mono, irreversible 9/7, LRCP, 64 tiles (profile 1)
    [InlineData("p0_05.j2k", 4, 0, "2:2:2:0")] // 1024x1024 4-component, PCRL, COC mixes 9/7 (comps 0-2) and 5/3 (comp 3)
    [InlineData("p0_06.j2k", 4, 0, "635:403:378:0")] // 513x129 4-component, RPCL, COC mixes 9/7 and 5/3
    [InlineData("p0_02.j2k", 1, 0, "0")] // 127x126 mono, X-only sub-sampling, reserved 0xFF30 marker
    [InlineData("p1_02.j2k", 3, 0, "5:4:6")] // 640x480 RGB, 9/7, LRCP, PPT packed headers, reset + vertically-causal
    [InlineData("p1_03.j2k", 4, 0, "2:2:1:0")] // 1024x1024 4-component, COC mixes 9/7 and 5/3, selective arithmetic bypass + termination on each pass
    [InlineData("p0_07.j2k", 3, 0, "0")] // 2048x2048 3x12-bit signed, 256 tiles, RLCP, 5/3 lossless, SOP+EPH, tile-0 POC (res 0-2) with res-3 remainder in COD order
    [InlineData("p1_01.j2k", 1, 0, "0")] // 127x227 mono, canvas offset + 2x1 subsampling -> odd tile-component x-origin (canvas-anchored 5/3 DWT parity), LRCP, lossless
    [InlineData("p1_07.j2k", 2, 0, "0:0")] // 12x12 2-component, canvas offset + 4x1 subsampling, RPCL with multiple precincts (1x1/2x2), 5/3 lossless
    [InlineData("p1_06.j2k", 3, 0, "2:2:2")] // 12x12 RGB, 16 tiles (3x3) with odd tile origins, 9/7 + ICT, PCRL, degenerate 1-sample resolutions
    [InlineData("p1_05.j2k", 3, 0, "40:40:40")] // 529x524 RGB, 225 tiles (37x37) with canvas offset, 9/7 + ICT, PCRL, 16x16 precincts, 8 resolutions, selective bypass + vertically-causal + predictable termination
    public void Codestream_MatchesReference(string fileName, int expectedComponents, int resolutionReduction, string peak)
    {
        ArgumentNullException.ThrowIfNull(peak);
        string codestream = TestCorpus.CodestreamPath(fileName);
        if (!TestCorpus.Available || !File.Exists(codestream))
        {
            return; // TEST-ONLY corpus absent (D-437): skip cleanly.
        }

        int[] peakLimits = ParsePeak(peak);
        DecodedImage image = Jpeg2000Decoder.Decode(File.ReadAllBytes(codestream), null, resolutionReduction);
        image.ComponentCount.Should().Be(expectedComponents);

        string stem = Path.GetFileNameWithoutExtension(fileName);
        for (int comp = 0; comp < image.ComponentCount; comp++)
        {
            string referencePath = TestCorpus.ReferencePath($"c1{stem}_{comp}.pgx");
            if (!File.Exists(referencePath))
            {
                continue;
            }

            PgxReference reference = PgxReference.Load(referencePath);
            reference.Width.Should().Be(image.ComponentWidths[comp]);
            reference.Height.Should().Be(image.ComponentHeights[comp]);
            int limit = peakLimits[Math.Min(comp, peakLimits.Length - 1)];
            PeakAbsError(image.Components[comp], reference.Samples)
                .Should().BeLessThanOrEqualTo(limit, $"{fileName} component {comp} must be within the T.803 class-1 PEAK tolerance {limit}");
        }
    }

    private static int[] ParsePeak(string peak)
    {
        string[] parts = peak.Split(':');
        int[] limits = new int[parts.Length];
        for (int i = 0; i < parts.Length; i++)
        {
            limits[i] = int.Parse(parts[i], CultureInfo.InvariantCulture);
        }

        return limits;
    }

    private static int PeakAbsError(int[] actual, int[] expected)
    {
        actual.Length.Should().Be(expected.Length);
        int peak = 0;
        for (int i = 0; i < expected.Length; i++)
        {
            int diff = Math.Abs(actual[i] - expected[i]);
            if (diff > peak)
            {
                peak = diff;
            }
        }

        return peak;
    }
}
