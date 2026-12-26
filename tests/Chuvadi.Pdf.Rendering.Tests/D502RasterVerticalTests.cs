// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// D-502: the raster renderer drew every Type0 font whose /Encoding is an
// EMBEDDED CMap stream with /WMode 1 HORIZONTALLY, with no warning — its
// internal CurrentEncodingCMap only recognised predefined /Encoding names. The
// vertical check now also consults PdfFont.IsVertical (which reads the embedded
// CMap's writing mode), so the column renders vertically. This test rasterises
// the vertical embedded-CMap probe and asserts the inked region is a tall,
// narrow column (height clearly greater than width), which it was not when the
// run was laid out left-to-right.

using IoPath = System.IO.Path;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Graphics;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Rendering.Tests;

public sealed class D502RasterVerticalTests
{
    private static readonly string FixtureDir = IoPath.Combine(System.AppContext.BaseDirectory, "Fixtures", "D502");

    [Fact]
    public void VerticalEmbeddedCMap_RastersAsAColumn_NotARow()
    {
        using PdfDocument doc = PdfDocument.Open(IoPath.Combine(FixtureDir, "c1b_embcmap_v.pdf"));
        PixelBuffer page = new PageRasterizer(doc.Objects, new RenderOptions { Dpi = 72 }).Rasterize(doc.Pages[0]);

        int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
        for (int y = 0; y < page.Height; y++)
        {
            for (int x = 0; x < page.Width; x++)
            {
                (byte b, byte g, byte r, byte _) = page.GetPixelBgra(x, y);
                if (r < 200 || g < 200 || b < 200)   // any non-near-white ink
                {
                    if (x < minX) { minX = x; }
                    if (x > maxX) { maxX = x; }
                    if (y < minY) { minY = y; }
                    if (y > maxY) { maxY = y; }
                }
            }
        }

        (maxX >= minX).Should().BeTrue("the vertical column must leave some ink on the page");
        int inkWidth = maxX - minX + 1;
        int inkHeight = maxY - minY + 1;
        inkHeight.Should().BeGreaterThan(inkWidth,
            "a /WMode 1 embedded-CMap column must rasterise as a tall, narrow column, not a wide row (D-502)");
    }
}
