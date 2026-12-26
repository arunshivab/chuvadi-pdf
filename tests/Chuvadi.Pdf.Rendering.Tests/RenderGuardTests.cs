// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.24 — embedding API: cancellation (A3) and limits (A4) on
// PageRasterizer.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Graphics;
using Chuvadi.Pdf.Primitives;
using Chuvadi.Pdf.Rendering.DisplayList;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Rendering.Tests;

public sealed class RenderGuardTests
{
    [Fact]
    public void Rasterize_StopsWhenCancelledFromInsideTheRender()
    {
        // 25,000 fills, an image the renderer must skip with a warning, 25,000
        // more fills. The warning is raised on the render thread while the page is
        // being processed, after the render has started, and its handler cancels
        // the token. So the cancellation provably arrives mid-render, at a fixed
        // point in the operator stream, with no timer and no second thread. Only a
        // poll AFTER that point can stop the render; the entry check cannot,
        // because the token is live (not cancelled) when the render begins. With
        // every mid-render check removed, Rasterize returns a buffer and this
        // fails. This replaces the 3.37.0 cp4 version, which (as the cp4 check
        // found, D-707) cancelled before the render started and so only exercised
        // the entry check; it needs no wall-clock time (D-715, 3.37.0 cp6).
        string fills = Repeat("0 0 1 1 re f\n", 25_000);
        using CancellationTokenSource cts = new CancellationTokenSource();
        int warnings = 0;
        using PdfDocument doc = OpenWithImage(fills + "q 10 0 0 10 0 0 cm /Im0 Do Q\n" + fills, _ =>
        {
            warnings++;
            cts.Cancel();
        });
        PageRasterizer rasterizer = new PageRasterizer(doc.Objects, new RenderOptions { Dpi = 72 });

        Action render = () => rasterizer.Rasterize(doc.Pages[0], cts.Token);

        cts.IsCancellationRequested.Should().BeFalse("the token is live when the render starts");
        render.Should().Throw<OperationCanceledException>(
            "a cancellation that arrives mid-render must stop it, not let it run to completion");
        warnings.Should().Be(1, "the cancellation came from inside the render");
    }

    [Fact]
    public void Rasterize_HonoursCancellationRaisedDuringPainting()
    {
        // The display-list build completes (the token is live but not yet
        // cancelled), then the render enters the PAINT phase, where the test-only
        // PaintOpObserver fires on the first painted operator and cancels the
        // token. The paint loop's own per-operator poll must then stop the render.
        // The 50 fills are ZERO-AREA (0 0 0 0 re f): each produces a paint
        // operator, but painting it covers no scanline rows, so the scanline-row
        // poll never fires — only the paint loop's own per-operator poll can stop
        // the render (D-731, T-1). An off-page fill would not do: it still reaches
        // a row poll, which would stop the render even with the per-op poll gone,
        // so the earlier on-page/off-page content left the per-op poll unpinned.
        // The observer cancels on the first op; with the poll present the render
        // stops before a second op is painted, so exactly one op is observed; with
        // the per-op poll removed the render runs all 50 ops to completion and this
        // fails. Every renderer warning is raised while the display list is BUILT,
        // so no public-API test can reach this poll — only the internal seam can.
        // (3.37.0 cp6, D-715 — internal test seam via InternalsVisibleTo, no public
        // API change; T-1 sharpening, cp8.)
        using PdfDocument doc = Open(Repeat("0 0 0 0 re f\n", 50));
        PageRasterizer rasterizer = new PageRasterizer(doc.Objects, new RenderOptions { Dpi = 72 });
        using CancellationTokenSource cts = new CancellationTokenSource();
        int paintedOps = 0;
        rasterizer.PaintOpObserver = () =>
        {
            paintedOps++;
            cts.Cancel();
        };

        Action render = () => rasterizer.Rasterize(doc.Pages[0], cts.Token);

        cts.IsCancellationRequested.Should().BeFalse("the token is live when the render starts");
        render.Should().Throw<OperationCanceledException>(
            "a cancellation raised during the paint phase must stop the render");
        paintedOps.Should().Be(1, "the per-operator poll stops the render right after the first op is observed");
    }

    [Fact]
    public void RasterizeToPngAndRenderRegion_HonourAnAlreadyCancelledToken()
    {
        using PdfDocument doc = Open("0 0 10 10 re f");
        PageRasterizer rasterizer = new PageRasterizer(doc.Objects);
        using CancellationTokenSource cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => rasterizer.RasterizeToPng(doc.Pages[0], cts.Token));
        Assert.ThrowsAny<OperationCanceledException>(
            () => rasterizer.RenderRegion(doc.Pages[0], new Rect(0, 0, 50, 50), 72, cts.Token));
    }

    [Fact]
    public void PageComplexityLimit_StopsTheRender()
    {
        using PdfDocument doc = Open(Repeat("0 0 1 1 re f\n", 5_000), new PdfLimits { MaxContentOperators = 1_000 });

        PdfLimitExceededException ex = Assert.Throws<PdfLimitExceededException>(
            () => new PageRasterizer(doc.Objects).Rasterize(doc.Pages[0]));

        ex.LimitName.Should().Be(nameof(PdfLimits.MaxContentOperators));
    }

    [Fact]
    public void OutputPixelLimit_IsCheckedBeforeAllocating()
    {
        using PdfDocument doc = Open("0 0 10 10 re f", new PdfLimits { MaxOutputPixels = 1_000_000 });

        PdfLimitExceededException ex = Assert.Throws<PdfLimitExceededException>(
            () => new PageRasterizer(doc.Objects, new RenderOptions { Dpi = 600 }).Rasterize(doc.Pages[0]));

        ex.LimitName.Should().Be(nameof(PdfLimits.MaxOutputPixels));
    }

    [Fact]
    public void DecompressionBomb_IsStoppedByTheDecodedSizeLimit()
    {
        // A content stream that inflates to 64 MiB of spaces.
        using PdfDocument doc = Open(new string(' ', 64 << 20), new PdfLimits { MaxDecodedStreamBytes = 8 << 20 }, flate: true);

        PdfLimitExceededException ex = Assert.Throws<PdfLimitExceededException>(
            () => new PageRasterizer(doc.Objects).Rasterize(doc.Pages[0]));

        ex.LimitName.Should().Be(nameof(PdfLimits.MaxDecodedStreamBytes));
        ex.Actual.Should().BeLessThan(16 << 20, "decoding stops soon after the limit");
    }

    [Fact]
    public void MemoryLimit_CountsTheOutputBuffer()
    {
        using PdfDocument doc = Open("0 0 10 10 re f", new PdfLimits { MaxMemoryBytes = 100_000 });

        Assert.Throws<PdfLimitExceededException>(
            () => new PageRasterizer(doc.Objects, new RenderOptions { Dpi = 72 }).Rasterize(doc.Pages[0]))
            .LimitName.Should().Be(nameof(PdfLimits.MaxMemoryBytes));
    }

    [Fact]
    public void WithoutLimits_RenderingIsUnchanged()
    {
        using PdfDocument doc = Open("1 0 0 rg 0 0 400 400 re f");

        PixelBuffer pixels = new PageRasterizer(doc.Objects, new RenderOptions { Dpi = 72 }).Rasterize(doc.Pages[0], CancellationToken.None);

        (byte b, byte _, byte r, byte _) = pixels.GetPixelBgra(10, 10);
        r.Should().Be(255);
        b.Should().Be(0);
    }

    [Fact]
    public void ADamagedFontProgram_DoesNotFailThePage()
    {
        // A CFF font whose charstrings were damaged (three bytes changed):
        // the bad glyphs draw nothing, the page still renders. Before 3.24 the
        // Type 2 interpreter's error failed the whole render.
        string path = System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures", "damaged_cff_glyph.pdf");
        using PdfDocument doc = PdfDocument.Open(path);

        PixelBuffer pixels = new PageRasterizer(doc.Objects, new RenderOptions { Dpi = 36 }).Rasterize(doc.Pages[0], CancellationToken.None);

        pixels.Width.Should().BeGreaterThan(0);
    }

    [Theory]
    [InlineData("/Shading<</S0 5 0 R>>", "/S0 sh", "<</ShadingType 2/ColorSpace/DeviceRGB/Coords[0 0 100 0]/Function 6 0 R>>",
        "<</FunctionType 3/Domain[0 1]/Functions[6 0 R]/Bounds[]/Encode[0 1]>>")]
    [InlineData("/ColorSpace<</C0 5 0 R>>", "/C0 cs 0 sc 0 0 10 10 re f", "[/Indexed 5 0 R 1 <000000>]", "null")]
    public void SelfReferentialFunctionsAndColourSpaces_DoNotOverflowTheStack(
        string resources, string content, string object5, string object6)
    {
        // Each of these recursed until the process died before 3.24.
        ArgumentNullException.ThrowIfNull(content);
        using PdfDocument doc = OpenWith(resources, content, object5, object6);

        Exception? thrown = Record.Exception(
            () => new PageRasterizer(doc.Objects, new RenderOptions { Dpi = 36 }).Rasterize(doc.Pages[0], CancellationToken.None));

        (thrown is null || thrown is PdfException).Should().BeTrue(thrown?.ToString());
    }

    [Fact]
    public void DeeplyNestedType4Function_DoesNotOverflowTheStack()
    {
        string program = new string('{', 100_000) + new string('}', 100_000);
        using PdfDocument doc = OpenWith(
            "/Shading<</S0 5 0 R>>", "/S0 sh",
            "<</ShadingType 2/ColorSpace/DeviceRGB/Coords[0 0 100 0]/Function 6 0 R>>",
            "<</FunctionType 4/Domain[0 1]/Range[0 1 0 1 0 1]/Length " + program.Length + ">>\nstream\n" + program + "\nendstream");

        Exception? thrown = Record.Exception(
            () => new PageRasterizer(doc.Objects, new RenderOptions { Dpi = 36 }).Rasterize(doc.Pages[0], CancellationToken.None));

        (thrown is null || thrown is PdfException).Should().BeTrue(thrown?.ToString());
    }

    [Fact]
    public void ObjectsNestedTooDeeply_AreRefusedAtParse()
    {
        string deep = new string('[', 50_000) + new string(']', 50_000);

        // In the page dictionary itself, so reading the page parses it.
        Assert.ThrowsAny<PdfParseException>(() => OpenWith("/X " + deep, "0 0 1 1 re f", "null", "null").Pages[0].Width.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void NestingRefusal_NamesTheObjectTheDepthAndTheLimit()
    {
        // Page (level 1) > /Resources (2) > 511 arrays (3 to 513).
        string deep = new string('[', 511) + new string(']', 511);

        PdfParseException ex = Assert.Throws<PdfParseException>(() => OpenWith("/X " + deep, "0 0 1 1 re f", "null", "null").Pages[0].Width.ToString(System.Globalization.CultureInfo.InvariantCulture));

        ex.Message.Should().StartWith("Object 3 0: A value is nested 513 levels deep; the limit is 512 levels.");
        ex.Offset.Should().NotBeNull();
    }

    [Fact]
    public void NestingRefusal_MeasuresDictionariesAndVeryDeepValues()
    {
        string dictionaries = string.Concat(Enumerable.Repeat("<</K ", 99_999)) + "<<>>" + string.Concat(Enumerable.Repeat(">>", 99_999));

        PdfParseException ex = Assert.Throws<PdfParseException>(() => OpenWith("/X " + dictionaries, "0 0 1 1 re f", "null", "null").Pages[0].Width.ToString(System.Globalization.CultureInfo.InvariantCulture));

        ex.Message.Should().StartWith("Object 3 0: A value is nested 100002 levels deep; the limit is 512 levels.");
    }

    [Fact]
    public void NestingAtTheLimit_IsStillRead()
    {
        // 510 arrays reach level 512: unchanged since 3.24.
        string deep = new string('[', 510) + new string(']', 510);

        using PdfDocument doc = OpenWith("/X " + deep, "0 0 1 1 re f", "null", "null");

        doc.Pages[0].Width.Should().Be(200);
    }

    [Fact]
    public async Task APageThatIsItsOwnParent_DoesNotHang()
    {
        // No MediaBox anywhere, and /Parent loops: the inherited lookup must
        // stop at the cycle.
        string[] bodies =
        {
            "<</Type/Catalog/Pages 2 0 R>>",
            "<</Type/Pages/Kids[3 0 R]/Count 1/Parent 2 0 R>>",
            "<</Type/Page/Parent 3 0 R/Contents 4 0 R>>",
            "<</Length 0>>\nstream\n\nendstream",
        };
        using PdfDocument doc = PdfDocument.Open(new MemoryStream(Encoding.Latin1.GetBytes(Assemble(bodies))), new PdfOpenOptions());

        Task work = Task.Run(() => Record.Exception(() => _ = doc.Pages[0].Width));
        Task finished = await Task.WhenAny(work, Task.Delay(TimeSpan.FromSeconds(10)));

        finished.Should().BeSameAs(work, "the lookup must terminate");
    }

    private static PdfDocument OpenWith(string resources, string content, string object5, string object6)
    {
        string[] bodies =
        {
            "<</Type/Catalog/Pages 2 0 R>>",
            "<</Type/Pages/Kids[3 0 R]/Count 1>>",
            "<</Type/Page/Parent 2 0 R/MediaBox[0 0 200 200]/Resources<<" + resources + ">>/Contents 4 0 R>>",
            "<</Length " + content.Length + ">>\nstream\n" + content + "\nendstream",
            object5,
            object6,
        };
        return PdfDocument.Open(new MemoryStream(Encoding.Latin1.GetBytes(Assemble(bodies))), new PdfOpenOptions());
    }

    private static string Assemble(string[] bodies)
    {
        StringBuilder sb = new StringBuilder("%PDF-1.7\n");
        List<int> offsets = new List<int>();
        for (int i = 0; i < bodies.Length; i++)
        {
            offsets.Add(sb.Length);
            sb.Append(i + 1).Append(" 0 obj\n").Append(bodies[i]).Append("\nendobj\n");
        }

        int xref = sb.Length;
        sb.Append("xref\n0 ").Append(bodies.Length + 1).Append("\n0000000000 65535 f \n");
        foreach (int off in offsets)
        {
            sb.Append(off.ToString("D10", System.Globalization.CultureInfo.InvariantCulture)).Append(" 00000 n \n");
        }

        sb.Append("trailer\n<</Size ").Append(bodies.Length + 1).Append("/Root 1 0 R>>\nstartxref\n").Append(xref).Append("\n%%EOF\n");
        return sb.ToString();
    }

    private static string Repeat(string s, int n)
    {
        StringBuilder sb = new StringBuilder(s.Length * n);
        for (int i = 0; i < n; i++)
        {
            sb.Append(s);
        }

        return sb.ToString();
    }

    // A one-page PDF whose content is drawn verbatim and whose single image
    // XObject (Im0) is a 2x2 DCTDecode image with deliberately invalid data, so
    // the renderer skips it and raises exactly one warning on the render thread.
    private static PdfDocument OpenWithImage(string content, Action<Chuvadi.Pdf.Primitives.PdfWarning> onWarning)
    {
        string[] bodies =
        {
            "<</Type/Catalog/Pages 2 0 R>>",
            "<</Type/Pages/Kids[3 0 R]/Count 1>>",
            "<</Type/Page/Parent 2 0 R/MediaBox[0 0 200 200]/Resources<</XObject<</Im0 5 0 R>>>>/Contents 4 0 R>>",
            "<</Length " + content.Length + ">>\nstream\n" + content + "\nendstream",
            "<</Type/XObject/Subtype/Image/Width 2/Height 2/ColorSpace/DeviceRGB/BitsPerComponent 8/Filter/DCTDecode/Length 4>>\nstream\nJUNK\nendstream",
        };
        return PdfDocument.Open(
            new MemoryStream(Encoding.Latin1.GetBytes(Assemble(bodies))),
            new PdfOpenOptions { OnWarning = onWarning });
    }

    private static PdfDocument Open(string content, PdfLimits? limits = null, bool flate = false)
    {
        byte[] data = Encoding.Latin1.GetBytes(content);
        string filter = string.Empty;
        if (flate)
        {
            using MemoryStream z = new MemoryStream();
            using (System.IO.Compression.ZLibStream zs = new System.IO.Compression.ZLibStream(z, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true))
            {
                zs.Write(data);
            }

            data = z.ToArray();
            filter = "/Filter/FlateDecode";
        }

        List<byte[]> bodies = new List<byte[]>
        {
            Encoding.Latin1.GetBytes("<</Type/Catalog/Pages 2 0 R>>"),
            Encoding.Latin1.GetBytes("<</Type/Pages/Kids[3 0 R]/Count 1>>"),
            Encoding.Latin1.GetBytes("<</Type/Page/Parent 2 0 R/MediaBox[0 0 400 400]/Contents 4 0 R>>"),
            Concat(Encoding.Latin1.GetBytes("<<" + filter + "/Length " + data.Length + ">>\nstream\n"), data, Encoding.Latin1.GetBytes("\nendstream")),
        };

        using MemoryStream ms = new MemoryStream();
        void Write(string s) => ms.Write(Encoding.Latin1.GetBytes(s));
        Write("%PDF-1.7\n");
        List<long> offsets = new List<long>();
        for (int i = 0; i < bodies.Count; i++)
        {
            offsets.Add(ms.Length);
            Write((i + 1) + " 0 obj\n");
            ms.Write(bodies[i]);
            Write("\nendobj\n");
        }

        long xref = ms.Length;
        Write("xref\n0 " + (bodies.Count + 1) + "\n0000000000 65535 f \n");
        foreach (long off in offsets)
        {
            Write(off.ToString("D10", System.Globalization.CultureInfo.InvariantCulture) + " 00000 n \n");
        }

        Write("trailer\n<</Size " + (bodies.Count + 1) + "/Root 1 0 R>>\nstartxref\n" + xref + "\n%%EOF\n");
        return PdfDocument.Open(new MemoryStream(ms.ToArray()), new PdfOpenOptions { Limits = limits });
    }

    private static byte[] Concat(params byte[][] parts)
    {
        using MemoryStream ms = new MemoryStream();
        foreach (byte[] p in parts)
        {
            ms.Write(p);
        }

        return ms.ToArray();
    }
}
