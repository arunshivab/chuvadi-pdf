// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §7.7.3.3 Table 30 (/Rotate, inheritable)
// PHASE: 3.38.0 (D-1029) — running numbers from any start value in headers and
//        footers, and text stamps placed on the page as shown.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Chuvadi.Pdf.Authoring;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Graphics;
using Chuvadi.Pdf.Operations;
using Chuvadi.Pdf.Text;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Integration.Tests;

public sealed class StartNumbers3380Tests
{
    private static readonly int[] SecondPageOnly = { 1 };

    public static IEnumerable<object[]> RotationsAndAnchors() =>
        from rotate in new[] { 0, 90, 180, 270 }
        from inherited in new[] { false, true }
        from anchor in Enum.GetValues<StampAnchor>()
        select new object[] { rotate, inherited, anchor };

    [Theory]
    [InlineData(NumberingFormat.Arabic, 5, 0, "", "5", "6", "7")]
    [InlineData(NumberingFormat.Arabic, 9, 4, "", "0009", "0010", "0011")]
    [InlineData(NumberingFormat.Arabic, 123, 6, "REF ", "REF 000123", "REF 000124", "REF 000125")]
    [InlineData(NumberingFormat.RomanLower, 4, 0, "", "iv", "v", "vi")]
    [InlineData(NumberingFormat.RomanUpper, 9, 0, "", "IX", "X", "XI")]
    [InlineData(NumberingFormat.LetterUpper, 26, 0, "", "Z", "AA", "AB")]
    public void Footer_NumbersFromTheStartValue(
        NumberingFormat format, int start, int pad, string prefix, string first, string second, string third)
    {
        HeaderFooterOptions options = Footer("No. {number}", new StampNumbering
        {
            StartValue = start,
            PadWidth = pad,
            Prefix = prefix,
            Numbering = format,
        });

        string[] expected = { "No. " + first, "No. " + second, "No. " + third };
        PageTexts(ApplyHeaderFooter(options)).Should().Equal(expected);
        PageTexts(ApplyPipeline(options)).Should().Equal(expected);
        Previews(options).Should().Equal(expected);
    }

    [Fact]
    public void Footer_PageAndTotal_KeepTheirMeaning()
    {
        HeaderFooterOptions options = Footer("{number}: page {page} of {total}", new StampNumbering { StartValue = 14 });

        PageTexts(ApplyHeaderFooter(options)).Should().Equal(
            "14: page 1 of 3", "15: page 2 of 3", "16: page 3 of 3");
    }

    [Fact]
    public void Footer_WithoutNumbering_LeavesTheNumberEmpty_AsBefore()
    {
        HeaderFooterOptions options = Footer("a{number}b {page}", null);

        PageTexts(ApplyHeaderFooter(options)).Should().Equal("ab 1", "ab 2", "ab 3");
        PageTexts(ApplyPipeline(options)).Should().Equal("ab 1", "ab 2", "ab 3");
    }

    [Theory]
    [InlineData(StampFirstPageMode.SkipKeepCount, "Page 6", "Page 7")]
    [InlineData(StampFirstPageMode.SkipRenumber, "Page 5", "Page 6")]
    public void Footer_SkippedFirstPage_LosesOnlyTheNumberedSegment(StampFirstPageMode mode, string second, string third)
    {
        HeaderFooterOptions options = new HeaderFooterOptions
        {
            Footer = new BandText(left: "Report", right: "Page {number}"),
            Fit = PageContentFit.Overlay,
            Numbering = new StampNumbering
            {
                StartValue = 5,
                FirstPage = mode,
            },
        };

        string[] expected = { "Report", "Report " + second, "Report " + third };
        PageTexts(ApplyHeaderFooter(options)).Should().Equal(expected);
        PageTexts(ApplyPipeline(options)).Should().Equal(expected);
        Previews(options).Should().Equal(expected);
    }

    [Fact]
    public void Footer_EscapedNumberToken_IsNotANumber()
    {
        HeaderFooterOptions options = Footer("{{number}} here", new StampNumbering { FirstPage = StampFirstPageMode.SkipKeepCount });

        Previews(options)[0].Should().Be("{number} here", "the segment shows no number, so a skipped page keeps it");
    }

    [Fact]
    public void ResolveText_UsesTheNumbering()
    {
        HeaderFooterOptions options = Footer("x", new StampNumbering
        {
            StartValue = 7,
            PadWidth = 3,
        });

        HeaderFooter.ResolveText("{number}/{page}/{total}", 2, 3, options).Should().Be("009/3/3");
    }

    [Theory]
    [InlineData(90, false)]
    [InlineData(180, false)]
    [InlineData(270, false)]
    [InlineData(90, true)]
    [InlineData(180, true)]
    [InlineData(270, true)]
    public void Footer_StartsAtN_AndStandsUprightOnARotatedPage(int rotate, bool inherited)
    {
        HeaderFooterOptions options = new HeaderFooterOptions
        {
            Footer = new BandText(center: "Page number {number}"),
            FontSize = 14,
            Fit = PageContentFit.Overlay,
            PlaceInDisplaySpace = true,
            Numbering = new StampNumbering { StartValue = 27 },
        };

        using PdfDocument source = RotatedPages.Open(rotate, inherited, pages: 3);
        using MemoryStream output = new MemoryStream();
        HeaderFooter.Apply(output, source, options);
        byte[] stamped = output.ToArray();

        PageTexts(stamped).Should().Equal("Page number 27", "Page number 28", "Page number 29");
        for (int i = 0; i < 3; i++)
        {
            InkBox.OfPage(stamped, i).ShouldBeAFooterOn(RotatedPages.ShownSize(rotate));
        }
    }

    // Every anchor, on every rotation, must look exactly as it does on an
    // unrotated page of the size the viewer shows.
    [Theory]
    [MemberData(nameof(RotationsAndAnchors))]
    public void TextStamp_InDisplaySpace_LooksAsOnAnUprightPage(int rotate, bool inherited, StampAnchor anchor)
    {
        TextStampOptions options = new TextStampOptions
        {
            Anchor = anchor,
            FontSize = 14,
            MarginX = 20,
            MarginY = 30,
            Numbering = new StampNumbering { StartValue = 118 },
            PlaceInDisplaySpace = true,
        };

        using PdfDocument upright = RotatedPages.OpenUpright(RotatedPages.ShownSize(rotate));
        InkBox expected = InkBox.OfPage(Stamp(upright, "Sheet {number}", options), 0);

        using PdfDocument source = RotatedPages.Open(rotate, inherited);
        AssertSame(InkBox.OfPage(Stamp(source, "Sheet {number}", options), 0), expected);

        using MemoryStream piped = new MemoryStream();
        new StampPipeline(source).AddTextStamp("Sheet {number}", options).Write(piped);
        AssertSame(InkBox.OfPage(piped.ToArray(), 0), expected);
    }

    [Theory]
    [InlineData(0, false, 0)]
    [InlineData(90, false, 0)]
    [InlineData(180, false, 0)]
    [InlineData(270, false, 0)]
    [InlineData(90, true, 45)]
    [InlineData(180, true, 45)]
    [InlineData(270, true, 45)]
    public void PipelineWatermark_InDisplaySpace_LooksAsOnAnUprightPage(int rotate, bool inherited, double angle)
    {
        using PdfDocument upright = RotatedPages.OpenUpright(RotatedPages.ShownSize(rotate));
        using PdfDocument source = RotatedPages.Open(rotate, inherited);

        AssertSame(InkBox.OfPage(Watermark(source, angle, true), 0), InkBox.OfPage(Watermark(upright, angle, true), 0));
    }

    [Fact]
    public void PipelineWatermark_ByDefault_KeepsTheUnrotatedPlacement()
    {
        using PdfDocument source = RotatedPages.Open(90, inherited: false);
        using MemoryStream old = new MemoryStream();
        new StampPipeline(source).AddTextWatermark("DRAFT COPY", 30, ColorF.Black, 1, 0).Write(old);

        Watermark(source, 0, false).Should().Equal(old.ToArray());
        InkBox ink = InkBox.OfPage(old.ToArray(), 0);
        ink.Height.Should().BeGreaterThan(ink.Width * 3, "unchanged: the text runs along the MediaBox, shown sideways");
    }

    [Fact]
    public void TextStamp_Options_ByDefault_WriteWhatTheOtherOverloadsWrite()
    {
        StampNumbering numbering = new StampNumbering
        {
            StartValue = 3,
            Numbering = NumberingFormat.RomanLower,
        };

        using PdfDocument source = RotatedPages.Open(90, inherited: false, pages: 3);
        using MemoryStream old = new MemoryStream();
        TextStamper.Apply(old, source, SecondPageOnly, "- {number} -", StampAnchor.TopRight, 24, 24, 11, ColorF.Black, numbering);

        byte[] fromOptions = Stamp(source, "- {number} -", new TextStampOptions
        {
            Anchor = StampAnchor.TopRight,
            FontSize = 11,
            PageIndices = SecondPageOnly,
            Numbering = numbering,
        });

        fromOptions.Should().Equal(old.ToArray());
        PageTexts(fromOptions).Should().Equal(string.Empty, "- iv -", string.Empty);
    }

    [Fact]
    public void Pipeline_TextStamp_UsesItsOwnPagesAndTokens()
    {
        using PdfDocument source = RotatedPages.Open(0, inherited: false, pages: 3);
        using MemoryStream output = new MemoryStream();
        new StampPipeline(source)
            .AddTextStamp("{filename} {number}", new TextStampOptions
            {
                PageIndices = SecondPageOnly,
                FilePath = "folder/report.pdf",
                Numbering = new StampNumbering { StartValue = 40 },
                PlaceInDisplaySpace = true,
            })
            .Write(output);

        PageTexts(output.ToArray()).Should().Equal(string.Empty, "report.pdf 41", string.Empty);
    }

    [Fact]
    public void NullArguments_AreRefused()
    {
        using PdfDocument source = RotatedPages.Open(0, inherited: false);
        TextStampOptions options = new TextStampOptions();
        using MemoryStream output = new MemoryStream();
        StampPipeline pipeline = new StampPipeline(source);

        Action[] calls =
        {
            () => TextStamper.Apply(null!, source, "x", options),
            () => TextStamper.Apply(output, null!, "x", options),
            () => TextStamper.Apply(output, source, null!, options),
            () => TextStamper.Apply(output, source, "x", null!),
            () => pipeline.AddTextStamp(null!, options),
            () => pipeline.AddTextStamp("x", null!),
        };

        foreach (Action call in calls)
        {
            call.Should().Throw<ArgumentNullException>();
        }
    }

    private static HeaderFooterOptions Footer(string center, StampNumbering? numbering) => new HeaderFooterOptions
    {
        Footer = new BandText(center: center),
        Fit = PageContentFit.Overlay,
        Numbering = numbering,
        PlaceInDisplaySpace = true,
    };

    private static byte[] ApplyHeaderFooter(HeaderFooterOptions options)
    {
        using PdfDocument source = RotatedPages.Open(0, inherited: false, pages: 3);
        using MemoryStream output = new MemoryStream();
        HeaderFooter.Apply(output, source, options);
        return output.ToArray();
    }

    private static byte[] ApplyPipeline(HeaderFooterOptions options)
    {
        using PdfDocument source = RotatedPages.Open(0, inherited: false, pages: 3);
        using MemoryStream output = new MemoryStream();
        new StampPipeline(source).AddHeaderFooter(options).Write(output);
        return output.ToArray();
    }

    private static string[] Previews(HeaderFooterOptions options)
    {
        using PdfDocument source = RotatedPages.Open(0, inherited: false, pages: 3);
        return Enumerable.Range(0, 3)
            .Select(i => string.Join(" ", HeaderFooter.ResolveSegments(source, i, options).Select(s => s.Text)))
            .ToArray();
    }

    private static byte[] Watermark(PdfDocument source, double angle, bool inDisplaySpace)
    {
        using MemoryStream output = new MemoryStream();
        new StampPipeline(source)
            .AddTextWatermark("DRAFT COPY", 30, ColorF.Black, 1, angle, null, inDisplaySpace)
            .Write(output);
        return output.ToArray();
    }

    private static byte[] Stamp(PdfDocument source, string template, TextStampOptions options)
    {
        using MemoryStream output = new MemoryStream();
        TextStamper.Apply(output, source, template, options);
        return output.ToArray();
    }

    private static string[] PageTexts(byte[] pdf)
    {
        using PdfDocument doc = PdfDocument.Open(new MemoryStream(pdf));
        return Enumerable.Range(0, doc.PageCount)
            .Select(i => string.Join(" ", new TextExtractor(doc.Objects).ExtractText(doc.Pages[i])
                .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)))
            .ToArray();
    }

    // The same outline drawn through a rotation may round to a neighbouring pixel.
    private static void AssertSame(InkBox actual, InkBox expected)
    {
        actual.Left.Should().BeCloseTo(expected.Left, 1);
        actual.Top.Should().BeCloseTo(expected.Top, 1);
        actual.Right.Should().BeCloseTo(expected.Right, 1);
        actual.Bottom.Should().BeCloseTo(expected.Bottom, 1);
    }
}
