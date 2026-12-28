// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §9.7.4.2 (CIDToGIDMap), §9.10.3 (ToUnicode)
// PHASE: 3.38.0 (D-1050) — codes beyond a font's own glyph ids: a glyph again for
//        other text, and several glyphs as one.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Chuvadi.Pdf.Fonts.Rendering;
using Chuvadi.Pdf.Graphics;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;
using FluentAssertions;
using Xunit;
using static Chuvadi.Pdf.Authoring.Tests.AuthoringTestKit;

namespace Chuvadi.Pdf.Authoring.Tests;

public sealed class ExtraGlyph3380Tests
{
    [Theory]
    [InlineData("ChuvadiTest-Glyf.ttf")]
    [InlineData("ChuvadiTest-Cff.otf")]
    [InlineData("ChuvadiTest-Cid.otf")]
    public void AnExtraCode_DrawsItsParts_WithItsOwnWidthAndText(string file)
    {
        FontFace face = FontFace.Load(Font(file));
        int gidA = face.GetGlyphIndex('A');
        int gidH = face.GetGlyphIndex('H');
        int first = FontEmbedder.GlyphCount(face);
        Dictionary<int, ExtraGlyph> extra = new Dictionary<int, ExtraGlyph>
        {
            [first] = new ExtraGlyph(new[] { new ExtraGlyphPart(gidA, 0, 0) }, face.GetAdvanceWidth(gidA), "a"),
            [first + 1] = new ExtraGlyph(
                new[] { new ExtraGlyphPart(gidA, 0, 0), new ExtraGlyphPart(gidH, 700, 100) }, 1500, "AH!"),
        };

        int id = 1;
        IReadOnlyList<PdfIndirectObject> objects = FontEmbedder.Build(
            face, new[] { (int)'A' }, new Dictionary<int, string>(), "Test", () => new PdfObjectId(id++, 0), Array.Empty<int>(), extra).Objects;

        (GlyphOutline again, GlyphOutline both) = Outlines(objects, first);
        GlyphOutline a = Original(face, gidA);
        GlyphOutline h = Original(face, gidH);
        double scale = 1000.0 / face.UnitsPerEm;
        Corners(again).Should().Be(Corners(a), "the same glyph again");
        (double X1, double Y1, double X2, double Y2) left = Corners(a);
        (double X1, double Y1, double X2, double Y2) right = Corners(h);
        Corners(both).Should().Be(
            (Math.Min(left.X1, right.X1 + 700), Math.Min(left.Y1, right.Y1 + 100),
                Math.Max(left.X2, right.X2 + 700), Math.Max(left.Y2, right.Y2 + 100)),
            "both glyphs, the second at its offset");
        both.Outline.Segments.Count.Should().Be(a.Outline.Segments.Count + h.Outline.Segments.Count);
        both.Metrics.AdvanceWidth.Should().Be(1500);

        PdfArray widths = Entry<PdfArray>(objects, "W");
        ((PdfInteger)((PdfArray)widths[widths.Count - 1])[0]).Value.Should().Be((int)Math.Round(1500 * scale));
        string[] streams = objects.Select(o => o.Value).OfType<PdfStream>().Select(s => Encoding.Latin1.GetString(s.RawBytes)).ToArray();
        streams.Should().Contain(s => s.Contains($"<{first:X4}> <0061>") && s.Contains($"<{first + 1:X4}> <004100480021>"));
    }

    private static GlyphOutline Original(FontFace face, int gid) => face.IsCff
        ? new CffLoader(CffSubsetter.FindCffTable(face.FontProgram)!).GetGlyphOutline(gid)
        : new FontRenderer(face.FontProgram).GetGlyphOutline(gid);

    private static (GlyphOutline First, GlyphOutline Second) Outlines(IReadOnlyList<PdfIndirectObject> objects, int first)
    {
        PdfStream program = objects.Select(o => o.Value).OfType<PdfStream>()
            .First(s => s.Dictionary.ContainsKey(PdfName.Intern("Length1")) || s.Dictionary.Subtype is not null);
        if (program.Dictionary.Subtype is not null)
        {
            CffLoader cff = new CffLoader(Inflate(program.RawBytes));
            return (cff.GetGlyphOutline(cff.CidToGid[first]), cff.GetGlyphOutline(cff.CidToGid[first + 1]));
        }

        PdfReference reference = Entry<PdfReference>(objects, "CIDToGIDMap");
        byte[] map = Inflate(((PdfStream)objects.Single(o => o.Id == reference.ObjectId).Value).RawBytes);
        FontRenderer trueType = new FontRenderer(program.RawBytes);
        int Glyph(int cid) => (map[2 * cid] << 8) | map[(2 * cid) + 1];
        return (trueType.GetGlyphOutline(Glyph(first)), trueType.GetGlyphOutline(Glyph(first + 1)));
    }

    private static T Entry<T>(IReadOnlyList<PdfIndirectObject> objects, string key)
        where T : PdfPrimitive =>
        objects.Select(o => o.Value).OfType<PdfDictionary>()
            .Select(d => d.TryGetValue(PdfName.Intern(key), out PdfPrimitive? value) ? value as T : null)
            .First(value => value is not null)!;

    private static byte[] Inflate(byte[] data)
    {
        using System.IO.Compression.ZLibStream z = new System.IO.Compression.ZLibStream(
            new System.IO.MemoryStream(data), System.IO.Compression.CompressionMode.Decompress);
        using System.IO.MemoryStream output = new System.IO.MemoryStream();
        z.CopyTo(output);
        return output.ToArray();
    }

    private static (double X1, double Y1, double X2, double Y2) Corners(GlyphOutline glyph)
    {
        List<PointF> points = glyph.Outline.Segments.Where(s => s.Kind != PathSegmentKind.ClosePath)
            .Select(s => s.Kind == PathSegmentKind.CubicBezierTo ? s.P2 : s.P0).ToList();
        return (points.Min(p => p.X), points.Min(p => p.Y), points.Max(p => p.X), points.Max(p => p.Y));
    }
}
