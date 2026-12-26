// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// D-490 render-warning regressions.
//   H-9: a form XObject nested past the builder's depth limit is no longer
//        dropped silently — the rasterizer reports it once.

using System.Collections.Generic;
using IoPath = System.IO.Path;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Primitives;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Rendering.Tests;

public sealed class D490RenderWarningTests
{
    private static readonly string FixtureDir = IoPath.Combine(System.AppContext.BaseDirectory, "Fixtures", "D490");

    [Fact]
    public void FormNestedPastTheLimit_IsReportedNotDroppedSilently()
    {
        // deep_forms_40 nests form XObjects 40 levels deep; the raster builder's
        // limit is 32. Before H-9 the over-deep form was dropped with no signal.
        // It is now reported once as a skipped content operator naming the depth.
        List<PdfWarning> warnings = new List<PdfWarning>();
        using PdfDocument doc = PdfDocument.Open(
            IoPath.Combine(FixtureDir, "deep_forms_40.pdf"),
            new PdfOpenOptions { OnWarning = warnings.Add });

        new PageRasterizer(doc.Objects, new RenderOptions { Dpi = 72 }).Rasterize(doc.Pages[0]);

        warnings.Should().Contain(
            w => w.Kind == PdfWarningKind.ContentOperatorSkipped
                 && w.Subject == "form XObject"
                 && w.Reason.Contains("nested deeper than"),
            "a form nested past the limit must be reported, not dropped silently (H-9)");
    }
}
