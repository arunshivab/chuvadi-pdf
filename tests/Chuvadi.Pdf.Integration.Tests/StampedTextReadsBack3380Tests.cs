// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §9.10.3 (ToUnicode), §14.9.4 (replacement text)
// PHASE: 3.38.0 (D-1036) — text stamped on a page is copied, searched and
//        extracted exactly as it was given, whatever glyphs the font draws it with.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Chuvadi.Pdf.Authoring;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Graphics;
using Chuvadi.Pdf.Operations;
using Chuvadi.Pdf.Rendering.DisplayList;
using Chuvadi.Pdf.Svg;
using Chuvadi.Pdf.Text;
using Chuvadi.Pdf.Watermark;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Integration.Tests;

public sealed class StampedTextReadsBack3380Tests
{
    public static IEnumerable<object[]> Labels() => new[]
    {
        // Contextual forms: the font draws another hyphen, colon, bracket or
        // arrow beside capitals and digits.
        "BATES-000123", "AB-CD-0001", "2026-12-27", "27-12-2026", "12:30:05", "A(1)", "[X] {Y}", "A*B", "10x20",
        "-> <- => --> <-> !=", "a@B", "Page 5 - 12",

        // Letters beside a drawn form of themselves: the same glyph, other text.
        "- A-A - a-a", "(a) (A) (1)",

        // Decomposed and composed letters.
        "e\u0301 \u00e9", "A\u030A", "q\u0323\u0307",

        // Characters that share a glyph.
        "a\u00A0b c", "a\u00ADb-c",

        // Indic clusters: conjuncts, reordered and split vowels.
        "சுவடி", "பக்கம் 5", "மொழி", "ஸ்ரீ க்ஷ", "கொ கௌ", "கோப்பு-12", "पृष्ठ ५", "श्री क्ष", "हिन्दी", "द्वितीय", "र्क कि",
        "পৃষ্ঠা", "శ్రీ క్ష", "ಶ್ರೀ", "ന്റെ ശ്രീ", "પૃષ્ઠ", "ਪੰਨਾ", "ପୃଷ୍ଠା",

        // Emoji sequences, and characters no bundled face can draw.
        "\u2705 ok", "\U0001F44D\U0001F3FD", "\U0001F468\u200D\U0001F469\u200D\U0001F467", "\U0001F1EE\U0001F1F3", "1\uFE0F\u20E3", "日本 1",
        "العربية", "Ref العربية 5",

        // Characters with no shape of their own.
        "a\u200Bb", "a\u200Cb", "a\u200Db",

        // A letter or sign drawn from parts that have no code point.
        "x\u219Ax", "\u226E \u2249",
    }.Select(label => new object[] { label });

    [Theory]
    [MemberData(nameof(Labels))]
    public void Stamp_ReadsBackAsGiven(string label)
    {
        ArgumentNullException.ThrowIfNull(label);
        using PdfDocument source = RotatedPages.OpenUpright((900, 200));
        using MemoryStream output = new MemoryStream();
        TextStamper.Apply(output, source, Escape(label), new TextStampOptions { Anchor = StampAnchor.TopLeft });

        Read(output.ToArray()).Should().Be(label);
    }

    [Fact]
    public void EveryPairOfPrintableAsciiCharacters_ReadsBackAsGiven()
    {
        char[] ascii = Enumerable.Range(33, 94).Select(c => (char)c).ToArray();
        string[] lines = ascii
            .Select(a => string.Join(' ', ascii.Select(b => string.Concat(a, b))))
            .ToArray();

        PdfDocumentBuilder builder = PdfDocumentBuilder.Create();
        foreach (string _ in lines)
        {
            builder.AddPage(new PageSize(3000, 100));
        }

        using PdfDocument source = PdfDocument.Open(new MemoryStream(builder.ToByteArray()));
        StampPipeline pipeline = new StampPipeline(source);
        for (int i = 0; i < lines.Length; i++)
        {
            pipeline.AddTextStamp(Escape(lines[i]), new TextStampOptions
            {
                Anchor = StampAnchor.TopLeft,
                PageIndices = new[] { i },
            });
        }

        using MemoryStream output = new MemoryStream();
        pipeline.Write(output);
        byte[] stamped = output.ToArray();

        Enumerable.Range(0, lines.Length).Select(i => Read(stamped, i)).Should().Equal(lines);
    }

    [Theory]
    [InlineData("BATES-000123", "BATES-000123")]
    [InlineData("Filed 2026-12-27 (A)", "2026-12-27")]
    [InlineData("Filed 2026-12-27 (A)", "filed 2026")]
    [InlineData("மொழி பக்கம் 5", "பக்கம்")]
    [InlineData("REF-0042 (மொழி)", "மொழி")]
    [InlineData("REF-0042 (மொழி)", "0042 (மொழி)")]
    [InlineData("हिन्दी Page 7", "हिन्दी page")]
    public async Task Stamp_IsFoundBySearch(string label, string query)
    {
        using PdfDocument source = RotatedPages.OpenUpright((900, 200));
        using MemoryStream output = new MemoryStream();
        TextStamper.Apply(output, source, label, new TextStampOptions { Anchor = StampAnchor.TopLeft });

        using PdfDocument stamped = PdfDocument.Open(new MemoryStream(output.ToArray()));
        List<SearchMatch> matches = new List<SearchMatch>();
        await foreach (SearchMatch match in DocumentSearch.SearchAsync(stamped, query, new SearchOptions()))
        {
            matches.Add(match);
        }

        matches.Should().ContainSingle();
    }

    // A reader that does not know /ActualText puts together the text of each code
    // shown, in order (D-1050).
    [Theory]
    [MemberData(nameof(Labels))]
    public void Stamp_ReadsBackAsGiven_WithoutActualText(string label)
    {
        ArgumentNullException.ThrowIfNull(label);
        using PdfDocument source = RotatedPages.OpenUpright((900, 200));
        using MemoryStream output = new MemoryStream();
        TextStamper.Apply(output, source, Escape(label), new TextStampOptions { Anchor = StampAnchor.TopLeft });

        using PdfDocument stamped = PdfDocument.Open(new MemoryStream(output.ToArray()));
        string.Concat(DisplayListBuilder.Build(stamped, 0).OfType<TextOp>().SelectMany(op => op.Glyphs).Select(glyph => glyph.Unicode))
            .Should().Be(label);
    }

    // No bundled face has Arabic: each letter is drawn as the same box. They stand
    // from right to left, where a reader that goes by position looks for them.
    [Fact]
    public void Stamp_OfUncoveredArabic_StandsFromTheRight()
    {
        using PdfDocument source = RotatedPages.OpenUpright((900, 200));
        using MemoryStream output = new MemoryStream();
        TextStamper.Apply(output, source, "العربية", new TextStampOptions { Anchor = StampAnchor.TopLeft });

        using PdfDocument stamped = PdfDocument.Open(new MemoryStream(output.ToArray()));
        DisplayListBuilder.Build(stamped, 0).OfType<TextOp>()
            .SelectMany(op => op.Glyphs.Select(glyph => op.Transform.Apply(glyph.X, 0).X))
            .Should().BeInDescendingOrder().And.HaveCount(7);
    }

    // A conjunct drawn from parts that stand apart ends where its width says, so
    // no reader finds a gap inside the word.
    [Theory]
    [InlineData("ଓଡ଼ିଆ")]
    [InlineData("পৃষ্ঠা")]
    public void Stamp_OfAConjunct_LeavesNoGapInTheWord(string label)
    {
        using PdfDocument source = RotatedPages.OpenUpright((900, 200));
        using MemoryStream output = new MemoryStream();
        TextStamper.Apply(output, source, label, new TextStampOptions { Anchor = StampAnchor.TopLeft, FontSize = 100 });

        using PdfDocument stamped = PdfDocument.Open(new MemoryStream(output.ToArray()));
        List<(double Start, double End)> glyphs = DisplayListBuilder.Build(stamped, 0).OfType<TextOp>()
            .SelectMany(op => op.Glyphs.Select(glyph => (op.Transform.Apply(glyph.X, 0).X, op.Transform.Apply(glyph.X + glyph.Advance, 0).X)))
            .ToList();
        for (int i = 1; i < glyphs.Count; i++)
        {
            glyphs[i].Start.Should().BeApproximately(glyphs[i - 1].End, 1, "one letter starts where the last one ends");
        }

        new TextExtractor(stamped.Objects, ExtractionStrategy.Layout).ExtractText(stamped.Pages[0]).Trim().Should().Be(label);
    }

    // An SVG text element cannot show a glyph that stands for a whole cluster, and
    // a browser rearranges vowel signs: such a run is drawn by its outlines, with
    // its text kept to select.
    [Theory]
    [InlineData("கா")]
    [InlineData("மொழி")]
    [InlineData("हिन्दी")]
    [InlineData("পৃষ্ঠা")]
    public void Stamp_InSvg_IsDrawnByItsOutlines(string label)
    {
        string svg = StampedSvg(label);

        svg.Should().MatchRegex("<text [^>]*fill-opacity=\"0\"[^>]*>" + label + "</text>");
        svg.Should().Contain("<path ");
    }

    [Fact]
    public void Stamp_InSvg_StaysTextWhereTextShowsIt()
    {
        string svg = StampedSvg("Filed 5 பக");

        svg.Should().NotContain("fill-opacity=\"0\"").And.NotContain("<path ");
    }

    [Fact]
    public void Watermark_InSvg_KeepsItsOpacity()
    {
        using PdfDocument source = RotatedPages.OpenUpright((600, 800));
        using MemoryStream output = new MemoryStream();
        new StampPipeline(source).AddTextWatermark("மொழி", 40, ColorF.Black, opacity: 0.25, rotationDegrees: 0).Write(output);
        using PdfDocument stamped = PdfDocument.Open(new MemoryStream(output.ToArray()));

        new SvgRenderer().RenderPage(stamped, 0).Should().MatchRegex("<path [^>]*fill-opacity=\"0?\\.25\"");
    }

    // Letters of 2, 3 and 4 points, by a /Widths array that is an indirect object
    // (D-1060): each was placed 5 points after the last.
    [Fact]
    public void ASimpleFont_InSvg_IsPlacedByItsOwnWidths()
    {
        const string Content = "BT /F1 10 Tf 50 100 Td (abca) Tj ET";
        string[] bodies =
        {
            "<</Type/Catalog/Pages 2 0 R>>",
            "<</Type/Pages/Kids[3 0 R]/Count 1>>",
            "<</Type/Page/Parent 2 0 R/MediaBox[0 0 200 200]/Contents 4 0 R/Resources<</Font<</F1 5 0 R>>>>>>",
            "<</Length 35>>\nstream\n" + Content + "\nendstream",
            "<</Type/Font/Subtype/TrueType/BaseFont/Narrow/Encoding/WinAnsiEncoding/FirstChar 97/LastChar 99/Widths 6 0 R>>",
            "[200 300 400]",
        };
        string pdf = "%PDF-1.7\n";
        string xref = "xref\n0 7\n0000000000 65535 f \n";
        for (int i = 0; i < bodies.Length; i++)
        {
            xref += pdf.Length.ToString("D10", System.Globalization.CultureInfo.InvariantCulture) + " 00000 n \n";
            pdf += (char)('1' + i) + " 0 obj\n" + bodies[i] + "\nendobj\n";
        }

        pdf += xref + "trailer\n<</Size 7/Root 1 0 R>>\nstartxref\n" + pdf.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\n%%EOF\n";
        using PdfDocument document = PdfDocument.Open(new MemoryStream(Encoding.Latin1.GetBytes(pdf)));

        new SvgRenderer().RenderPage(document, 0).Should().Contain("x=\"0 2 5 9\"");
    }

    private static string StampedSvg(string label)
    {
        using PdfDocument source = RotatedPages.OpenUpright((900, 200));
        using MemoryStream output = new MemoryStream();
        TextStamper.Apply(output, source, label, new TextStampOptions { Anchor = StampAnchor.TopLeft });
        using PdfDocument stamped = PdfDocument.Open(new MemoryStream(output.ToArray()));
        return new SvgRenderer().RenderPage(stamped, 0);
    }

    // Search reads the text as it was given, whatever pieces it is drawn in.
    [Theory]
    [MemberData(nameof(Labels))]
    public async Task Stamp_IsFoundWhole(string label)
    {
        ArgumentNullException.ThrowIfNull(label);
        using PdfDocument source = RotatedPages.OpenUpright((900, 200));
        using MemoryStream output = new MemoryStream();
        TextStamper.Apply(output, source, Escape(label), new TextStampOptions { Anchor = StampAnchor.TopLeft });

        (await Find(output.ToArray(), label)).Should().ContainSingle().Which.BoundingBoxes.Should().NotBeEmpty();
    }

    // A watermark on a slope changes font with the script; each piece starts
    // higher than the one before, yet the label is one line.
    [Theory]
    [InlineData("பக்கம் 5")]
    [InlineData("DRAFT மொழி COPY")]
    public async Task Watermark_OnASlope_IsFoundWhole(string label)
    {
        using PdfDocument source = RotatedPages.OpenUpright((600, 800));
        using MemoryStream output = new MemoryStream();
        new StampPipeline(source).AddTextWatermark(label, 40, ColorF.Black, rotationDegrees: 45).Write(output);

        (await Find(output.ToArray(), label)).Should().ContainSingle();
    }

    private static async Task<List<SearchMatch>> Find(byte[] pdf, string query)
    {
        using PdfDocument document = PdfDocument.Open(new MemoryStream(pdf));
        List<SearchMatch> matches = new List<SearchMatch>();
        await foreach (SearchMatch match in DocumentSearch.SearchAsync(document, query, new SearchOptions()))
        {
            matches.Add(match);
        }

        return matches;
    }

    // The parts of this Bengali conjunct overlap and then step forward; drawn as
    // one string, the step was read as a space and a glyph was added for it.
    [Fact]
    public void Stamp_OfAnOverlappingConjunct_GainsNoSpaceGlyph()
    {
        const string Label = "পৃষ্ঠা";
        using PdfDocument source = RotatedPages.OpenUpright((900, 200));
        using MemoryStream output = new MemoryStream();
        TextStamper.Apply(output, source, Label, new TextStampOptions { Anchor = StampAnchor.TopLeft });

        using PdfDocument stamped = PdfDocument.Open(new MemoryStream(output.ToArray()));
        DisplayListBuilder.Build(stamped, 0).OfType<TextOp>().SelectMany(op => op.Glyphs)
            .Should().NotContain(glyph => glyph.Unicode == " ");
    }

    [Fact]
    public void HeaderFooterAndWatermarks_ReadBackAsGiven()
    {
        const string Label = "REF-0042 (மொழி)";
        using PdfDocument source = RotatedPages.OpenUpright((900, 400));

        using MemoryStream footer = new MemoryStream();
        HeaderFooter.Apply(footer, source, new HeaderFooterOptions { Footer = new BandText(center: Label) });
        Read(footer.ToArray()).Should().Be(Label);

        using MemoryStream piped = new MemoryStream();
        new StampPipeline(source).AddTextWatermark(Label, 30, ColorF.Black, rotationDegrees: 0).Write(piped);
        Read(piped.ToArray()).Should().Be(Label);

        using MemoryStream watermark = new MemoryStream();
        WatermarkStamper.ApplyText(watermark, source, new TextWatermarkOptions(Label));
        Read(watermark.ToArray()).Should().Be(Label);
    }

    private static string Escape(string text) => text
        .Replace("{", "{{", StringComparison.Ordinal)
        .Replace("}", "}}", StringComparison.Ordinal);

    // Every fragment, joined: no trimming or spacing that would hide a loss.
    private static string Read(byte[] pdf, int pageIndex = 0)
    {
        using PdfDocument doc = PdfDocument.Open(new MemoryStream(pdf));
        StringBuilder text = new StringBuilder();
        foreach (string fragment in new TextExtractor(doc.Objects).ExtractFragments(doc.Pages[pageIndex]).Select(f => f.Text))
        {
            text.Append(fragment);
        }

        return text.ToString();
    }
}
