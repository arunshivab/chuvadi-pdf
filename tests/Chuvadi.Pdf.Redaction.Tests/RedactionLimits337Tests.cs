// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.37.0 (D-434, Tier 0 / IO-03) — pattern redaction located matches by
//        building a display list through the shared walker, but Redactor opened
//        no PdfWorkScope, so the walker's depth/operator checks were dormant and
//        a crafted page took gigabytes (rectangle redaction, already scoped, was
//        bounded). Redactor now enters the document's PdfLimits, so the DEFAULT
//        limits stop the bomb on the pattern path too.

using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Primitives;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Redaction.Tests;

public sealed class RedactionLimits337Tests
{
    [Fact]
    public void PatternRedaction_IsBoundedByDefaultLimits_IO03()
    {
        using PdfDocument doc = OpenDeepQ(2_000);
        using MemoryStream output = new MemoryStream();

        RedactionOptions options = new RedactionOptions
        {
            Patterns = new List<PatternRule> { CommonPatterns.LabeledValue("MRN") },
        };

        Assert.Throws<PdfLimitExceededException>(() => Redactor.Apply(output, doc, options))
            .LimitName.Should().Be(nameof(PdfLimits.MaxGraphicsStateDepth));
    }

    // A single page whose content is `count` unbalanced "q" saves. With the
    // default MaxGraphicsStateDepth of 256, count > 256 must be refused.
    private static PdfDocument OpenDeepQ(int count)
    {
        StringBuilder content = new StringBuilder(count * 2);
        for (int i = 0; i < count; i++)
        {
            content.Append("q\n");
        }

        string body = content.ToString();
        List<string> bodies = new List<string>
        {
            "<</Type/Catalog/Pages 2 0 R>>",
            "<</Type/Pages/Kids[3 0 R]/Count 1>>",
            "<</Type/Page/Parent 2 0 R/MediaBox[0 0 400 400]/Contents 4 0 R>>",
            "<</Length " + body.Length.ToString(CultureInfo.InvariantCulture) + ">>\nstream\n" + body + "\nendstream",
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
