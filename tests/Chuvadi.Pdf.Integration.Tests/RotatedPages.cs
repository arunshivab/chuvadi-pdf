// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.38.0 (D-1029) — rotated, cropped test pages and where their ink is.

using System;
using System.Globalization;
using System.IO;
using System.Text;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Graphics;
using Chuvadi.Pdf.Rendering;
using FluentAssertions;

namespace Chuvadi.Pdf.Integration.Tests;

/// <summary>
/// Documents whose pages have MediaBox [0 0 400 600] and CropBox
/// [50 100 350 500]: a 300 x 400 page, shown as 400 x 300 at 90 and 270.
/// </summary>
internal static class RotatedPages
{
    internal const int Band = 36;

    private const double CropX = 50;
    private const double CropY = 100;
    private const double CropW = 300;
    private const double CropH = 400;

    internal static (double Width, double Height) ShownSize(int rotate) =>
        rotate is 90 or 270 ? (CropH, CropW) : (CropW, CropH);

    /// <summary>
    /// Opens a document with <paramref name="pages"/> pages, <c>/Rotate</c> on
    /// each page or inherited from the page tree root's parent node, and an
    /// optional black rectangle given in shown-page coordinates.
    /// </summary>
    internal static PdfDocument Open(
        int rotate, bool inherited, (double X, double Y, double W, double H)? square = null, int pages = 1)
    {
        string content = string.Empty;
        if (square is (double x, double y, double w, double h))
        {
            // Written in user space, as a real page is: no cm to undo the rotation.
            (double x1, double y1) = ToUserPoint(rotate, x, y);
            (double x2, double y2) = ToUserPoint(rotate, x + w, y + h);
            content = N(Math.Min(x1, x2)) + " " + N(Math.Min(y1, y2)) + " "
                + N(Math.Abs(x2 - x1)) + " " + N(Math.Abs(y2 - y1)) + " re f";
        }

        return OpenContent(rotate, inherited, content, pages);
    }

    /// <summary>Opens a document whose pages all carry <paramref name="content"/> (user space).</summary>
    internal static PdfDocument OpenContent(int rotate, bool inherited, string content, int pages = 1, string resources = "<<>>", bool cropped = true, string form = "")
    {
        TestPdf pdf = new TestPdf();
        int catalog = pdf.Reserve();
        int root = pdf.Reserve();
        int node = pdf.Reserve();

        // Object 4: a form XObject the page content can use.
        pdf.AddStream("<</Type/XObject/Subtype/Form/BBox[0 0 400 600]>>", form);
        int contents = pdf.AddStream("<<>>", content);
        string rotateEntry = "/Rotate " + rotate.ToString(CultureInfo.InvariantCulture);
        StringBuilder kids = new StringBuilder();
        for (int i = 0; i < pages; i++)
        {
            int page = pdf.Add("<</Type/Page/Parent " + node.ToString(CultureInfo.InvariantCulture)
                + " 0 R/MediaBox[0 0 400 600]" + (cropped ? "/CropBox[50 100 350 500]" : string.Empty) + "/Resources" + resources + "/Contents "
                + contents.ToString(CultureInfo.InvariantCulture) + " 0 R" + (inherited ? string.Empty : rotateEntry) + ">>");
            kids.Append(page.ToString(CultureInfo.InvariantCulture)).Append(" 0 R ");
        }

        // The rotation is inherited through two levels: root node, inner node, page.
        string count = "/Count " + pages.ToString(CultureInfo.InvariantCulture);
        pdf.Set(catalog, "<</Type/Catalog/Pages " + root.ToString(CultureInfo.InvariantCulture) + " 0 R>>");
        pdf.Set(root, "<</Type/Pages/Kids[" + node.ToString(CultureInfo.InvariantCulture) + " 0 R]" + count + (inherited ? rotateEntry : string.Empty) + ">>");
        pdf.Set(node, "<</Type/Pages/Parent " + root.ToString(CultureInfo.InvariantCulture) + " 0 R/Kids[" + kids + "]" + count + ">>");
        return TestPdf.Open(pdf.Build(catalog));
    }

    /// <summary>Opens a one-page unrotated document of the given size: what a rotated page should look like.</summary>
    internal static PdfDocument OpenUpright((double Width, double Height) size)
    {
        TestPdf pdf = new TestPdf();
        int catalog = pdf.Reserve();
        int root = pdf.Reserve();
        int page = pdf.Add("<</Type/Page/Parent 2 0 R/MediaBox[0 0 " + N(size.Width) + " " + N(size.Height) + "]/Resources<<>>>>");
        pdf.Set(catalog, "<</Type/Catalog/Pages 2 0 R>>");
        pdf.Set(root, "<</Type/Pages/Kids[" + page.ToString(CultureInfo.InvariantCulture) + " 0 R]/Count 1>>");
        return TestPdf.Open(pdf.Build(catalog));
    }

    /// <summary>
    /// The matrix from shown-page to user coordinates, worked out here from
    /// Table 30 (clockwise rotation) and not taken from the library.
    /// </summary>
    internal static string ToUser(int rotate) => rotate switch
    {
        90 => "0 1 -1 0 " + N(CropX + CropW) + " " + N(CropY),
        180 => "-1 0 0 -1 " + N(CropX + CropW) + " " + N(CropY + CropH),
        270 => "0 -1 1 0 " + N(CropX) + " " + N(CropY + CropH),
        _ => "1 0 0 1 " + N(CropX) + " " + N(CropY),
    };

    /// <summary>A shown-page point in user space; the same mapping as <see cref="ToUser"/>.</summary>
    internal static (double X, double Y) ToUserPoint(int rotate, double x, double y) => rotate switch
    {
        90 => (CropX + CropW - y, CropY + x),
        180 => (CropX + CropW - x, CropY + CropH - y),
        270 => (CropX + y, CropY + CropH - x),
        _ => (CropX + x, CropY + y),
    };

    private static string N(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
}

/// <summary>The bounds of the dark pixels of a page as a viewer shows it, at 72 dpi, top-left origin.</summary>
internal readonly record struct InkBox(int Left, int Top, int Right, int Bottom)
{
    internal int Width => Right - Left;

    internal int Height => Bottom - Top;

    internal double CentreX => (Left + Right) / 2.0;

    internal static InkBox OfPage(byte[] pdf, int pageIndex)
    {
        using PdfDocument doc = PdfDocument.Open(new MemoryStream(pdf));
        PixelBuffer px = new PageRasterizer(doc.Objects, new RenderOptions
        {
            Dpi = 72,
            ApplyPageRotation = true,
        }).Rasterize(doc.Pages[pageIndex]);
        int left = int.MaxValue;
        int top = int.MaxValue;
        int right = -1;
        int bottom = -1;
        for (int y = 0; y < px.Height; y++)
        {
            for (int x = 0; x < px.Width; x++)
            {
                if (px.GetPixelBgra(x, y).B < 128)
                {
                    left = Math.Min(left, x);
                    right = Math.Max(right, x);
                    top = Math.Min(top, y);
                    bottom = Math.Max(bottom, y);
                }
            }
        }

        right.Should().BeGreaterThan(-1, "something was drawn on the shown page");
        return new InkBox(left, top, right + 1, bottom + 1);
    }

    internal void ShouldBeAFooterOn((double Width, double Height) shown)
    {
        Width.Should().BeGreaterThan(Height * 3, "the text reads left to right on the shown page");
        Top.Should().BeGreaterThan((int)shown.Height - 45, "it is in the bottom band of the shown page");
        CentreX.Should().BeApproximately(shown.Width / 2, 4, "it is centred on the shown page");
    }
}
