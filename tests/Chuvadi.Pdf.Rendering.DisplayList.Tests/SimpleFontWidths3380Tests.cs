// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §9.6.2.1 (/FirstChar, /Widths), §9.8.1 (/MissingWidth)
// PHASE: 3.38.0 (D-1060) — a simple font's widths are read through references, so
//        text runs and the SVG place letters where the PDF does.

using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Chuvadi.Pdf.Documents;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Rendering.DisplayList.Tests;

public sealed class SimpleFontWidths3380Tests
{
    private const string Direct = "/FirstChar 97/LastChar 99/Widths[200 300 400]/FontDescriptor 6 0 R";
    private const string Indirect = "/FirstChar 7 0 R/LastChar 99/Widths 8 0 R/FontDescriptor 6 0 R";
    private const string IndirectItems = "/FirstChar 97/LastChar 99/Widths[9 0 R 300 400.0]/FontDescriptor 6 0 R";

    // "d" is outside /Widths and takes /MissingWidth.
    [Theory]
    [InlineData(Direct)]
    [InlineData(Indirect)]
    [InlineData(IndirectItems)]
    public void Letters_StandWhereTheWidthsSay(string widths)
    {
        using PdfDocument document = Open(widths, "BT /F1 10 Tf 50 100 Td (abcda) Tj ET");

        TextRun run = document.GetTextRuns(0).Should().ContainSingle().Which;
        run.Glyphs.Select(glyph => System.Math.Round(glyph.X, 3)).Should().Equal(50, 52, 55, 59, 65);
        run.BoundingBox.Width.Should().BeApproximately(17, 0.001);
    }

    // The gap is measured from where the narrow letters end.
    [Theory]
    [InlineData(Direct)]
    [InlineData(Indirect)]
    public void AGapAfterNarrowLetters_IsAWordSpace(string widths)
    {
        using PdfDocument document = Open(widths, "BT /F1 10 Tf 50 100 Td [(ab) -400 (ca)] TJ ET");

        string.Concat(document.GetTextRuns(0).Select(run => run.Unicode)).Should().Be("ab ca");
    }

    [Fact]
    public void AFontWithNoWidths_KeepsHalfAnEm()
    {
        using PdfDocument document = Open(string.Empty, "BT /F1 10 Tf 50 100 Td (ab) Tj ET");

        document.GetTextRuns(0)[0].Glyphs[1].X.Should().BeApproximately(55, 0.001);
    }

    private static PdfDocument Open(string widths, string content)
    {
        string[] bodies =
        {
            "<</Type/Catalog/Pages 2 0 R>>",
            "<</Type/Pages/Kids[3 0 R]/Count 1>>",
            "<</Type/Page/Parent 2 0 R/MediaBox[0 0 200 200]/Contents 4 0 R/Resources<</Font<</F1 5 0 R>>>>>>",
            string.Create(CultureInfo.InvariantCulture, $"<</Length {content.Length}>>\nstream\n{content}\nendstream"),
            "<</Type/Font/Subtype/TrueType/BaseFont/Narrow/Encoding/WinAnsiEncoding" + widths + ">>",
            "<</Type/FontDescriptor/FontName/Narrow/Flags 32/MissingWidth 600>>",
            "97",
            "[200 300 400]",
            "200",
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
        return PdfDocument.Open(new MemoryStream(Encoding.Latin1.GetBytes(pdf.ToString())));
    }
}
