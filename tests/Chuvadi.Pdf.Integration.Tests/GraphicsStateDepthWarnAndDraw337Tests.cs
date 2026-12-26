// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §8.4.2 — Graphics state (q/Q)
// PHASE: 3.37.0 (D-421 / D-436 B; A2, D-815) — a page whose graphics-state
//        nesting exceeds MaxGraphicsStateDepth renders (raster + SVG) AND is text-
//        extracted with a warning instead of throwing. MaxContentOperators and
//        MaxMemoryBytes still bound the walk.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Primitives;
using Chuvadi.Pdf.Rendering.DisplayList;
using Chuvadi.Pdf.Svg;
using Chuvadi.Pdf.Text;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Integration.Tests;

public sealed class GraphicsStateDepthWarnAndDraw337Tests
{
    private const string Resources = "<<>>";

    // 300 unbalanced "q" (over the default 256), then a visible blue box.
    private static readonly string DeepQContent =
        string.Concat(Enumerable.Repeat("q ", 300)) + "0 0 1 rg 20 20 160 160 re f";

    [Fact]
    public void SvgRender_DeepGraphicsState_WarnsAndDraws()
    {
        List<PdfWarning> warnings = new List<PdfWarning>();
        using PdfDocument doc = TestPdf.Open(TestPdf.OnePage(DeepQContent, Resources, Array.Empty<string>()), warnings);

        string svg = new SvgRenderer().RenderPage(doc, 0);

        svg.Should().NotBeNullOrEmpty("SVG renders the page instead of throwing");
        warnings.Should().Contain(w => w.Kind == PdfWarningKind.GraphicsStateDepthExceeded,
            "the over-deep nesting is warned, not fatal");
    }

    [Fact]
    public void RasterRender_DeepGraphicsState_DrawsWithoutThrowing()
    {
        using PdfDocument doc = TestPdf.Open(TestPdf.OnePage(DeepQContent, Resources, Array.Empty<string>()));

        int ink = TestPdf.Ink(doc, AnnotationMode.View, 20, 20, 180, 180);

        ink.Should().BeGreaterThan(1000, "the box is rasterized despite the deep nesting");
    }

    [Fact]
    public void TextExtraction_DeepGraphicsState_WarnsAndContinues()
    {
        // A2 (D-815): extraction now warns and keeps going past the depth limit,
        // as the render paths do, instead of throwing (3.36.0 returned empty text;
        // d540 threw). MaxContentOperators (50M) and MaxMemoryBytes (2 GiB) still
        // bound the walk, so this is not an unbounded DoS.
        List<PdfWarning> warnings = new List<PdfWarning>();
        using PdfDocument doc = TestPdf.Open(TestPdf.OnePage(DeepQContent, Resources, Array.Empty<string>()), warnings);
        TextExtractor extractor = new TextExtractor(doc.Objects);

        Action act = () => extractor.ExtractText(doc.Pages[0]);

        act.Should().NotThrow("extraction warns and keeps going past the depth limit");
        warnings.Should().Contain(w => w.Kind == PdfWarningKind.GraphicsStateDepthExceeded,
            "the over-deep nesting is warned, not fatal");
    }

    // F-1 (D-830): a 20 KB page of 10,000,000 unbalanced "q" must stay bounded in
    // memory on every warn-branch path. d541 kept a graphics-state copy per "q"
    // (not charged to MaxMemoryBytes), so this file took ~2.5 GB in extraction and
    // ran the renderers / text-runs / search out of a 3 GB heap, where 3.36.0's
    // renderers refused it at once. With the overflow-count fix the sink's and the
    // parser's state stacks are capped at the limit, so every path completes well
    // under 200 MB, produces the same output, and raises one
    // GraphicsStateDepthExceeded warning. (Deliberately heavy: it walks 10M
    // operators per path.)
    private const int TenMillionQ = 10_000_000;
    private const long MemoryBound = 200L * 1024 * 1024;
    private const string TextResources =
        "<</Font<</F1<</Type/Font/Subtype/Type1/BaseFont/Helvetica>>>>>>";

    private static string DeepQWithText()
    {
        StringBuilder sb = new StringBuilder((TenMillionQ * 2) + 64);
        for (int i = 0; i < TenMillionQ; i++)
        {
            sb.Append("q ");
        }

        sb.Append("BT /F1 12 Tf 10 180 Td (HELLO) Tj ET");
        return sb.ToString();
    }

    // Run `op` on a worker thread while sampling the peak *live* managed heap;
    // return the peak growth over a forced-collection baseline. Each sample forces a
    // full collection so transient tokeniser garbage is not counted — only live
    // objects. The fix keeps the live set at a few tens of MB (the state stack is
    // capped at the limit); without it the live graphics-state copies accumulate and
    // push it into the gigabytes.
    private static long PeakManagedGrowth(Action op)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        long baseline = GC.GetTotalMemory(forceFullCollection: true);
        long peak = baseline;
        Exception? failure = null;
        Thread worker = new Thread(() =>
        {
            try
            {
                op();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        worker.Start();
        while (worker.IsAlive)
        {
            long now = GC.GetTotalMemory(forceFullCollection: true);
            if (now > peak)
            {
                peak = now;
            }

            Thread.Sleep(50);
        }

        worker.Join();
        if (failure is not null)
        {
            throw new InvalidOperationException("the path threw instead of completing", failure);
        }

        return peak - baseline;
    }

    private static int DrainSearch(PdfDocument document, string query)
    {
        int hits = 0;
        System.Collections.Generic.IAsyncEnumerator<SearchMatch> e =
            DocumentSearch.SearchAsync(document, query).GetAsyncEnumerator();
        try
        {
            while (e.MoveNextAsync().AsTask().GetAwaiter().GetResult())
            {
                hits++;
            }
        }
        finally
        {
            e.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }

        return hits;
    }

    [Fact]
    public void DeepGraphicsState_TenMillionUnbalancedQ_MemoryBoundedOnEveryWarnPath()
    {
        byte[] bytes = TestPdf.OnePage(DeepQWithText(), TextResources, Array.Empty<string>());

        // 1. text extraction
        List<PdfWarning> extractWarnings = new List<PdfWarning>();
        string? text = null;
        using (PdfDocument doc = TestPdf.Open(bytes, extractWarnings))
        {
            TextExtractor extractor = new TextExtractor(doc.Objects);
            PeakManagedGrowth(() => text = extractor.ExtractText(doc.Pages[0]))
                .Should().BeLessThan(MemoryBound, "ExtractText must stay bounded past the depth limit");
        }

        text.Should().Contain("HELLO", "the text after the deep nesting is still extracted");
        extractWarnings.Should().Contain(w => w.Kind == PdfWarningKind.GraphicsStateDepthExceeded);

        // 2. GetTextRuns
        List<PdfWarning> runWarnings = new List<PdfWarning>();
        IReadOnlyList<TextRun>? runs = null;
        using (PdfDocument doc = TestPdf.Open(bytes, runWarnings))
        {
            PeakManagedGrowth(() => runs = doc.GetTextRuns(0))
                .Should().BeLessThan(MemoryBound, "GetTextRuns must stay bounded past the depth limit");
        }

        runs.Should().NotBeNull();
        runWarnings.Should().Contain(w => w.Kind == PdfWarningKind.GraphicsStateDepthExceeded);

        // 3. DocumentSearch
        List<PdfWarning> searchWarnings = new List<PdfWarning>();
        int hits = 0;
        using (PdfDocument doc = TestPdf.Open(bytes, searchWarnings))
        {
            PeakManagedGrowth(() => hits = DrainSearch(doc, "HELLO"))
                .Should().BeLessThan(MemoryBound, "DocumentSearch must stay bounded past the depth limit");
        }

        hits.Should().BeGreaterThan(0, "the text is found after the deep nesting");
        searchWarnings.Should().Contain(w => w.Kind == PdfWarningKind.GraphicsStateDepthExceeded);

        // 4. raster render
        List<PdfWarning> rasterWarnings = new List<PdfWarning>();
        int ink = 0;
        using (PdfDocument doc = TestPdf.Open(bytes, rasterWarnings))
        {
            PeakManagedGrowth(() => ink = TestPdf.Ink(doc, AnnotationMode.View, 0, 0, 200, 200))
                .Should().BeLessThan(MemoryBound, "raster render must stay bounded past the depth limit");
        }

        ink.Should().BeGreaterThan(0, "the page is rasterized despite the deep nesting");
        rasterWarnings.Should().Contain(w => w.Kind == PdfWarningKind.GraphicsStateDepthExceeded);

        // 5. SVG render
        List<PdfWarning> svgWarnings = new List<PdfWarning>();
        string? svg = null;
        using (PdfDocument doc = TestPdf.Open(bytes, svgWarnings))
        {
            PeakManagedGrowth(() => svg = new SvgRenderer().RenderPage(doc, 0))
                .Should().BeLessThan(MemoryBound, "SVG render must stay bounded past the depth limit");
        }

        svg.Should().NotBeNullOrEmpty("the page renders to SVG despite the deep nesting");
        svgWarnings.Should().Contain(w => w.Kind == PdfWarningKind.GraphicsStateDepthExceeded);
    }
}
