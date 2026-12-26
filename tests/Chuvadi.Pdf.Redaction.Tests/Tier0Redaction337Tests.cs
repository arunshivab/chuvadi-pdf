// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.37.0 (D-434, Tier 0) — RED-20 (the US phone pattern must match a
//        parenthesised area code) and RED-10 (a rectangle on a page index
//        outside the document must fail closed, not write an unredacted file).

using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Graphics;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Redaction.Tests;

public sealed class Tier0Redaction337Tests
{
    [Fact]
    public void UsPhone_MatchesParenthesisedAreaCode_RED20()
    {
        Regex re = new Regex(CommonPatterns.UsPhone);

        re.IsMatch("Call (555) 123-4567 now").Should().BeTrue("the parenthesised area-code form must match");
        re.IsMatch("(555)123-4567").Should().BeTrue("the space after the area code is optional");
        re.IsMatch("555-123-4567").Should().BeTrue("the dashed form must still match");
        re.IsMatch("555.123.4567").Should().BeTrue("the dotted form must still match");
    }

    [Fact]
    public void RectangleOnOutOfRangePage_FailsClosed_RED10()
    {
        using PdfDocument doc = OpenOnePage();
        using MemoryStream output = new MemoryStream();

        RedactionOptions options = new RedactionOptions
        {
            Rectangles = new List<RedactionRect>
            {
                new RedactionRect(5, new RectangleF(10, 10, 20, 20)),
            },
        };

        Assert.Throws<System.ArgumentOutOfRangeException>(() => Redactor.Apply(output, doc, options));
    }

    [Fact]
    public void RectangleOnValidPage_DoesNotThrow_RED10()
    {
        using PdfDocument doc = OpenOnePage();
        new Chuvadi.Pdf.Text.TextExtractor(doc.Objects).ExtractText(doc.Pages[0]).Should().Contain("hello",
            "positive control: the page's text is under the rect before redaction");

        using MemoryStream output = new MemoryStream();

        RedactionOptions options = new RedactionOptions
        {
            Rectangles = new List<RedactionRect>
            {
                new RedactionRect(0, new RectangleF(10, 10, 20, 20)),
            },
        };

        System.Action act = () => Redactor.Apply(output, doc, options);

        act.Should().NotThrow();

        // D-501 §C: NotThrow alone passed even when nothing was removed. The
        // "(hello) Tj" at Td 10 10 is inside the rect, so it must be gone.
        output.Seek(0, SeekOrigin.Begin);
        using PdfDocument result = PdfDocument.Open(output, leaveOpen: true);
        new Chuvadi.Pdf.Text.TextExtractor(result.Objects).ExtractText(result.Pages[0]).Should().NotContain("hello",
            "the content under the rect must be removed, not merely not-thrown-on");
    }

    private static PdfDocument OpenOnePage()
    {
        const string content = "BT /F1 12 Tf 10 10 Td (hello) Tj ET";
        List<string> bodies = new List<string>
        {
            "<</Type/Catalog/Pages 2 0 R>>",
            "<</Type/Pages/Kids[3 0 R]/Count 1>>",
            "<</Type/Page/Parent 2 0 R/MediaBox[0 0 200 200]/Resources<</Font<</F1 5 0 R>>>>/Contents 4 0 R>>",
            "<</Length " + content.Length.ToString(CultureInfo.InvariantCulture) + ">>\nstream\n" + content + "\nendstream",
            "<</Type/Font/Subtype/Type1/BaseFont/Helvetica>>",
        };

        StringBuilder pdf = new StringBuilder("%PDF-1.7\n");
        List<int> offsets = new List<int>();
        for (int i = 0; i < bodies.Count; i++)
        {
            offsets.Add(pdf.Length);
            pdf.Append((i + 1).ToString(CultureInfo.InvariantCulture)).Append(" 0 obj\n").Append(bodies[i]).Append("\nendobj\n");
        }

        int xref = pdf.Length;
        pdf.Append("xref\n0 ").Append((bodies.Count + 1).ToString(CultureInfo.InvariantCulture)).Append("\n0000000000 65535 f \n");
        foreach (int off in offsets)
        {
            pdf.Append(off.ToString("D10", CultureInfo.InvariantCulture)).Append(" 00000 n \n");
        }

        pdf.Append("trailer\n<</Size ").Append((bodies.Count + 1).ToString(CultureInfo.InvariantCulture)).Append("/Root 1 0 R>>\nstartxref\n").Append(xref.ToString(CultureInfo.InvariantCulture)).Append("\n%%EOF\n");
        return PdfDocument.Open(new MemoryStream(Encoding.Latin1.GetBytes(pdf.ToString())), leaveOpen: false);
    }
}
