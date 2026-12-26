// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  Validates the CJK CFF subsetter on the CID-keyed CFF conformance fixture
//        (tests/Fixtures/Fonts/ChuvadiTest-Cid.otf) and the name-keyed CFF fixture.
// PHASE: 3.37.0 — D-473 CjkSubset tool.

using System;
using System.Collections.Generic;
using System.IO;
using Chuvadi.Pdf.Fonts.Rendering;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Tools.CjkSubset.Tests;

public sealed class CjkSubsetterTests
{
    private const uint OttoTag = 0x4F54544Fu;

    private static byte[] Fixture(string name) =>
        File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Fonts", name));

    [Theory]
    [InlineData("ChuvadiTest-Cid.otf")]
    [InlineData("ChuvadiTest-Cff.otf")]
    public void SubsetToOtf_ProducesAStandaloneOtf_WhoseCmapResolvesEveryRequestedCharacter(string fixture)
    {
        byte[] source = Fixture(fixture);

        // Discover a handful of code points the source font actually maps, so the test
        // does not hard-code the fixture's repertoire.
        List<int> requested = MappedCodePoints(source, 6);
        requested.Should().NotBeEmpty("the fixture must map at least one character to subset");

        byte[] otf = CjkSubsetter.SubsetToOtf(source, faceIndex: 0, requested, "ChuvadiSubsetTest", isBold: false, isItalic: false, out CjkSubsetReport report);

        // A standalone OpenType font with CFF outlines starts with the 'OTTO' tag.
        ReadU32(otf, 0).Should().Be(OttoTag);

        report.MappedCodePoints.Should().Be(requested.Count);
        report.UnmappedCodePoints.Should().BeEmpty();
        report.KeptGlyphs.Should().BeGreaterThan(1); // .notdef plus at least one real glyph

        // The output's own cmap must resolve every requested character to a real subset glyph.
        OpenTypeCmap.TryRead(otf, out OpenTypeCmap? outputCmap).Should().BeTrue();
        byte[] outputCff = FindCffTable(otf);
        CffLoader loader = new CffLoader(outputCff);
        loader.NumGlyphs.Should().Be(report.KeptGlyphs);

        foreach (int cp in requested)
        {
            int gid = outputCmap!.Lookup(cp);
            gid.Should().BeInRange(1, report.KeptGlyphs - 1, "U+{0:X4} must map into the subset", cp);

            // The glyph the output cmap points at must be a real, loadable outline.
            Action load = () => loader.GetGlyphOutline(gid);
            load.Should().NotThrow();
        }
    }

    [Fact]
    public void SubsetToOtf_RejectsATrueTypeSource()
    {
        byte[] trueType = Fixture("ChuvadiTest-Glyf.ttf");

        Action act = () => CjkSubsetter.SubsetToOtf(
            trueType, faceIndex: 0, new List<int> { 'A' }, "x", isBold: false, isItalic: false, out _);

        act.Should().Throw<InvalidOperationException>().WithMessage("*CFF*");
    }

    [Fact]
    public void SubsetToOtf_ReadsTheRequestedFaceFromACollection()
    {
        // Build a 2-face collection: face 0 = the name-keyed CFF fixture, face 1 = the
        // CID-keyed one. Extracting face 1 and subsetting it must give the exact same
        // output as subsetting the standalone CID font — proving the .ttc face read.
        byte[] cff = Fixture("ChuvadiTest-Cff.otf");
        byte[] cid = Fixture("ChuvadiTest-Cid.otf");
        byte[] collection = BuildCollection(cff, cid);

        List<int> requested = MappedCodePoints(cid, 4);

        byte[] fromCollection = CjkSubsetter.SubsetToOtf(
            collection, faceIndex: 1, requested, "FaceOne", isBold: false, isItalic: false, out CjkSubsetReport colReport);
        byte[] fromStandalone = CjkSubsetter.SubsetToOtf(
            cid, faceIndex: 0, requested, "FaceOne", isBold: false, isItalic: false, out CjkSubsetReport stdReport);

        colReport.FaceCount.Should().Be(2);
        stdReport.FaceCount.Should().Be(1);
        colReport.KeptGlyphs.Should().Be(stdReport.KeptGlyphs);
        fromCollection.Should().Equal(fromStandalone);
    }

    [Fact]
    public void SubsetToOtf_RejectsAnOutOfRangeFaceIndex()
    {
        byte[] collection = BuildCollection(Fixture("ChuvadiTest-Cff.otf"), Fixture("ChuvadiTest-Cid.otf"));

        Action act = () => CjkSubsetter.SubsetToOtf(
            collection, faceIndex: 5, new List<int> { 'A' }, "x", isBold: false, isItalic: false, out _);

        act.Should().Throw<InvalidOperationException>().WithMessage("*out of range*");
    }

    // Assembles a .ttc collection from standalone sfnt faces, rewriting each face's table
    // offsets to absolute (SfntFile.ExtractFace reads table records at absolute offsets).
    private static byte[] BuildCollection(params byte[][] faces)
    {
        int numFonts = faces.Length;
        int[] faceBase = new int[numFonts];
        int total = 12 + (numFonts * 4);
        for (int i = 0; i < numFonts; i++)
        {
            total = (total + 3) & ~3;
            faceBase[i] = total;
            total += faces[i].Length;
        }

        byte[] ttc = new byte[total];
        ttc[0] = (byte)'t';
        ttc[1] = (byte)'t';
        ttc[2] = (byte)'c';
        ttc[3] = (byte)'f';
        WriteU32(ttc, 4, 0x00010000);
        WriteU32(ttc, 8, (uint)numFonts);

        for (int i = 0; i < numFonts; i++)
        {
            WriteU32(ttc, 12 + (i * 4), (uint)faceBase[i]);
            Array.Copy(faces[i], 0, ttc, faceBase[i], faces[i].Length);

            int numTables = (faces[i][4] << 8) | faces[i][5];
            for (int t = 0; t < numTables; t++)
            {
                int rec = faceBase[i] + 12 + (t * 16);
                WriteU32(ttc, rec + 8, ReadU32(ttc, rec + 8) + (uint)faceBase[i]);
            }
        }

        return ttc;
    }

    private static void WriteU32(byte[] b, int o, uint v)
    {
        b[o] = (byte)(v >> 24);
        b[o + 1] = (byte)(v >> 16);
        b[o + 2] = (byte)(v >> 8);
        b[o + 3] = (byte)v;
    }

    // Probes the source cmap over common ranges and returns up to `limit` mapped code points.
    private static List<int> MappedCodePoints(byte[] source, int limit)
    {
        OpenTypeCmap.TryRead(source, out OpenTypeCmap? cmap).Should().BeTrue();
        List<int> found = new List<int>();
        foreach (int cp in CandidateCodePoints())
        {
            if (cmap!.Lookup(cp) > 0)
            {
                found.Add(cp);
                if (found.Count >= limit)
                {
                    break;
                }
            }
        }

        return found;
    }

    private static IEnumerable<int> CandidateCodePoints()
    {
        for (int cp = 0x20; cp <= 0x7E; cp++)
        {
            yield return cp; // ASCII
        }

        for (int cp = 0x4E00; cp <= 0x4E80; cp++)
        {
            yield return cp; // CJK unified ideographs (if present)
        }
    }

    private static byte[] FindCffTable(byte[] sfnt)
    {
        int numTables = (sfnt[4] << 8) | sfnt[5];
        for (int i = 0; i < numTables; i++)
        {
            int record = 12 + (i * 16);
            if (sfnt[record] == (byte)'C' && sfnt[record + 1] == (byte)'F'
                && sfnt[record + 2] == (byte)'F' && sfnt[record + 3] == (byte)' ')
            {
                int offset = (int)ReadU32(sfnt, record + 8);
                int length = (int)ReadU32(sfnt, record + 12);
                byte[] cff = new byte[length];
                Array.Copy(sfnt, offset, cff, 0, length);
                return cff;
            }
        }

        throw new InvalidOperationException("output has no CFF table");
    }

    private static uint ReadU32(byte[] b, int o) =>
        (uint)((b[o] << 24) | (b[o + 1] << 16) | (b[o + 2] << 8) | b[o + 3]);
}
