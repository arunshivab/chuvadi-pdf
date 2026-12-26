// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.37.0 — D-453 / #70. Layout extraction orders text by the direction
//        it advances in page space, so content laid out right-to-left in page
//        space (a page pre-flipped to cancel its /Rotate, i.e. a flipped text
//        matrix with glyphs progressing along −x) reads in the correct order
//        instead of reversed. Ordinary left-to-right pages are unaffected.

using System.Globalization;
using System.Text;
using Chuvadi.Pdf.Documents;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Text.Tests;

public sealed class ReversedLayout70Tests
{
    private static readonly string[] Words = { "Alpha", "Beta", "Gamma", "Delta", "Epsilon" };

    // Draws the words in reading order but with a 180°-flipped text matrix and
    // decreasing X, so in page space they progress along −x — the geometry of a
    // page pre-flipped to cancel /Rotate 180.
    private static string ReversedContent()
    {
        StringBuilder sb = new StringBuilder("BT /F1 20 Tf\n");
        double x = 500;
        foreach (string w in Words)
        {
            sb.Append(string.Create(CultureInfo.InvariantCulture, $"-1 0 0 -1 {x} 700 Tm ({w}) Tj\n"));
            x -= 90;
        }

        sb.Append("ET\n");
        return sb.ToString();
    }

    [Fact]
    public void ReversedLayout_ExtractsInReadingOrder()
    {
        using PdfDocument doc = TestPdf.Open(ReversedContent());
        string text = new TextExtractor(doc.Objects, ExtractionStrategy.Layout).ExtractText(doc.Pages[0]);

        string collapsed = text.Replace("\r", " ").Replace("\n", " ").Trim();
        while (collapsed.Contains("  "))
        {
            collapsed = collapsed.Replace("  ", " ");
        }

        collapsed.Should().Be("Alpha Beta Gamma Delta Epsilon");
    }

    [Fact]
    public void NormalLayout_ReadsInOrder_Unaffected()
    {
        StringBuilder sb = new StringBuilder("BT /F1 20 Tf\n");
        double x = 72;
        foreach (string w in Words)
        {
            sb.Append(string.Create(CultureInfo.InvariantCulture, $"1 0 0 1 {x} 700 Tm ({w}) Tj\n"));
            x += 90;
        }

        sb.Append("ET\n");

        using PdfDocument doc = TestPdf.Open(sb.ToString());
        string text = new TextExtractor(doc.Objects, ExtractionStrategy.Layout).ExtractText(doc.Pages[0]);

        string collapsed = text.Replace("\r", " ").Replace("\n", " ").Trim();
        while (collapsed.Contains("  "))
        {
            collapsed = collapsed.Replace("  ", " ");
        }

        collapsed.Should().Be("Alpha Beta Gamma Delta Epsilon");
    }
}
