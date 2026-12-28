// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §7.7.3.3 Table 30 (/Rotate, inheritable), §14.11.2 (page boundaries)
// PHASE: 3.38.0 (D-1029) — header/footer bands on rotated and cropped pages:
//        StampPipeline honours PlaceInDisplaySpace, and ScaleIfIntruding looks
//        at the edges the bands are drawn on. Existing API only.

using System.IO;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Operations;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Integration.Tests;

public sealed class DisplaySpaceBands3380Tests
{
    [Theory]
    [InlineData(0, false)]
    [InlineData(90, false)]
    [InlineData(180, false)]
    [InlineData(270, false)]
    [InlineData(90, true)]
    [InlineData(180, true)]
    [InlineData(270, true)]
    public void Pipeline_Footer_InDisplaySpace_IsUprightAtTheShownBottom(int rotate, bool inherited)
    {
        using PdfDocument source = RotatedPages.Open(rotate, inherited);
        byte[] stamped = Pipeline(source, inDisplaySpace: true);

        InkBox ink = InkBox.OfPage(stamped, 0);

        ink.ShouldBeAFooterOn(RotatedPages.ShownSize(rotate));
    }

    [Fact]
    public void Pipeline_Header_InDisplaySpace_IsUprightAtTheShownTop()
    {
        using PdfDocument source = RotatedPages.Open(90, inherited: false);
        using MemoryStream output = new MemoryStream();
        new StampPipeline(source).AddHeaderFooter(new HeaderFooterOptions
        {
            Header = new BandText(center: "RUNNING HEADER TEXT"),
            FontSize = 14,
            PlaceInDisplaySpace = true,
        }).Write(output);

        InkBox ink = InkBox.OfPage(output.ToArray(), 0);

        ink.Width.Should().BeGreaterThan(ink.Height * 3, "the header reads left to right on the shown page");
        ink.Bottom.Should().BeLessThan(45, "it is in the top band of the shown page");
    }

    [Fact]
    public void Pipeline_Footer_ByDefault_KeepsTheUnrotatedPlacement()
    {
        using PdfDocument source = RotatedPages.OpenContent(90, inherited: false, string.Empty, cropped: false);

        InkBox ink = InkBox.OfPage(Pipeline(source, inDisplaySpace: false), 0);

        ink.Height.Should().BeGreaterThan(ink.Width * 3, "unchanged: the footer runs along the MediaBox, shown sideways");
    }

    // A 40 x 40 mark in the middle of the shown page touches no band, wherever
    // the MediaBox edges are, so nothing may be scaled.
    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    public void ScaleIfIntruding_InDisplaySpace_LeavesContentClearOfTheBandsAlone(int rotate)
    {
        // Close to an unrotated MediaBox edge but far from the shown bands.
        (double w, double h) = RotatedPages.ShownSize(rotate);

        InkBox before = Reflow(rotate, w / 2 - 20, h / 2 - 20, fit: PageContentFit.Overlay);
        InkBox after = Reflow(rotate, w / 2 - 20, h / 2 - 20, fit: PageContentFit.ScaleIfIntruding);

        after.Should().Be(before, "content clear of both bands is not scaled");
    }

    [Theory]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    public void ScaleIfIntruding_InDisplaySpace_IgnoresContentAtTheShownSides(int rotate)
    {
        // At the shown left edge, half way up: on 90 and 270 that is a top or
        // bottom edge of the unrotated MediaBox, where 3.37.0 looked.
        (_, double h) = RotatedPages.ShownSize(rotate);

        InkBox before = Reflow(rotate, 2, h / 2 - 20, fit: PageContentFit.Overlay);
        InkBox after = Reflow(rotate, 2, h / 2 - 20, fit: PageContentFit.ScaleIfIntruding);

        after.Should().Be(before, "the shown side edges are not bands");
    }

    [Theory]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    public void ScaleIfIntruding_InDisplaySpace_MovesContentOutOfTheShownBands(int rotate)
    {
        // In the shown footer band, half way across: far from every top and
        // bottom edge of the unrotated MediaBox on 90 and 270.
        (double w, double h) = RotatedPages.ShownSize(rotate);

        InkBox after = Reflow(rotate, w / 2 - 20, 4, fit: PageContentFit.ScaleIfIntruding);

        after.Bottom.Should().BeLessThanOrEqualTo((int)h - RotatedPages.Band + 1, "the content is lifted above the footer band");
        after.Width.Should().BeLessThan(40, "the content is scaled");
    }

    // What the page paints decides, not the numbers in its content stream.
    // The page is 400 x 600 with /Rotate 90, so it is shown 600 x 400 and
    // user (x, y) is shown at (y, 400 - x): the bands are user x > 364 and x < 36.
    [Theory]
    [InlineData("180 2 40 40 re f", "beside the bands, at the shown left edge")]
    [InlineData("180 558 40 40 re f", "beside the bands, at the shown right edge")]
    [InlineData("0 0 400 600 re W n 180 280 40 40 re f", "a page-sized clip paints nothing")]
    [InlineData("q 0 1 -1 0 400 0 cm q 1 0 0 1 280 180 cm 0 0 40 40 re f Q Q", "nested matrices, content in the middle")]
    [InlineData("BT /F1 12 Tf 0 1 -1 0 150 60 Tm (Line one) Tj 0 -14 Td (Line two) Tj 0 -14 Td (Line three) Tj ET", "relative line moves")]
    [InlineData("BT /F1 12 Tf 14 TL 0 1 -1 0 150 60 Tm (0 0 Td 5 5 m) Tj T* (Next) Tj ET", "operators inside a string are text")]
    [InlineData("q 1 0 0 1 180 280 cm /Fm Do Q", "a form in the middle")]
    [InlineData("q 40 0 0 40 180 280 cm BI /W 1 /H 1 /CS /G /BPC 8 ID \u0001 EI Q", "an inline image in the middle")]
    [InlineData("BT /F1 12 Tf 200 280 Td (aaaaaaaaaaaaaaaaaaaaaaaa) Tj ET", "24 letters of 6.7 end short of the footer")]
    [InlineData("BT /F1 12 Tf 50 Tz 200 280 Td (aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa) Tj ET", "35 letters at half width end short of it")]
    [InlineData("BT /F2 12 Tf 200 280 Td (aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa) Tj ET", "35 letters of 3 by the font's own widths")]
    [InlineData("BT /F1 12 Tf 200 280 Td (aaaaaaaaaaaaaaaaaaaa) Tj 0 14 Td (aaaaaaaaaaaaaaaaaaaa) Tj ET", "a new line starts where the line did")]
    public void ScaleIfIntruding_InDisplaySpace_DoesNotScale(string content, string because)
    {
        ReflowContent(content, PageContentFit.ScaleIfIntruding)
            .Should().Be(ReflowContent(content, PageContentFit.Overlay), because);
    }

    [Theory]
    [InlineData("370 280 20 40 re f", "in the shown footer")]
    [InlineData("10 280 20 40 re f", "in the shown header")]
    [InlineData("4 w 380 200 m 380 400 l S", "a rule in the footer")]
    [InlineData("BT /F1 12 Tf 0 1 -1 0 340 60 Tm (Line one) Tj 0 -20 Td (Line two) Tj 0 -20 Td (Line three) Tj ET", "the last line is in the footer")]
    [InlineData("q 1 0 0 1 370 280 cm /Fm Do Q", "a form in the footer")]
    [InlineData("q 40 0 0 40 350 280 cm BI /W 1 /H 1 /CS /G /BPC 8 ID \u0001 EI Q", "an inline image reaching the footer")]
    [InlineData("180 280 40 40 re f ( ", "damaged content is kept clear of the bands")]
    [InlineData("BT /F1 12 Tf 200 280 Td (aaaaaaaaaaaaaaaaaaaaaaaaa) Tj ET", "25 letters of 6.7 run into the footer")]
    [InlineData("BT /F1 12 Tf 200 280 Td <61616161616161616161616161616161616161616161616161> Tj ET", "the same as a hexadecimal string")]
    [InlineData("BT /F1 12 Tf -1 0 0 1 200 280 Tm (aaaaaaaaaaaaaaaaaaaaaaaaa) Tj ET", "a line running the other way reaches the header")]
    [InlineData("BT /F1 12 Tf 200 280 Td (aaaaaaaaaaaaaaaaaaaa) Tj (aaaaa) Tj ET", "a second string goes on from the first")]
    [InlineData("BT /F1 12 Tf 200 280 Td [(aaaaaaaaaaaaaaaaaaaa) -3000 (a)] TJ ET", "a string moved on within TJ")]
    [InlineData("BT /F1 12 Tf 1 Tc 200 280 Td (aaaaaaaaaaaaaaaaaaaaaaaa) Tj ET", "character spacing")]
    [InlineData("BT /F1 12 Tf 20 Tw 200 280 Td (aaaaaaaaaaaaaaaaaaaaa a) Tj ET", "word spacing")]
    [InlineData("BT /F1 12 Tf 200 280 Td 20 0 (aaaaaaaaaaaaaaaaaaaaa a) \" ET", "word spacing given with the string")]
    [InlineData("BT /F1 12 Tf 120 Tz 200 280 Td (aaaaaaaaaaaaaaaaaaaaaaaa) Tj ET", "horizontal scaling")]
    [InlineData("BT /F1 12 Tf 0 1 -1 0 370 280 Tm 8 Ts (a) Tj -8 Ts (a) Tj ET", "text lowered into the footer")]
    [InlineData("BT /F#32 12 Tf 200 280 Td (aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa) Tj ET", "56 letters of 3")]
    [InlineData("180 280 10 10 re f BT /T3 12 Tf 200 280 Td (aaaaaaaaaaaaaaaaaaaaaaaaa) Tj ET", "a Type 3 font's widths are in its own units")]
    public void ScaleIfIntruding_InDisplaySpace_Scales(string content, string because)
    {
        InkBox overlay = ReflowContent(content, PageContentFit.Overlay);

        ReflowContent(content, PageContentFit.ScaleIfIntruding)
            .Should().Be(ReflowContent(content, PageContentFit.ReserveAndScale), because)
            .And.NotBe(overlay);
    }

    [Fact]
    public void ScaleIfIntruding_InDisplaySpace_WithNoHeader_IgnoresTheTopEdge()
    {
        const string AcrossTheShownTop = "-10 280 30 40 re f";
        using PdfDocument source = RotatedPages.OpenContent(90, inherited: false, AcrossTheShownTop, cropped: false);
        using MemoryStream output = new MemoryStream();
        HeaderFooter.Apply(output, source, new HeaderFooterOptions
        {
            Footer = new BandText(center: " "),
            Fit = PageContentFit.ScaleIfIntruding,
            PlaceInDisplaySpace = true,
        });

        InkBox.OfPage(output.ToArray(), 0).Should().Be(new InkBox(280, 0, 320, 20), "there is no header band to reach");
    }

    private static InkBox ReflowContent(string content, PageContentFit fit)
    {
        const string Resources = "<</Font<</F1<</Type/Font/Subtype/Type1/BaseFont/Helvetica>>" +
            "/F2<</Type/Font/Subtype/Type1/BaseFont/Courier/FirstChar 97/LastChar 97/Widths[250]>>" +
            "/T3<</Type/Font/Subtype/Type3/FontBBox[0 0 10 10]/FontMatrix[0.1 0 0 0.1 0 0]/FirstChar 97/LastChar 97/Widths[6]" +
            "/Encoding<</Differences[97/a]>>/CharProcs<<>>>>>>/XObject<</Fm 4 0 R>>>>";
        using PdfDocument source = RotatedPages.OpenContent(
            90, inherited: false, content, resources: Resources, cropped: false, form: "0 0 20 40 re f");
        using MemoryStream output = new MemoryStream();
        HeaderFooter.Apply(output, source, new HeaderFooterOptions
        {
            Header = new BandText(center: " "),
            Footer = new BandText(center: " "),
            Fit = fit,
            PlaceInDisplaySpace = true,
        });
        return InkBox.OfPage(output.ToArray(), 0);
    }

    // Draws a black square at (x, y) in shown-page coordinates, applies empty
    // bands (a background-free header and footer whose text is a space) and
    // returns where the square ends up on the shown page.
    private static InkBox Reflow(int rotate, double x, double y, PageContentFit fit)
    {
        using PdfDocument source = RotatedPages.Open(rotate, inherited: false, (x, y, 40, 40));
        using MemoryStream output = new MemoryStream();
        HeaderFooter.Apply(output, source, new HeaderFooterOptions
        {
            Header = new BandText(center: " "),
            Footer = new BandText(center: " "),
            HeaderHeight = RotatedPages.Band,
            FooterHeight = RotatedPages.Band,
            Fit = fit,
            PlaceInDisplaySpace = true,
        });
        return InkBox.OfPage(output.ToArray(), 0);
    }

    private static byte[] Pipeline(PdfDocument source, bool inDisplaySpace)
    {
        using MemoryStream output = new MemoryStream();
        new StampPipeline(source).AddHeaderFooter(new HeaderFooterOptions
        {
            Footer = new BandText(center: "Page {page} of {total} pages"),
            FontSize = 14,
            PlaceInDisplaySpace = inDisplaySpace,
        }).Write(output);
        return output.ToArray();
    }
}
