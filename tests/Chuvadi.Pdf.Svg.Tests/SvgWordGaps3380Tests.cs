// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §9.4.3 (TJ), §9.4.4 (text space)
// PHASE: 3.38.0 (D-1072) — in SVG, every letter of a font that is not embedded
//        stands where the PDF puts it, after a gap in a TJ array too.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Chuvadi.Pdf.Documents;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Svg.Tests;

public sealed class SvgWordGaps3380Tests
{
    private static readonly Regex TextElement = new(
        "<text transform=\"matrix\\(([^)]*)\\)\"[^>]*?\\sx=\"([^\"]*)\"[^>]*>([^<]*)</text>",
        RegexOptions.CultureInvariant);

    // Courier 10: a letter is 6 points wide. Each case draws "ab", "cd" and "ef"; the
    // numbers are where the PDF puts their first letters.
    [Theory]
    [InlineData("[(ab) -392 (cd) -392 (ef)] TJ", 50, 65.92, 81.84)]        // as pdfTeX writes every word space
    [InlineData("[(ab) -1500 (cd) -300 (ef)] TJ", 50, 77, 92)]
    [InlineData("(ab) Tj 16 0 Td (cd) Tj 17 0 Td (ef) Tj", 50, 66, 83)]
    [InlineData("[(ab) -400 ( cd) -400 ( ef)] TJ", 50, 72, 94)]            // as Word does: a shift, then the space itself
    [InlineData("(ab) Tj 15 0 Td ( cd) Tj 24 0 Td ( ef) Tj", 50, 71, 95)]
    [InlineData("50 Tz [(ab) -800 (cd) -800 (ef)] TJ", 50, 60, 70)]
    [InlineData("0 -12 Td (ab) Tj 0 12 Td [(cd) -500 (ef)] TJ", 50, 50, 67)]
    public void LettersStandWhereThePdfPutsThem(string shown, double ab, double cd, double ef)
    {
        ArgumentNullException.ThrowIfNull(shown);
        List<(char Letter, double X)> letters = Letters("BT /F1 10 Tf 50 300 Td " + shown + " ET");
        double width = shown.StartsWith("50 Tz", StringComparison.Ordinal) ? 3 : 6;

        letters.Select(l => l.Letter).Should().BeEquivalentTo("abcdef");
        foreach ((char letter, double x) in new List<(char, double)> { ('a', ab), ('b', ab + width), ('c', cd), ('d', cd + width), ('e', ef), ('f', ef + width) })
        {
            letters.Single(l => l.Letter == letter).X.Should().BeApproximately(x, 0.01, "of the letter {0}", letter);
        }
    }

    // The error added up along a line: the last word of this one was 35 points early.
    [Fact]
    public void ALongLine_DoesNotDrift()
    {
        string line = "[" + string.Concat(Enumerable.Range(0, 10).Select(i => "(" + (char)('a' + i) + ") -350 ")) + "(z)] TJ";

        Letters("BT /F1 10 Tf 50 300 Td " + line + " ET").Single(l => l.Letter == 'z').X.Should().BeApproximately(50 + (10 * 9.5), 0.01);
    }

    private static List<(char Letter, double X)> Letters(string content)
    {
        using PdfDocument document = PdfDocument.Open(new MemoryStream(Page(content)));
        string svg = new SvgRenderer().RenderPage(document, 0);
        List<(char, double)> letters = new List<(char, double)>();
        foreach (Match text in TextElement.Matches(svg))
        {
            double[] matrix = Numbers(text.Groups[1].Value);
            double[] x = Numbers(text.Groups[2].Value);
            string shown = WebUtility.HtmlDecode(text.Groups[3].Value);
            for (int i = 0; i < shown.Length; i++)
            {
                if (shown[i] != ' ')
                {
                    letters.Add((shown[i], (x[i] * matrix[0]) + matrix[4]));
                }
            }
        }

        return letters;
    }

    private static double[] Numbers(string list) => list.Split(' ', StringSplitOptions.RemoveEmptyEntries)
        .Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToArray();

    private static byte[] Page(string content)
    {
        string[] bodies =
        {
            "<</Type/Catalog/Pages 2 0 R>>",
            "<</Type/Pages/Kids[3 0 R]/Count 1>>",
            "<</Type/Page/Parent 2 0 R/MediaBox[0 0 400 400]/Contents 4 0 R/Resources<</Font<</F1 5 0 R>>>>>>",
            string.Create(CultureInfo.InvariantCulture, $"<</Length {content.Length}>>\nstream\n{content}\nendstream"),
            "<</Type/Font/Subtype/Type1/BaseFont/Courier/Encoding/WinAnsiEncoding>>",
        };
        StringBuilder pdf = new StringBuilder("%PDF-1.7\n");
        List<int> offsets = new List<int>();
        for (int i = 0; i < bodies.Length; i++)
        {
            offsets.Add(pdf.Length);
            pdf.Append(CultureInfo.InvariantCulture, $"{i + 1} 0 obj\n{bodies[i]}\nendobj\n");
        }

        int xref = pdf.Length;
        pdf.Append(CultureInfo.InvariantCulture, $"xref\n0 {bodies.Length + 1}\n0000000000 65535 f \n");
        foreach (int offset in offsets)
        {
            pdf.Append(CultureInfo.InvariantCulture, $"{offset:D10} 00000 n \n");
        }

        pdf.Append(CultureInfo.InvariantCulture, $"trailer\n<</Size {bodies.Length + 1}/Root 1 0 R>>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.Latin1.GetBytes(pdf.ToString());
    }
}
