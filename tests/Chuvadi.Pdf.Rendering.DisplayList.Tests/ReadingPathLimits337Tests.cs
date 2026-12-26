// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.37.0 (D-434, Tier 0 / IO-03) — the display-list reading paths
//        (GetTextRuns, BuildDisplayList, and DocumentSearch which builds on
//        GetTextRuns) did not open a PdfWorkScope, so the shared walker's
//        graphics-state-depth and operator checks were dormant and a crafted
//        page took gigabytes. They now enter the document's PdfLimits, as
//        SvgRenderer does, so the DEFAULT limits stop the bomb.

using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Primitives;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Rendering.DisplayList.Tests;

public sealed class ReadingPathLimits337Tests
{
    [Fact]
    public void GetTextRuns_WarnsAndContinues_A2()
    {
        // A2 (D-815): GetTextRuns (and DocumentSearch, which builds on it) now warn
        // once and keep going past the depth limit, as the render paths do, instead
        // of throwing. MaxContentOperators (50M) and MaxMemoryBytes (2 GiB) still
        // bound the walk. BuildDisplayList is not in A2's scope and still throws
        // (below).
        using PdfDocument doc = OpenDeepQ(2_000, out List<PdfWarning> warnings);

        IReadOnlyList<TextRun> runs = doc.GetTextRuns(0);

        runs.Should().NotBeNull("GetTextRuns warns and keeps going past the depth limit");
        warnings.Should().Contain(w => w.Kind == PdfWarningKind.GraphicsStateDepthExceeded,
            "the over-deep nesting is warned, not fatal");
    }

    [Fact]
    public void BuildDisplayList_IsBoundedByDefaultLimits_IO03()
    {
        // BuildDisplayList is not a text-extraction path, so A2 leaves it throwing.
        using PdfDocument doc = OpenDeepQ(2_000);

        Assert.Throws<PdfLimitExceededException>(() => doc.BuildDisplayList(0))
            .LimitName.Should().Be(nameof(PdfLimits.MaxGraphicsStateDepth));
    }

    private static PdfDocument OpenDeepQ(int count) => OpenDeepQ(count, out _);

    // A single page whose content is `count` unbalanced "q" saves. With the
    // default MaxGraphicsStateDepth of 256, count > 256 crosses the limit. The
    // out-warnings overload captures the document's OnWarning stream.
    private static PdfDocument OpenDeepQ(int count, out List<PdfWarning> warnings)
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
        List<PdfWarning> captured = new List<PdfWarning>();
        warnings = captured;
        return PdfDocument.Open(
            new MemoryStream(Encoding.Latin1.GetBytes(pdf.ToString())),
            new PdfOpenOptions { OnWarning = w => captured.Add(w) });
    }
}
