// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.88 (JBIG2) §6.6 (halftone region), §6.7 (pattern dictionary).
// PHASE: 3.37.0 — JBIG2 pattern dictionary + halftone region.

using System.Collections.Generic;
using System.IO;
using Chuvadi.Pdf.Filters.Jbig2;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Filters.Tests;

public sealed class Jbig2HalftoneTests
{
    [Fact]
    public void PatternDictionary_SlicesCollectiveBitmap()
    {
        // Three 2x2 patterns laid out as a 6x2 collective bitmap:
        // pattern0 blank, pattern1 a diagonal, pattern2 solid.
        const int pw = 2;
        const int ph = 2;
        const int grayMax = 2;
        Jbig2Bitmap collective = new Jbig2Bitmap((grayMax + 1) * pw, ph);
        // pattern1 (columns 2-3): diagonal.
        collective.Set(2, 0, 1);
        collective.Set(3, 1, 1);
        // pattern2 (columns 4-5): solid.
        collective.Set(4, 0, 1);
        collective.Set(5, 0, 1);
        collective.Set(4, 1, 1);
        collective.Set(5, 1, 1);

        // AT pixels as PatternDictionary uses them for template 0 (A1 = (-HDPW, 0)).
        TemplatePixel[] at =
        {
            new TemplatePixel(-pw, 0),
            new TemplatePixel(-3, -1),
            new TemplatePixel(2, -2),
            new TemplatePixel(-2, -2),
        };
        byte[] coded = GenericRegion.Encode(collective, 0, at, tpgdon: false);

        MemoryStream segment = new MemoryStream();
        segment.WriteByte(0x00);     // flags: HDMMR 0, HDTEMPLATE 0
        segment.WriteByte(pw);       // HDPW
        segment.WriteByte(ph);       // HDPH
        WriteUInt32(segment, grayMax);
        segment.Write(coded, 0, coded.Length);

        byte[] data = segment.ToArray();
        IReadOnlyList<Jbig2Bitmap> patterns = PatternDictionary.Decode(data, 0, data.Length);

        patterns.Count.Should().Be(3);
        patterns[0].Get(0, 0).Should().Be(0);
        patterns[1].Get(0, 0).Should().Be(1);
        patterns[1].Get(1, 1).Should().Be(1);
        patterns[1].Get(1, 0).Should().Be(0);
        patterns[2].Get(0, 0).Should().Be(1);
        patterns[2].Get(1, 1).Should().Be(1);
    }

    [Fact]
    public void HalftoneRegion_StampsPatternsOnGrid()
    {
        // Two 1x1 patterns (0 and 1), one grayscale bitplane (HBPP = 1), a 2x1 grid.
        // The grid vector HRX = 256 maps grid column n to device x = n, row m to y = m.
        Jbig2Bitmap blank = new Jbig2Bitmap(1, 1);
        Jbig2Bitmap solid = new Jbig2Bitmap(1, 1);
        solid.Set(0, 0, 1);
        List<Jbig2Bitmap> patterns = new List<Jbig2Bitmap> { blank, solid };

        // One plane selects pattern 1 at grid (0,0) and pattern 0 at grid (0,1).
        Jbig2Bitmap plane = new Jbig2Bitmap(2, 1);
        plane.Set(0, 0, 1);
        plane.Set(1, 0, 0);
        byte[] coded = GenericRegion.Encode(plane, 0, GenericRegion.DefaultAt(0), tpgdon: false);

        MemoryStream segment = new MemoryStream();
        WriteUInt32(segment, 4); // region width
        WriteUInt32(segment, 4); // region height
        WriteUInt32(segment, 0); // region X
        WriteUInt32(segment, 0); // region Y
        segment.WriteByte(0);    // external combination operator
        segment.WriteByte(0x00); // halftone flags: MMR 0, template 0, skip 0, comb OR, defpixel 0
        WriteUInt32(segment, 2); // HGW
        WriteUInt32(segment, 1); // HGH
        WriteUInt32(segment, 0); // HGX
        WriteUInt32(segment, 0); // HGY
        WriteUInt16(segment, 256); // HRX -> one device pixel per grid column
        WriteUInt16(segment, 0);   // HRY
        segment.Write(coded, 0, coded.Length);

        byte[] data = segment.ToArray();
        RegionResult result = HalftoneRegion.Decode(data, 0, data.Length, patterns);

        result.Bitmap.Get(0, 0).Should().Be(1); // grid (0,0) -> pattern 1
        result.Bitmap.Get(1, 0).Should().Be(0); // grid (0,1) -> pattern 0
    }

    [Fact]
    public void HalftoneRegion_SinglePattern_StampsEveryCell()
    {
        // One pattern (HBPP = 0, no grayscale planes decoded): every grid cell stamps it.
        Jbig2Bitmap dot = new Jbig2Bitmap(1, 1);
        dot.Set(0, 0, 1);
        List<Jbig2Bitmap> patterns = new List<Jbig2Bitmap> { dot };

        MemoryStream segment = new MemoryStream();
        WriteUInt32(segment, 4);
        WriteUInt32(segment, 4);
        WriteUInt32(segment, 0);
        WriteUInt32(segment, 0);
        segment.WriteByte(0);
        segment.WriteByte(0x00);
        WriteUInt32(segment, 2); // HGW
        WriteUInt32(segment, 2); // HGH
        WriteUInt32(segment, 0);
        WriteUInt32(segment, 0);
        WriteUInt16(segment, 256);
        WriteUInt16(segment, 0);

        byte[] data = segment.ToArray();
        RegionResult result = HalftoneRegion.Decode(data, 0, data.Length, patterns);

        result.Bitmap.Get(0, 0).Should().Be(1);
        result.Bitmap.Get(1, 0).Should().Be(1);
        result.Bitmap.Get(0, 1).Should().Be(1);
        result.Bitmap.Get(1, 1).Should().Be(1);
    }

    [Fact]
    public void DecodeMmrPlanes_DecodesEachPlane_ConsumingEofbAndByteAligning()
    {
        // Two all-white 8x1 T.6 planes. Each is a single vertical-0 "1" bit for the
        // all-white row, then an EOFB (two EOLs), padded to a byte boundary:
        //   bit0 = 1 (V0); bits 1-12 = EOL; bits 13-24 = EOL; bits 25-31 = pad
        //   = 0x80 0x08 0x00 0x80.
        // The second plane is only reached if SkipAfterPlane consumes the EOFB and aligns
        // to the next byte boundary (ITU-T T.88 §6.2.6).
        byte[] stream = { 0x80, 0x08, 0x00, 0x80, 0x80, 0x08, 0x00, 0x80 };

        IReadOnlyList<byte[]> planes = CcittFaxFilter.DecodeMmrPlanes(stream, 0, stream.Length, 8, 1, 2);

        planes.Count.Should().Be(2);
        planes[0].Length.Should().Be(1); // 8 pixels, 1 row, 1-byte stride
        planes[0].Should().OnlyContain(b => b == 0); // all white
        planes[1].Length.Should().Be(1);
        planes[1].Should().OnlyContain(b => b == 0);
    }

    [Fact]
    public void HalftoneRegion_Mmr_DecodesGrayscalePlaneAndStamps()
    {
        // Two 1x1 patterns (pattern 0 solid). One MMR grayscale bitplane (HBPP = 1, from
        // two patterns) over a 2x2 grid: two all-white T.6 rows (V0, V0 = bits "11" ->
        // 0xC0). Every cell decodes to value 0, so pattern 0 (solid) stamps at every cell.
        Jbig2Bitmap solid = new Jbig2Bitmap(1, 1);
        solid.Set(0, 0, 1);
        Jbig2Bitmap blank = new Jbig2Bitmap(1, 1);
        List<Jbig2Bitmap> patterns = new List<Jbig2Bitmap> { solid, blank };

        MemoryStream segment = new MemoryStream();
        WriteUInt32(segment, 2); // region width
        WriteUInt32(segment, 2); // region height
        WriteUInt32(segment, 0); // region X
        WriteUInt32(segment, 0); // region Y
        segment.WriteByte(0);    // external combination operator
        segment.WriteByte(0x01); // halftone flags: MMR 1, template 0, skip 0, comb OR, defpixel 0
        WriteUInt32(segment, 2); // HGW
        WriteUInt32(segment, 2); // HGH
        WriteUInt32(segment, 0); // HGX
        WriteUInt32(segment, 0); // HGY
        WriteUInt16(segment, 256); // HRX -> one device pixel per grid column
        WriteUInt16(segment, 0);   // HRY
        segment.WriteByte(0xC0);   // MMR: two all-white rows (V0, V0)

        byte[] data = segment.ToArray();
        RegionResult result = HalftoneRegion.Decode(data, 0, data.Length, patterns);

        result.Bitmap.Get(0, 0).Should().Be(1);
        result.Bitmap.Get(1, 0).Should().Be(1);
        result.Bitmap.Get(0, 1).Should().Be(1);
        result.Bitmap.Get(1, 1).Should().Be(1);
    }

    private static void WriteUInt32(Stream stream, uint value)
    {
        stream.WriteByte((byte)(value >> 24));
        stream.WriteByte((byte)(value >> 16));
        stream.WriteByte((byte)(value >> 8));
        stream.WriteByte((byte)value);
    }

    private static void WriteUInt16(Stream stream, int value)
    {
        stream.WriteByte((byte)(value >> 8));
        stream.WriteByte((byte)(value & 0xFF));
    }
}
