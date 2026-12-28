// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §9.9 (embedded font programs); XML 1.0 §2.2 (characters)
// PHASE: 3.38.0 (D-1074, D-1086) — SVG shows an embedded Type 1 font, leaves out the
//        characters that XML does not allow, and draws the glyphs of a simple TrueType
//        font that its text would not show.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Fonts.Rendering;
using Chuvadi.Pdf.Graphics;
using Chuvadi.Pdf.Primitives;
using Chuvadi.Pdf.Rendering.DisplayList;
using FluentAssertions;
using Xunit;
using PathSegment = Chuvadi.Pdf.Graphics.PathSegment;

namespace Chuvadi.Pdf.Svg.Tests;

public sealed class SvgType1Fonts3380Tests
{
    private static readonly Regex FontFace = new(
        "font-family:\"([^\"]+)\";src:url\\(data:font/opentype;base64,([^)]*)\\)", RegexOptions.CultureInvariant);

    // Glyphs: a square of 400 units, a triangle, and a bar.
    private static readonly byte[] Square = Glyph(600, "100 0 rmoveto 400 0 rlineto 0 400 rlineto -400 0 rlineto closepath");
    private static readonly byte[] Triangle = Glyph(500, "50 0 rmoveto 400 0 rlineto -200 700 rlineto closepath");
    private static readonly byte[] Bar = Glyph(300, "0 500 rmoveto 200 0 rlineto 0 50 rlineto -200 0 rlineto closepath");
    private static readonly byte[] Curve = Glyph(700, "100 0 rmoveto 1 3 div 200 100 0 300 -200 rrcurveto 0 -100 rlineto closepath");

    // ── The font ──────────────────────────────────────────────────────────

    [Fact]
    public void ATypeOneFont_IsEmbeddedWithItsOwnGlyphs()
    {
        byte[] pdf = Page("BT /F1 20 Tf 50 100 Td (AB C) Tj ET", Font("Test", Program(("A", Square), ("B", Triangle), ("C", Curve))));

        string svg = Render(pdf, out List<PdfWarning> warnings);

        warnings.Should().BeEmpty();
        (string family, FontRenderer font) = Fonts(svg).Should().ContainSingle().Which;
        XElement text = Texts(svg).Should().ContainSingle().Which;
        text.Value.Should().Be("AB C");
        ((string?)text.Attribute("font-family")).Should().StartWith("\"" + family + "\"");

        RectangleF square = Bounds(font, 'A');
        (square.X, square.Y, square.Width, square.Height).Should().Be((100.0, 0.0, 400.0, 400.0));
        Bounds(font, 'B').Height.Should().Be(700);
        font.GetGlyphOutline(font.GetGlyphIndexUnicode('A')).Metrics.AdvanceWidth.Should().Be(600);

        // A third of a unit is kept.
        PathSegment curve = font.GetGlyphOutline(font.GetGlyphIndexUnicode('C')).Outline.Segments.Single(s => s.Kind == PathSegmentKind.CubicBezierTo);
        curve.P0.X.Should().BeApproximately(100.3333, 0.0002);
    }

    [Fact]
    public void AnAccentedLetterMadeOfTwoGlyphs_IsOneGlyph()
    {
        // seac: the accent's side bearing, where it goes, and the two letters.
        byte[] accented = Glyph(600, "0 150 200 65 194 seac");
        byte[] pdf = Page("BT /F1 20 Tf 50 100 Td (Z) Tj ET",
            Font("Test", Program(("A", Square), ("acute", Bar), ("Aacute", accented)), "/Encoding<</Type/Encoding/Differences[90/Aacute]>>"));

        FontRenderer font = Fonts(Render(pdf, out _)).Should().ContainSingle().Which.Font;

        RectangleF bounds = Bounds(font, 'Á');
        bounds.X.Should().Be(100);
        bounds.Top.Should().Be(750, "the bar at 500 to 550 is raised by 200");
    }

    [Fact]
    public void AProgramWithAnotherEm_KeepsItsUnits()
    {
        byte[] program = Program("[0.00048828125 0 0 0.00048828125 0 0]", ("A", Square));

        FontRenderer font = Fonts(Render(Page("BT /F1 20 Tf 50 100 Td (A) Tj ET", Font("Test", program)), out _)).Should().ContainSingle().Which.Font;

        font.UnitsPerEm.Should().Be(2048);
        Bounds(font, 'A').Width.Should().Be(400);
    }

    // The browser makes text of a bold style bolder unless the font says it is bold.
    [Theory]
    [InlineData("Test-Medium", 160, true)]
    [InlineData("Test-Bold", 80, true)]
    [InlineData("Test", 80, false)]
    public void TheFontSaysWhetherItIsBold_AsTheTextDoes(string name, int stem, bool bold)
    {
        string svg = Render(Page("BT /F1 20 Tf 50 100 Td (A) Tj ET", Font(name, Program(("A", Square)), string.Empty, "/StemV " + stem.ToString(CultureInfo.InvariantCulture))), out _);

        ((string?)Texts(svg).Single().Attribute("font-weight") == "bold").Should().Be(bold);
        byte[] font = Convert.FromBase64String(FontFace.Match(svg).Groups[2].Value);
        ((font[Table(font, "head") + 45] & 1) == 1).Should().Be(bold);
    }

    // Two subsets of one font on a page have the same name and other glyphs.
    [Fact]
    public void TwoFontsWithOneName_EachDrawTheirOwn()
    {
        byte[] pdf = Page("BT /F1 20 Tf 50 100 Td (A) Tj /F2 20 Tf (A) Tj ET",
            Font("ABCDEF+Test", Program(("A", Square))), Font("GHIJKL+Test", Program(("A", Triangle))));

        string svg = Render(pdf, out _);

        List<(string Family, FontRenderer Font)> fonts = Fonts(svg);
        fonts.Should().HaveCount(2);
        double[] heights = Texts(svg).Select(t => Bounds(fonts.Single(f => ((string)t.Attribute("font-family")!).Contains("\"" + f.Family + "\"", StringComparison.Ordinal)).Font, 'A').Height).ToArray();
        heights.Should().Equal(400, 700);
    }

    // One glyph for three letters: a text element can only show the letters.
    [Fact]
    public void ALigature_IsDrawnByItsOutlineAndKeepsItsLetters()
    {
        byte[] pdf = Page("BT /F1 20 Tf 50 100 Td (A) Tj ET", Font("Test", Program(("A", Triangle)), "/ToUnicode 20 0 R"), null, ToUnicode("<41> <006600660069>"));

        string svg = Render(pdf, out _);

        XElement text = Texts(svg).Should().ContainSingle().Which;
        text.Value.Should().Be("ffi");
        ((string?)text.Attribute("fill-opacity")).Should().Be("0");
        Glyphs(svg).Should().Be(1);
    }

    // The display list adds a space where the PDF leaves a gap. It is text only: the
    // font can have any glyph, here a bar, under the number of a space.
    [Theory]
    [InlineData("<006600660069>", " ffi", 1)]
    [InlineData("<0041>", " A", 0)]
    public void TheSpaceAddedForAGap_IsNotDrawn(string text, string shown, int outlines)
    {
        byte[] pdf = Page("BT /F1 20 Tf 50 100 Td [(B) -500 (A)] TJ ET",
            Font("Test", Program(("A", Triangle), ("B", Square), ("space", Bar)), "/ToUnicode 20 0 R"), null, ToUnicode("<41> " + text, "<42> <0042>"));

        string svg = Render(pdf, out _);

        Texts(svg).Select(t => t.Value).Should().Equal("B", shown);
        Glyphs(svg).Should().Be(outlines);
    }

    [Fact]
    public void AProgramThatCannotBeRead_IsLeftToAnotherFont()
    {
        string svg = Render(Page("BT /F1 20 Tf 50 100 Td (A) Tj ET", Font("Test", Encoding.Latin1.GetBytes("%!PS-AdobeFont-1.0: Test\n"))), out _);

        Fonts(svg).Should().BeEmpty();
        Texts(svg).Should().ContainSingle().Which.Value.Should().Be("A");
    }

    // ── U+FFFE and U+FFFF ─────────────────────────────────────────────────

    [Theory]
    [InlineData("FFFF")]
    [InlineData("FFFE")]
    public void ACharacterXmlDoesNotAllow_IsLeftOutAndItsGlyphDrawn(string character)
    {
        byte[] pdf = Page("BT /F1 20 Tf 50 100 Td (ABA) Tj ET BT /F1 20 Tf 50 60 Td (B) Tj ET",
            Font("Test", Program(("A", Square), ("B", Triangle)), "/ToUnicode 20 0 R"), null, ToUnicode("<41> <0041>", "<42> <" + character + ">"));

        string svg = Render(pdf, out List<PdfWarning> warnings);

        // XElement.Parse, in Texts, fails on such a character.
        Texts(svg).Should().ContainSingle().Which.Value.Should().Be("AA");
        ((string)Texts(svg).Single().Attribute("x")!).Split(' ').Should().HaveCount(2).And.EndWith("22", "the second A stays where it was");
        Glyphs(svg).Should().Be(2);

        PdfWarning warning = warnings.Should().ContainSingle().Which;
        warning.Kind.Should().Be(PdfWarningKind.CharacterLeftOut);
        warning.PageNumber.Should().Be(1);
        warning.Reason.Should().StartWith("2 of the page's characters").And.Contain("(62, 100), (50, 60)");
    }

    [Fact]
    public void ACharacterXmlDoesNotAllow_StaysInTheTextOfThePage()
    {
        byte[] pdf = Page("BT /F1 20 Tf 50 100 Td (AB) Tj ET", Font("Test", Program(("A", Square), ("B", Triangle)), "/ToUnicode 20 0 R"), null, ToUnicode("<41> <0041>", "<42> <FFFF>"));
        using PdfDocument document = PdfDocument.Open(new MemoryStream(pdf));

        document.GetTextRuns(0).Should().ContainSingle().Which.Unicode.Should().Be("A\uFFFF");
    }

    [Theory]
    [InlineData("FFFF")]
    [InlineData("FFFE")]
    public void InAFontThatIsNotEmbedded_ItsGlyphIsDrawnFromTheOneThatStandsIn(string character)
    {
        byte[] pdf = Page("BT /F1 20 Tf 50 100 Td (ABC) Tj ET", "/Type/Font/Subtype/Type1/BaseFont/Helvetica/Encoding/WinAnsiEncoding/ToUnicode 20 0 R", null,
            ToUnicode("<41> <" + character + ">", "<42> <0042>", "<43> <0043>"));

        string svg = Render(pdf, out List<PdfWarning> warnings);

        Texts(svg).Should().ContainSingle().Which.Value.Should().Be("BC");
        XElement drawn = XElement.Parse(svg).Descendants().Should().ContainSingle(e => e.Name.LocalName == "path").Which;
        ((string)drawn.Attribute("d")!).Count(char.IsLetter).Should().Be(
            RenderableFont.Default().GetGlyphPath('A').Segments.Count, "it is Helvetica's A, as the raster renderer draws");

        PdfWarning warning = warnings.Should().ContainSingle(w => w.Kind == PdfWarningKind.CharacterLeftOut).Which;
        warning.Reason.Should().Contain("Glyphs drawn: (50, 100).").And.NotContain("Not drawn");
    }

    [Fact]
    public void WhenNoFontHasItsGlyph_TheWarningSaysItIsNotDrawn()
    {
        byte[] pdf = Page("BT /F1 20 Tf 50 100 Td (AB) Tj ET BT /F1 20 Tf 50 60 Td (C) Tj ET",
            "/Type/Font/Subtype/Type1/BaseFont/Helvetica/Encoding<</Type/Encoding/BaseEncoding/WinAnsiEncoding/Differences[65/nosuchglyph]>>/ToUnicode 20 0 R", null,
            ToUnicode("<41> <FFFF>", "<42> <0042>", "<43> <FFFF>"));

        string svg = Render(pdf, out List<PdfWarning> warnings);

        Texts(svg).Should().ContainSingle().Which.Value.Should().Be("B");
        Glyphs(svg).Should().Be(1);
        warnings.Should().ContainSingle(w => w.Kind == PdfWarningKind.CharacterLeftOut).Which
            .Reason.Should().Contain("Glyphs drawn: (50, 60).").And.Contain("Not drawn, because the font has no glyph for them: (50, 100).");
    }

    [Fact]
    public void TextUsedAsAClip_TakesTheGlyphTheEncodingNames()
    {
        const string Font = "/Type/Font/Subtype/Type1/BaseFont/Helvetica/Encoding/WinAnsiEncoding";
        const string Content = "q BT 7 Tr /F1 20 Tf 50 100 Td (A) Tj ET 0 0 400 400 re f Q";

        string Clip(string svg) => (string)XElement.Parse(svg).Descendants().Where(e => e.Name.LocalName == "clipPath").Elements().Last().Attribute("d")!;

        string plain = Clip(Render(Page(Content, Font, null, string.Empty), out _));
        string other = Clip(Render(Page(Content, Font + "/ToUnicode 20 0 R", null, ToUnicode("<41> <0042>")), out _));

        other.Should().Be(plain, "ToUnicode is for extraction");
    }

    // ── Simple TrueType fonts ─────────────────────────────────────────────

    // The test font has A, B, H, W, f, i and x, and an "fi" ligature.
    [Theory]
    [InlineData("0042", "AB", 0)]
    [InlineData("093F", "A\u093F", 2)] // a vowel sign, already in its place
    [InlineData("0915094D0937", "A\u0915\u094D\u0937", 2)] // a conjunct
    [InlineData("0915", "A\u0915", 0)] // a letter on its own, which the SVG's font maps to the glyph
    [InlineData("00660069", "Afi", 0)] // a Latin ligature, shown as its letters
    [InlineData("0066006C", "Afl", 2)] // one whose letters the font has not
    public void ATrueTypeGlyphTheTextWouldNotShow_IsDrawnByItsOutline(string character, string text, int outlines)
    {
        byte[] program = File.ReadAllBytes(System.IO.Path.Combine(AppContext.BaseDirectory, "fixtures", "ChuvadiTest-Glyf.ttf"));
        string font = "/Type/Font/Subtype/TrueType/BaseFont/ChuvadiTest/FirstChar 65/LastChar 66/Widths[600 600]/Encoding/WinAnsiEncoding/ToUnicode 20 0 R"
            + "/FontDescriptor<</Type/FontDescriptor/FontName/ChuvadiTest/Flags 32/ItalicAngle 0/Ascent 800/Descent -200/CapHeight 700/StemV 80/FontBBox[0 -200 1000 800]/FontFile2 %PROGRAM%>>";

        string svg = Render(Page("BT /F1 20 Tf 50 100 Td (AB) Tj ET", (font, program), null, ToUnicode("<41> <0041>", "<42> <" + character + ">")), out _);

        XElement element = Texts(svg).Should().ContainSingle().Which;
        element.Value.Should().Be(text);
        ((string?)element.Attribute("fill-opacity")).Should().Be(outlines > 0 ? "0" : null);
        Glyphs(svg).Should().Be(outlines);
    }

    // ── Helpers ───────────────────────────────────────────────────────────

    private static string Render(byte[] pdf, out List<PdfWarning> warnings)
    {
        List<PdfWarning> reported = new List<PdfWarning>();
        using PdfDocument document = PdfDocument.Open(new MemoryStream(pdf), new PdfOpenOptions { OnWarning = reported.Add });
        warnings = reported;
        return new SvgRenderer().RenderPage(document, 0);
    }

    private static List<(string Family, FontRenderer Font)> Fonts(string svg) => FontFace.Matches(svg)
        .Select(m => (m.Groups[1].Value, new FontRenderer(Convert.FromBase64String(m.Groups[2].Value)))).ToList();

    private static List<XElement> Texts(string svg) => XElement.Parse(svg).Descendants().Where(e => e.Name.LocalName == "text").ToList();

    private static int Glyphs(string svg) => XElement.Parse(svg).Descendants().Count(e => e.Name.LocalName == "path");

    private static RectangleF Bounds(FontRenderer font, char character)
    {
        int glyph = font.GetGlyphIndexUnicode(character);
        glyph.Should().BeGreaterThan(0);
        return font.GetGlyphOutline(glyph).Outline.EndpointBounds();
    }

    private static int Table(byte[] font, string tag)
    {
        for (int entry = 12; ; entry += 16)
        {
            if (Encoding.ASCII.GetString(font, entry, 4) == tag)
            {
                return (font[entry + 8] << 24) | (font[entry + 9] << 16) | (font[entry + 10] << 8) | font[entry + 11];
            }
        }
    }

    // A font dictionary whose descriptor's program is put in place of "%PROGRAM%".
    private static (string Entries, byte[] Program) Font(string name, byte[] program, string entries = "", string descriptor = "/StemV 80") =>
        ("/Type/Font/Subtype/Type1/BaseFont/" + name + "/FirstChar 65/LastChar 67/Widths[600 500 700]" + entries
            + "/FontDescriptor<</Type/FontDescriptor/FontName/" + name + "/Flags 4/ItalicAngle 0/Ascent 700/Descent 0/CapHeight 700/FontBBox[0 0 1000 1000]" + descriptor + "/FontFile %PROGRAM%>>", program);

    private static string ToUnicode(params string[] pairs) =>
        "/CIDInit /ProcSet findresource begin 12 dict begin begincmap /CMapName /T def 1 begincodespacerange <00> <FF> endcodespacerange "
        + pairs.Length.ToString(CultureInfo.InvariantCulture) + " beginbfchar " + string.Join(" ", pairs) + " endbfchar endcmap CMapName currentdict /CMap defineresource pop end end";

    private static byte[] Page(string content, string font, (string Entries, byte[] Program)? second, string toUnicode) =>
        Page(content, (font, Array.Empty<byte>()), second, toUnicode);

    // Objects 5 and 6 are the fonts, 7 and 8 their programs, 20 a ToUnicode CMap.
    private static byte[] Page(string content, (string Entries, byte[] Program) font, (string Entries, byte[] Program)? second = null, string toUnicode = "")
    {
        List<(int Number, byte[] Body)> objects = new List<(int, byte[])>
        {
            (1, Bytes("<</Type/Catalog/Pages 2 0 R>>")),
            (2, Bytes("<</Type/Pages/Kids[3 0 R]/Count 1>>")),
            (3, Bytes("<</Type/Page/Parent 2 0 R/MediaBox[0 0 400 400]/Contents 4 0 R/Resources<</Font<</F1 5 0 R/F2 6 0 R>>>>>>")),
            (4, Stream(Bytes(content))),
            (5, Bytes("<<" + font.Entries.Replace("%PROGRAM%", "7 0 R", StringComparison.Ordinal) + ">>")),
            (6, Bytes("<<" + (second ?? font).Entries.Replace("%PROGRAM%", "8 0 R", StringComparison.Ordinal) + ">>")),
            (7, Stream(font.Program)),
            (8, Stream((second ?? font).Program)),
            (20, Stream(Bytes(toUnicode))),
        };

        using MemoryStream pdf = new MemoryStream();
        pdf.Write(Bytes("%PDF-1.7\n"));
        Dictionary<int, long> offsets = new Dictionary<int, long>();
        foreach ((int number, byte[] body) in objects)
        {
            offsets[number] = pdf.Position;
            pdf.Write(Bytes(number.ToString(CultureInfo.InvariantCulture) + " 0 obj\n"));
            pdf.Write(body);
            pdf.Write(Bytes("\nendobj\n"));
        }

        long xref = pdf.Position;
        pdf.Write(Bytes("xref\n0 21\n0000000000 65535 f \n"));
        for (int number = 1; number <= 20; number++)
        {
            pdf.Write(Bytes(offsets.TryGetValue(number, out long offset)
                ? offset.ToString("D10", CultureInfo.InvariantCulture) + " 00000 n \n"
                : "0000000000 00000 f \n"));
        }

        pdf.Write(Bytes("trailer\n<</Size 21/Root 1 0 R>>\nstartxref\n" + xref.ToString(CultureInfo.InvariantCulture) + "\n%%EOF\n"));
        return pdf.ToArray();
    }

    private static byte[] Stream(byte[] data) =>
        Bytes("<</Length " + data.Length.ToString(CultureInfo.InvariantCulture) + ">>\nstream\n").Concat(data).Concat(Bytes("\nendstream")).ToArray();

    private static byte[] Bytes(string text) => Encoding.Latin1.GetBytes(text);

    // A Type 1 charstring from its operators' names.
    private static byte[] Glyph(int width, string operators)
    {
        List<byte> output = new List<byte>();
        foreach (string token in ("0 " + width.ToString(CultureInfo.InvariantCulture) + " hsbw " + operators + " endchar").Split(' '))
        {
            byte[]? op = token switch
            {
                "hsbw" => new byte[] { 13 },
                "rmoveto" => new byte[] { 21 },
                "rlineto" => new byte[] { 5 },
                "rrcurveto" => new byte[] { 8 },
                "closepath" => new byte[] { 9 },
                "endchar" => new byte[] { 14 },
                "div" => new byte[] { 12, 12 },
                "seac" => new byte[] { 12, 6 },
                _ => null,
            };
            if (op is not null)
            {
                output.AddRange(op);
                continue;
            }

            int value = int.Parse(token, CultureInfo.InvariantCulture);
            output.Add(255);
            output.Add((byte)(value >> 24));
            output.Add((byte)(value >> 16));
            output.Add((byte)(value >> 8));
            output.Add((byte)value);
        }

        return output.ToArray();
    }

    private static byte[] Program(params (string Name, byte[] CharString)[] glyphs) => Program("[0.001 0 0 0.001 0 0]", glyphs);

    private static byte[] Program(string matrix, params (string Name, byte[] CharString)[] glyphs)
    {
        List<byte> hidden = new List<byte>(Bytes("dup /Private 8 dict dup begin /lenIV 4 def\n/CharStrings "
            + glyphs.Length.ToString(CultureInfo.InvariantCulture) + " dict dup begin\n"));
        foreach ((string name, byte[] charString) in glyphs)
        {
            byte[] encrypted = Encrypt(charString, 4330);
            hidden.AddRange(Bytes("/" + name + " " + encrypted.Length.ToString(CultureInfo.InvariantCulture) + " RD "));
            hidden.AddRange(encrypted);
            hidden.AddRange(Bytes(" ND\n"));
        }

        hidden.AddRange(Bytes("end\nend\n"));
        return Bytes("%!PS-AdobeFont-1.0: Test\n/FontMatrix " + matrix + " readonly def\n/Encoding StandardEncoding def\ncurrentfile eexec\n")
            .Concat(Encrypt(hidden.ToArray(), 55665)).ToArray();
    }

    // Type 1 encryption with four leading bytes (lenIV 4).
    private static byte[] Encrypt(byte[] plain, ushort key)
    {
        byte[] input = new byte[] { 0xF1, 0xF2, 0xF3, 0xF4 }.Concat(plain).ToArray();
        for (int i = 0; i < input.Length; i++)
        {
            input[i] = (byte)(input[i] ^ (key >> 8));
            key = (ushort)(((input[i] + key) * 52845) + 22719);
        }

        return input;
    }
}
