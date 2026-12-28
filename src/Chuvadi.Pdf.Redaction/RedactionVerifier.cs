// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §9.4 (text), §8.9 (images), §8.5 (paths), §12.5 (annotations)
// PHASE: Redaction — verify-removal / extract-within-rectangle (PDF-03).

using System;
using System.Collections.Generic;
using System.Text;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Fonts;
using Chuvadi.Pdf.Graphics;
using Chuvadi.Pdf.Primitives;
using Chuvadi.Pdf.Rendering.DisplayList;

namespace Chuvadi.Pdf.Redaction;

/// <summary>The kind of content found inside a region.</summary>
public enum RedactionSurvivorKind
{
    /// <summary>A visible glyph (its approximate ink box meets the region).</summary>
    Text,

    /// <summary>
    /// A painted image whose placement meets the region and whose pixels there
    /// are not blanked (a partly redacted image with only blank pixels inside
    /// the region is not reported).
    /// </summary>
    Image,

    /// <summary>A painted path (fill or stroke ink) that meets the region.</summary>
    Path,

    /// <summary>
    /// An annotation whose rectangle meets the region, or (for
    /// <see cref="RedactionVerifier.VerifyPatterns"/>) whose appearance or
    /// text entries match a pattern.
    /// </summary>
    Annotation,

    /// <summary>
    /// Text outside the page content that matches a pattern (3.35.0): a
    /// string anywhere in the document (bookmark title, document
    /// information, action, name, alternate text), the XMP metadata, a
    /// script, or replacement text in a content stream. Reported by
    /// <see cref="RedactionVerifier.VerifyPatterns"/> with page index -1.
    /// </summary>
    DocumentText,

    /// <summary>
    /// An attachment (embedded file) that matches a pattern, or that cannot
    /// be read as text and so cannot be checked (then
    /// <see cref="RedactionSurvivor.Text"/> is null) (3.35.0). Reported by
    /// <see cref="RedactionVerifier.VerifyPatterns"/> with page index -1.
    /// </summary>
    Attachment,

    /// <summary>
    /// A shading painted (with <c>sh</c>, or as a shading-pattern fill) that
    /// meets the region (3.35.0).
    /// </summary>
    Shading,
}

/// <summary>One piece of content found inside a region.</summary>
public sealed class RedactionSurvivor
{
    internal RedactionSurvivor(int pageIndex, RedactionSurvivorKind kind, RectangleF bounds, string? text)
    {
        PageIndex = pageIndex;
        Kind = kind;
        Bounds = bounds;
        Text = text;
    }

    /// <summary>
    /// Gets the zero-based page index, or -1 for content outside the pages
    /// (<see cref="RedactionSurvivorKind.DocumentText"/> and
    /// <see cref="RedactionSurvivorKind.Attachment"/>).
    /// </summary>
    public int PageIndex { get; }

    /// <summary>Gets what kind of content this is.</summary>
    public RedactionSurvivorKind Kind { get; }

    /// <summary>
    /// Gets the content's bounding box in page space (points, origin
    /// bottom-left); empty for content outside the pages.
    /// </summary>
    public RectangleF Bounds { get; }

    /// <summary>
    /// Gets the text: the glyph's Unicode for <see cref="RedactionSurvivorKind.Text"/>,
    /// the annotation's <c>/Contents</c> for <see cref="RedactionSurvivorKind.Annotation"/>,
    /// otherwise null. For <see cref="RedactionVerifier.VerifyPatterns"/>, the
    /// matched text (null for an annotation, and for an attachment that
    /// could not be checked).
    /// </summary>
    public string? Text { get; }
}

/// <summary>The result of verifying that redaction regions are empty.</summary>
public sealed class RedactionVerification
{
    internal RedactionVerification(IReadOnlyList<RedactionSurvivor> survivors, IReadOnlyList<int>? uncertainPages = null)
    {
        Survivors = survivors;
        UncertainPages = uncertainPages ?? Array.Empty<int>();
    }

    /// <summary>Gets everything still found inside the regions.</summary>
    public IReadOnlyList<RedactionSurvivor> Survivors { get; }

    /// <summary>
    /// Gets the zero-based indices of the pages that cannot be verified (3.38.0):
    /// the file does not state the widths of some of their text (see
    /// <see cref="PageRedactionReport.UncertainTextRunsRemoved"/>), so where it is
    /// drawn depends on the viewer, and it may be inside a region. The text need
    /// not be among <see cref="Survivors"/>. Text in a form drawn on several pages
    /// counts for the first. Empty for a file that
    /// <see cref="Redactor.ApplyWithReport"/> wrote with the same rectangles.
    /// </summary>
    public IReadOnlyList<int> UncertainPages { get; }

    /// <summary>
    /// Gets whether nothing survives inside any region. False, since 3.38.0, also
    /// when that cannot be told (<see cref="UncertainPages"/>).
    /// </summary>
    public bool IsClean => Survivors.Count == 0 && UncertainPages.Count == 0;

    /// <summary>Gets the surviving glyph text, concatenated in page and drawing order.</summary>
    public string SurvivingText
    {
        get
        {
            StringBuilder sb = new StringBuilder();
            foreach (RedactionSurvivor s in Survivors)
            {
                if (s.Kind == RedactionSurvivorKind.Text)
                {
                    sb.Append(s.Text);
                }
            }

            return sb.ToString();
        }
    }
}

/// <summary>
/// Checks what a document still paints inside given regions, using the same
/// display list the renderers draw — page content, form XObjects, Type 3
/// glyphs and annotation appearances included. Run it on a redacted document
/// with the redaction rectangles to confirm nothing visible remains (the
/// redaction overlay rectangle itself is ignored); or use
/// <see cref="ExtractWithin"/> on any document to list what a region holds.
/// </summary>
/// <remarks>
/// Text is matched per glyph on the same box the redactor uses to decide
/// removal (the middle of the glyph's advance, 0.2–0.8, from just below the
/// baseline to 0.7 em), so a neighbouring glyph that merely abuts a rectangle
/// is not reported and a glyph the redactor would not remove does not raise a
/// false alarm. Invisible and clip-only text (render modes 3 and 7) <em>are</em>
/// reported (3.37.0, D-434 / RED-09): their bytes are still extractable, so
/// unremoved invisible text in a region is a leak. Fully transparent paint is
/// not reported. A shading is reported when its clip covers part of a region
/// (3.35.0). <see cref="RedactionVerifier.VerifyPatterns"/> checks a pattern
/// redaction (3.35.0).
/// </remarks>
public static class RedactionVerifier
{
    /// <summary>
    /// Verifies that the regions of <paramref name="rectangles"/> are empty in
    /// <paramref name="document"/> (typically the redaction output).
    /// </summary>
    /// <param name="document">The document to inspect.</param>
    /// <param name="rectangles">The regions that must be empty.</param>
    /// <returns>The verification result.</returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
    public static RedactionVerification Verify(PdfDocument document, IReadOnlyList<RedactionRect> rectangles)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(rectangles);

        Dictionary<int, List<RectangleF>> byPage = new Dictionary<int, List<RectangleF>>();
        foreach (RedactionRect rect in rectangles)
        {
            ArgumentNullException.ThrowIfNull(rect);
            if (rect.PageIndex < 0 || rect.PageIndex >= document.PageCount)
            {
                continue;
            }

            if (!byPage.TryGetValue(rect.PageIndex, out List<RectangleF>? list))
            {
                list = new List<RectangleF>();
                byPage[rect.PageIndex] = list;
            }

            list.Add(rect.Bounds);
        }

        List<RedactionSurvivor> survivors = new List<RedactionSurvivor>();
        List<int> pages = new List<int>(byPage.Keys);
        pages.Sort();
        HashSet<int> doubtful = new HashSet<int>();
        foreach (int page in pages)
        {
            if (Inspect(document, page, byPage[page], ignoreOverlays: true, survivors))
            {
                doubtful.Add(page);
            }
        }

        return new RedactionVerification(survivors, FindUncertainPages(document, rectangles, doubtful));
    }

    /// <summary>
    /// Verifies that nothing in <paramref name="document"/> (typically the
    /// output of a pattern redaction) still matches
    /// <paramref name="patterns"/> (3.35.0): on each page the patterns apply
    /// to, the text a viewer shows, matched as <see cref="Redactor"/> matches
    /// it (across text operators, in form XObjects, tiling-pattern cells,
    /// Type 3 glyphs and annotation appearances, with or without the spaces
    /// the layout implies), and the annotations' text entries and actions;
    /// and, for the patterns with no page list, everything outside the page
    /// content: every string in the document's objects, the XMP metadata,
    /// scripts, replacement text (<c>/ActualText</c>, <c>/Alt</c>, <c>/E</c>)
    /// in content streams, and attachments. An attachment that cannot be read
    /// as text is reported as a survivor with no text, since it cannot be
    /// checked.
    /// </summary>
    /// <param name="document">The document to inspect.</param>
    /// <param name="patterns">The patterns that must not match.</param>
    /// <returns>The verification result: one survivor per match.</returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
    public static RedactionVerification VerifyPatterns(PdfDocument document, IReadOnlyList<PatternRule> patterns)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(patterns);
        foreach (PatternRule rule in patterns)
        {
            ArgumentNullException.ThrowIfNull(rule);
        }

        return new RedactionVerification(PatternVerifier.Find(document, patterns));
    }

    /// <summary>
    /// Lists everything page <paramref name="pageIndex"/> paints inside
    /// <paramref name="region"/>: glyphs, images, paths and annotations.
    /// </summary>
    /// <param name="document">The document to inspect.</param>
    /// <param name="pageIndex">Zero-based page index.</param>
    /// <param name="region">The region, in page space (points, origin bottom-left).</param>
    /// <returns>The content found, in drawing order.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="document"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when the page index is out of range.</exception>
    public static IReadOnlyList<RedactionSurvivor> ExtractWithin(PdfDocument document, int pageIndex, RectangleF region)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (pageIndex < 0 || pageIndex >= document.PageCount)
        {
            throw new ArgumentOutOfRangeException(nameof(pageIndex), pageIndex, "Page index is outside the document.");
        }

        List<RedactionSurvivor> found = new List<RedactionSurvivor>();
        Inspect(document, pageIndex, new List<RectangleF> { region }, ignoreOverlays: false, found);
        return found;
    }

    // 3.38.0 (D-1114): of the pages that show text whose widths the file does not
    // state, those where such text may be inside a region.
    private static List<int> FindUncertainPages(
        PdfDocument document, IReadOnlyList<RedactionRect> rectangles, HashSet<int> doubtful)
    {
        if (doubtful.Count == 0)
        {
            return new List<int>();
        }

        List<RedactionRect> onThem = new List<RedactionRect>();
        foreach (RedactionRect rect in rectangles)
        {
            if (doubtful.Contains(rect.PageIndex))
            {
                onThem.Add(rect);
            }
        }

        try
        {
            return Redactor.FindUncertainText(document, onThem);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            // It cannot be worked out (a damaged stream, say): none of these pages
            // can be called clean.
            List<int> all = new List<int>(doubtful);
            all.Sort();
            return all;
        }
    }

    // Whether a list shows text whose widths the file does not state.
    private static bool ShowsDoubtfulText(
        PageDisplayList list, PdfDocument document, Dictionary<DisplayListFont, WidthDoubt?> doubts, int depth)
    {
        foreach (RenderOp op in list)
        {
            switch (op)
            {
                case TextOp { Font: null } text when text.Glyphs.Count > 0:
                    return true;
                case TextOp { Font: DisplayListFont font } text:
                    if (!doubts.TryGetValue(font, out WidthDoubt? doubt))
                    {
                        doubt = WidthDoubt.Of(font.Dictionary, DecoderOf(font, document), document.Objects);
                        doubts[font] = doubt;
                    }

                    if (doubt is null)
                    {
                        break;
                    }

                    foreach (DisplayListGlyph glyph in text.Glyphs)
                    {
                        if (glyph.CodeLength > 0 && (doubt.Less(glyph.Code) > 0 || doubt.More(glyph.Code) > 0))
                        {
                            return true;
                        }
                    }

                    break;
                case TilingPatternOp pattern when depth < 8 && ShowsDoubtfulText(pattern.Cell, document, doubts, depth + 1):
                case Type3UseOp glyphUse when depth < 8 && ShowsDoubtfulText(glyphUse.Glyph, document, doubts, depth + 1):
                    return true;
            }
        }

        return false;
    }

    private static PdfFont? DecoderOf(DisplayListFont font, PdfDocument document)
    {
        try
        {
            return PdfFont.FromDictionary(font.Dictionary, document.Objects);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
        {
            return null;
        }
    }

    // Lists what a page paints inside the regions. Returns whether the page shows
    // text whose widths the file does not state.
    private static bool Inspect(
        PdfDocument document, int pageIndex, List<RectangleF> regions, bool ignoreOverlays,
        List<RedactionSurvivor> into)
    {
        // Hidden layers are still in the file: verification sees every layer.
        PageDisplayList list = DisplayListBuilder.Build(document, pageIndex, OptionalContentVisibility.AllVisible);
        InspectList(list, AffineMatrix.Identity, pageIndex, regions, ignoreOverlays, into, 0);
        InspectAnnotations(document, pageIndex, regions, into);
        return ShowsDoubtfulText(list, document, new Dictionary<DisplayListFont, WidthDoubt?>(), 0);
    }

    private static void InspectList(
        PageDisplayList list, AffineMatrix outer, int pageIndex, List<RectangleF> regions,
        bool ignoreOverlays, List<RedactionSurvivor> into, int depth)
    {
        // The latest clip in each transform scope: a tiling pattern paints
        // only inside the clip that precedes it (its filled path).
        Stack<ClipOp?> clips = new Stack<ClipOp?>();
        ClipOp? clip = null;

        // Every clip in effect, for shadings (3.35.0).
        Stack<List<ClipOp>> allClipsStack = new Stack<List<ClipOp>>();
        List<ClipOp> allClips = new List<ClipOp>();
        foreach (RenderOp op in list)
        {
            switch (op)
            {
                case TransformOp t when t.Push:
                    clips.Push(clip);
                    allClipsStack.Push(allClips);
                    allClips = new List<ClipOp>(allClips);
                    break;
                case TransformOp:
                    clip = clips.Count > 0 ? clips.Pop() : null;
                    allClips = allClipsStack.Count > 0 ? allClipsStack.Pop() : new List<ClipOp>();
                    break;
                case ClipOp c:
                    clip = c;
                    allClips.Add(c);
                    break;
                case TilingPatternOp tp when depth < 8 && (clip is null || ClipMeetsRegions(clip, outer, regions)):
                    InspectTiles(tp, outer, pageIndex, regions, ignoreOverlays, into, depth);
                    break;
                case TextOp t:
                    InspectText(t, outer, pageIndex, regions, into);
                    break;
                case ImageOp img when img.Alpha > 0:
                    AffineMatrix placement = img.Transform.Multiply(outer);
                    List<(double X, double Y)> quad = Quad(placement, 0, 0, 1, 1);
                    foreach (RectangleF r in regions)
                    {
                        if (PolygonMeetsRect(quad, r) && !IsImageBlankWithin(img, placement, r))
                        {
                            into.Add(new RedactionSurvivor(pageIndex, RedactionSurvivorKind.Image, Bounds(quad), null));
                            break;
                        }
                    }

                    break;
                case PathOp p when !p.Geometry.IsEmpty:
                    InspectPath(p, outer, pageIndex, regions, ignoreOverlays, into);
                    break;
                case Type3UseOp g when depth < 8:
                    InspectList(g.Glyph, g.Composition.Multiply(outer), pageIndex, regions, ignoreOverlays, into, depth + 1);
                    break;
                case ShadingOp shading when shading.Opacity > 0:
                    // 3.35.0 (audit RED-08): a shading paints its clip.
                    foreach (RectangleF r in regions)
                    {
                        if (ClipsCoverPartOf(allClips, outer, r))
                        {
                            into.Add(new RedactionSurvivor(pageIndex, RedactionSurvivorKind.Shading, r, null));
                            break;
                        }
                    }

                    break;
            }
        }
    }

    // A partly redacted image keeps its pixels outside the region; it is
    // clean when every pixel whose cell reaches into the region is blank:
    // all colour samples zero (raw samples only), or fully transparent in
    // its soft mask or stencil over colour samples that are one value across
    // the whole image (a stencil's fill colour), so no picture hides under
    // zero alpha.
    private static bool IsImageBlankWithin(ImageOp img, AffineMatrix placement, RectangleF r)
    {
        double det = (placement.A * placement.D) - (placement.B * placement.C);
        if (Math.Abs(det) < 1e-12 || img.Format != ImageFormat.Raw || img.Width <= 0 || img.Height <= 0)
        {
            return false;
        }

        AffineMatrix inverse = new AffineMatrix(
            placement.D / det,
            -placement.B / det,
            -placement.C / det,
            placement.A / det,
            ((placement.C * placement.F) - (placement.D * placement.E)) / det,
            ((placement.B * placement.E) - (placement.A * placement.F)) / det);
        List<(double X, double Y)> unitRegion = Quad(inverse, r.X, r.Y, r.Right, r.Top);
        double minU = double.PositiveInfinity, minV = double.PositiveInfinity;
        double maxU = double.NegativeInfinity, maxV = double.NegativeInfinity;
        foreach ((double u, double v) in unitRegion)
        {
            minU = Math.Min(minU, u);
            minV = Math.Min(minV, v);
            maxU = Math.Max(maxU, u);
            maxV = Math.Max(maxV, v);
        }

        // A palette image expanded to colour: its blanked pixels are index
        // zero, whatever colour the palette gives that index.
        if (img.IndexSamples is byte[] indices && indices.LongLength >= (long)img.Width * img.Height
            && CellsBlank(placement, r, img.Width, img.Height, minU, minV, maxU, maxV,
                (col, row) => indices[(row * img.Width) + col] == 0))
        {
            return true;
        }

        int pixelBits = RawPixelBits(img);
        if (pixelBits <= 0)
        {
            return false;
        }

        long rowBytes = (((long)img.Width * pixelBits) + 7) / 8;
        byte[] data = img.PixelData;

        // Every colour sample in the region zero.
        bool coloursZero = CellsBlank(placement, r, img.Width, img.Height, minU, minV, maxU, maxV,
            (col, row) => PixelEquals(data, rowBytes, pixelBits, col, row));
        if (coloursZero)
        {
            return true;
        }

        if (img.SoftMaskAlpha is not byte[] alpha || img.SoftMaskWidth <= 0 || img.SoftMaskHeight <= 0
            || alpha.LongLength < (long)img.SoftMaskWidth * img.SoftMaskHeight)
        {
            return false;
        }

        // Transparent in the region, over colour samples that are one value
        // across the whole image (a stencil mask painted in the fill colour):
        // no picture hides under the zero alpha.
        for (int row = 0; row < img.Height; row++)
        {
            for (int col = 0; col < img.Width; col++)
            {
                if (!PixelEquals(data, rowBytes, pixelBits, col, row, 0, 0))
                {
                    return false;
                }
            }
        }

        return CellsBlank(placement, r, img.SoftMaskWidth, img.SoftMaskHeight, minU, minV, maxU, maxV,
            (col, row) => alpha[(row * img.SoftMaskWidth) + col] == 0);
    }

    // Bits per pixel of a raw image op, from its data length; 0 when no
    // component count, or more than one, fits the data exactly.
    private static int RawPixelBits(ImageOp img)
    {
        int bpc = img.BitsPerComponent;
        if (bpc <= 0)
        {
            return 0;
        }

        long Expected(int components) => ((((long)img.Width * components * bpc) + 7) / 8) * img.Height;

        // The colour-space enum cannot name every space (an ICC profile with
        // four channels reads as RGB), so the data length must single out
        // one component count; when several fit, the layout is unknown.
        int fit = 0;
        int fits = 0;
        for (int components = 1; components <= 32; components++)
        {
            if (Expected(components) == img.PixelData.LongLength)
            {
                fit = components;
                fits++;
            }
        }

        if (fits == 1)
        {
            return fit * bpc;
        }

        return 0;
    }

    // Compares one pixel's bits with zero (no reference pixel) or with the
    // pixel at (refCol, refRow).
    private static bool PixelEquals(
        byte[] data, long rowBytes, int pixelBits, int col, int row, int refCol = -1, int refRow = -1)
    {
        long first = (row * rowBytes * 8) + ((long)col * pixelBits);
        long other = refCol < 0 ? -1 : (refRow * rowBytes * 8) + ((long)refCol * pixelBits);
        for (int b = 0; b < pixelBits; b++)
        {
            long bit = first + b;
            int value = (data[bit >> 3] >> (7 - (int)(bit & 7))) & 1;
            int expected = 0;
            if (other >= 0)
            {
                long ob = other + b;
                expected = (data[ob >> 3] >> (7 - (int)(ob & 7))) & 1;
            }

            if (value != expected)
            {
                return false;
            }
        }

        return true;
    }

    // Visits the pixel cells (of a width x height grid stretched over the
    // unit square, row 0 at the top) whose page-space quad reaches into the
    // open region, returning false at the first cell that is not blank.
    private static bool CellsBlank(
        AffineMatrix placement, RectangleF r, int width, int height,
        double minU, double minV, double maxU, double maxV, Func<int, int, bool> isBlank)
    {
        int c0 = Math.Clamp((int)Math.Floor(minU * width) - 1, 0, width);
        int c1 = Math.Clamp((int)Math.Ceiling(maxU * width) + 1, 0, width);
        int r0 = Math.Clamp((int)Math.Floor((1.0 - maxV) * height) - 1, 0, height);
        int r1 = Math.Clamp((int)Math.Ceiling((1.0 - minV) * height) + 1, 0, height);
        for (int row = r0; row < r1; row++)
        {
            double v0 = 1.0 - ((double)(row + 1) / height);
            double v1 = 1.0 - ((double)row / height);
            for (int col = c0; col < c1; col++)
            {
                List<(double X, double Y)> cell = Quad(placement, (double)col / width, v0, (double)(col + 1) / width, v1);
                if (PolygonMeetsRect(cell, r) && !isBlank(col, row))
                {
                    return false;
                }
            }
        }

        return true;
    }

    // Most tile copies inspected per tiling-pattern op.
    private const int MaxInspectedTiles = 4096;

    // Inspects a tiling pattern's cell at every tile copy that can reach a
    // region (listed tiles, or the copies of a repeating pattern near each
    // region).
    private static void InspectTiles(
        TilingPatternOp tp, AffineMatrix outer, int pageIndex, List<RectangleF> regions,
        bool ignoreOverlays, List<RedactionSurvivor> into, int depth)
    {
        if (!tp.IsRepeating)
        {
            int count = 0;
            foreach (AffineMatrix tile in tp.Tiles)
            {
                if (++count > MaxInspectedTiles)
                {
                    break;
                }

                InspectList(tp.Cell, tile.Multiply(outer), pageIndex, regions, ignoreOverlays, into, depth + 1);
            }

            return;
        }

        AffineMatrix toPage = tp.PatternMatrix.Multiply(outer);
        double det = (toPage.A * toPage.D) - (toPage.B * toPage.C);
        if (Math.Abs(det) < 1e-12 || tp.XStep <= 0 || tp.YStep <= 0)
        {
            return;
        }

        AffineMatrix inverse = new AffineMatrix(
            toPage.D / det, -toPage.B / det, -toPage.C / det, toPage.A / det,
            ((toPage.C * toPage.F) - (toPage.D * toPage.E)) / det,
            ((toPage.B * toPage.E) - (toPage.A * toPage.F)) / det);
        foreach (RectangleF r in regions)
        {
            RectangleF b = Bounds(Quad(inverse, r.X, r.Y, r.Right, r.Top));

            // A cell may draw past one period: look a few copies further.
            double i0 = Math.Floor((b.X - tp.CellOriginX) / tp.XStep) - 2;
            double i1 = Math.Ceiling((b.Right - tp.CellOriginX) / tp.XStep) + 2;
            double j0 = Math.Floor((b.Y - tp.CellOriginY) / tp.YStep) - 2;
            double j1 = Math.Ceiling((b.Top - tp.CellOriginY) / tp.YStep) + 2;
            if ((i1 - i0 + 1) * (j1 - j0 + 1) > MaxInspectedTiles)
            {
                continue;
            }

            for (long i = (long)i0; i <= (long)i1; i++)
            {
                for (long j = (long)j0; j <= (long)j1; j++)
                {
                    AffineMatrix copy = new AffineMatrix(1, 0, 0, 1, i * tp.XStep, j * tp.YStep).Multiply(toPage);
                    InspectList(tp.Cell, copy, pageIndex, new List<RectangleF> { r }, ignoreOverlays, into, depth + 1);
                }
            }
        }
    }

    // Whether a clip region reaches into any region: its fill area for a
    // path clip, its outline's reach for a stroke-outline clip.
    // True when some point of the region (sampled on a grid, inset slightly
    // from its edges) is inside every clip under its fill rule. A stroked
    // (text) clip counts as covering wherever it meets the region.
    private static bool ClipsCoverPartOf(List<ClipOp> clips, AffineMatrix outer, RectangleF r)
    {
        List<(List<List<(double X, double Y)>> Subpaths, Chuvadi.Pdf.Rendering.DisplayList.FillRule Rule)> areas =
            new List<(List<List<(double X, double Y)>> Subpaths, Chuvadi.Pdf.Rendering.DisplayList.FillRule Rule)>();
        foreach (ClipOp clip in clips)
        {
            if (clip.Stroke is not null)
            {
                if (!ClipMeetsRegions(clip, outer, new List<RectangleF> { r }))
                {
                    return false;
                }

                continue;
            }

            areas.Add((Flatten(clip.Geometry, outer), clip.FillRule));
        }

        const int Steps = 8;
        double inset = Math.Min(0.5, Math.Min(r.Width, r.Height) / 4);
        for (int i = 0; i <= Steps; i++)
        {
            for (int j = 0; j <= Steps; j++)
            {
                double x = r.X + inset + ((r.Width - (2 * inset)) * i / Steps);
                double y = r.Y + inset + ((r.Height - (2 * inset)) * j / Steps);
                bool inAll = true;
                foreach ((List<List<(double X, double Y)>> subpaths, Chuvadi.Pdf.Rendering.DisplayList.FillRule rule) in areas)
                {
                    if (!Inside(subpaths, rule, x, y))
                    {
                        inAll = false;
                        break;
                    }
                }

                if (inAll)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool Inside(List<List<(double X, double Y)>> subpaths, Chuvadi.Pdf.Rendering.DisplayList.FillRule rule, double x, double y)
    {
        int winding = 0;
        int crossings = 0;
        foreach (List<(double X, double Y)> poly in subpaths)
        {
            for (int k = 0; k < poly.Count; k++)
            {
                (double ax, double ay) = poly[k];
                (double bx, double by) = poly[(k + 1) % poly.Count];
                if ((ay <= y) != (by <= y))
                {
                    double cross = ax + ((y - ay) * (bx - ax) / (by - ay));
                    if (cross > x)
                    {
                        crossings++;
                        winding += by > ay ? 1 : -1;
                    }
                }
            }
        }

        return rule == Chuvadi.Pdf.Rendering.DisplayList.FillRule.EvenOdd ? (crossings & 1) == 1 : winding != 0;
    }

    private static bool ClipMeetsRegions(ClipOp clip, AffineMatrix outer, List<RectangleF> regions)
    {
        List<List<(double X, double Y)>> subpaths = Flatten(clip.Geometry, outer);
        double reach = clip.Stroke is null ? 0 : ClipOp.StrokeReach(clip.Stroke);
        foreach (RectangleF r in regions)
        {
            RectangleF grown = reach > 0
                ? new RectangleF(r.X - reach, r.Y - reach, r.Width + (2 * reach), r.Height + (2 * reach))
                : r;
            foreach (List<(double X, double Y)> subpath in subpaths)
            {
                if (subpath.Count >= 2 && PolygonMeetsRect(subpath, grown))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static void InspectText(
        TextOp t, AffineMatrix outer, int pageIndex, List<RectangleF> regions, List<RedactionSurvivor> into)
    {
        // 3.37.0 (D-434, Tier 0 / RED-09): invisible and clip-mode text are no
        // longer skipped. Their glyph bytes are still extractable (copy, search,
        // the OCR layer under a scan), so unremoved invisible text in a region
        // is a real redaction leak the verifier must report, not pass as clean.
        AffineMatrix m = t.Transform.Multiply(outer);

        // D-508 F-2: the verifier must decide survival with the SAME writing-mode
        // rule as the redactor. A horizontal font uses the horizontal band; a
        // vertical font uses a vertical column (±0.6 em, matching the redactor's
        // columnHalf); a composite font whose /WMode is INDETERMINATE (dictionary
        // names a mode the embedded CMap body does not) is fail-closed — a glyph
        // survives if it meets the region under EITHER cell. Without this a
        // vertical or indeterminate glyph the redactor would remove could sit in
        // the box one way and be missed here, so "verifier clean" would lie.
        bool vertical = t.Font?.IsVertical ?? false;
        bool indeterminate = t.Font?.IsVerticalIndeterminate ?? false;
        bool testBand = indeterminate || !vertical;
        bool testColumn = indeterminate || vertical;
        double columnHalf = Math.Abs(t.FontSize) * 0.6;

        foreach (DisplayListGlyph g in t.Glyphs)
        {
            if (string.IsNullOrWhiteSpace(g.Unicode))
            {
                continue;
            }

            // Horizontal band (3.37.0, D-434 / RED-09): the middle of the advance
            // (0.2..0.8) from just below the baseline to 0.7 em — the box the
            // redactor's PatternLocator uses, so "clean" means "nothing the
            // redactor would remove remains" and a wide advance (the pdfLaTeX "D")
            // does not raise a false alarm.
            double advance = Math.Abs(g.Advance) > 0 ? g.Advance : t.FontSize * 0.5;
            bool hit = false;
            RectangleF bounds = default;

            if (testBand)
            {
                double x0 = g.X + (advance * 0.2);
                double x1 = g.X + (advance * 0.8);
                double y0 = g.Y - (t.FontSize * 0.15);
                double y1 = g.Y + (t.FontSize * 0.7);
                List<(double X, double Y)> quad = Quad(m, x0, y0, x1, y1);
                if (MeetsAny(quad, regions))
                {
                    hit = true;
                    bounds = Bounds(quad);
                }
            }

            if (!hit && testColumn)
            {
                // Vertical column (matches the redactor's vertical cell): ±0.6 em
                // about the glyph origin, spanning this code's vertical advance
                // below the origin. For the vertical layout each glyph is its own
                // op at the origin with Advance = the vertical advance; for an
                // indeterminate (horizontally laid) run the advance is the em
                // fallback, a generous column at the glyph's position.
                double vadv = Math.Abs(g.Advance) > 0 ? Math.Abs(g.Advance) : Math.Abs(t.FontSize);
                double cx0 = g.X - columnHalf;
                double cx1 = g.X + columnHalf;
                double cy0 = g.Y - vadv;
                double cy1 = g.Y;
                List<(double X, double Y)> cquad = Quad(m, cx0, cy0, cx1, cy1);
                if (MeetsAny(cquad, regions))
                {
                    hit = true;
                    bounds = Bounds(cquad);
                }
            }

            if (hit)
            {
                into.Add(new RedactionSurvivor(pageIndex, RedactionSurvivorKind.Text, bounds, g.Unicode));
            }
        }
    }

    // True when the quad meets any of the regions.
    private static bool MeetsAny(List<(double X, double Y)> quad, List<RectangleF> regions)
    {
        foreach (RectangleF r in regions)
        {
            if (PolygonMeetsRect(quad, r))
            {
                return true;
            }
        }

        return false;
    }

    private static void InspectPath(
        PathOp p, AffineMatrix outer, int pageIndex, List<RectangleF> regions,
        bool ignoreOverlays, List<RedactionSurvivor> into)
    {
        bool fills = p.Mode != PaintMode.Stroke && p.FillOpacity > 0;
        bool strokes = p.Mode != PaintMode.Fill && p.StrokeOpacity > 0;
        if (!fills && !strokes)
        {
            return;
        }

        List<List<(double X, double Y)>> subpaths = Flatten(p.Geometry, outer);
        if (subpaths.Count == 0)
        {
            return;
        }

        // The redaction overlay itself: a filled rectangle matching a region.
        if (ignoreOverlays && fills && !strokes && IsOverlay(subpaths, regions))
        {
            return;
        }

        double halfWidth = strokes ? Math.Max(p.Stroke?.LineWidth ?? 1.0, 0.0) / 2.0 : 0.0;
        foreach (RectangleF r in regions)
        {
            bool hit = false;
            foreach (List<(double X, double Y)> sub in subpaths)
            {
                if (fills && sub.Count >= 3 && PolygonMeetsRect(sub, r))
                {
                    hit = true;
                }

                if (!hit && strokes)
                {
                    RectangleF grown = new RectangleF(
                        r.X - halfWidth, r.Y - halfWidth, r.Width + (2 * halfWidth), r.Height + (2 * halfWidth));
                    for (int i = 0; i + 1 < sub.Count && !hit; i++)
                    {
                        hit = SegmentMeetsRect(sub[i], sub[i + 1], grown);
                    }
                }

                if (hit)
                {
                    break;
                }
            }

            if (hit)
            {
                List<(double X, double Y)> all = new List<(double X, double Y)>();
                foreach (List<(double X, double Y)> sub in subpaths)
                {
                    all.AddRange(sub);
                }

                into.Add(new RedactionSurvivor(pageIndex, RedactionSurvivorKind.Path, Bounds(all), null));
                return;
            }
        }
    }

    private static void InspectAnnotations(
        PdfDocument document, int pageIndex, List<RectangleF> regions, List<RedactionSurvivor> into)
    {
        PdfDictionary page = document.Pages[pageIndex].Dictionary;
        if (!page.TryGetValue(PdfName.Intern("Annots"), out PdfPrimitive? annotsValue)
            || document.Objects.Resolve(annotsValue) is not PdfArray annots)
        {
            return;
        }

        for (int i = 0; i < annots.Count; i++)
        {
            if (document.Objects.Resolve(annots[i]) is not PdfDictionary annot
                || !annot.TryGetValue(PdfName.Intern("Rect"), out PdfPrimitive? rectValue)
                || document.Objects.Resolve(rectValue) is not PdfArray rect
                || rect.Count < 4)
            {
                continue;
            }

            RectangleF bounds = RectangleF.FromCorners(
                Num(document, rect[0]), Num(document, rect[1]), Num(document, rect[2]), Num(document, rect[3]));
            foreach (RectangleF r in regions)
            {
                if (!bounds.Intersect(r).IsEmpty)
                {
                    string? contents = annot.TryGetValue(PdfName.Intern("Contents"), out PdfPrimitive? cv)
                        && document.Objects.Resolve(cv) is PdfString s
                        ? s.ToTextString()
                        : null;
                    into.Add(new RedactionSurvivor(pageIndex, RedactionSurvivorKind.Annotation, bounds, contents));
                    break;
                }
            }
        }
    }

    // ── geometry ───────────────────────────────────────────────────────────

    private static double Num(PdfDocument document, PdfPrimitive p) => document.Objects.Resolve(p) switch
    {
        PdfInteger i => i.Value,
        PdfReal r => r.Value,
        _ => 0.0,
    };

    private static List<(double X, double Y)> Quad(AffineMatrix m, double x0, double y0, double x1, double y1)
    {
        return new List<(double X, double Y)>
        {
            m.Apply(x0, y0),
            m.Apply(x1, y0),
            m.Apply(x1, y1),
            m.Apply(x0, y1),
        };
    }

    private static RectangleF Bounds(List<(double X, double Y)> points)
    {
        double minX = double.PositiveInfinity, minY = double.PositiveInfinity;
        double maxX = double.NegativeInfinity, maxY = double.NegativeInfinity;
        foreach ((double x, double y) in points)
        {
            minX = Math.Min(minX, x);
            minY = Math.Min(minY, y);
            maxX = Math.Max(maxX, x);
            maxY = Math.Max(maxY, y);
        }

        return RectangleF.FromCorners(minX, minY, maxX, maxY);
    }

    // Flattens page-space path geometry (curves by their control polygon,
    // which bounds the curve) into closed-or-open polylines.
    private static List<List<(double X, double Y)>> Flatten(PathGeometry geometry, AffineMatrix outer)
    {
        List<List<(double X, double Y)>> subpaths = new List<List<(double X, double Y)>>();
        List<(double X, double Y)>? current = null;
        (double X, double Y) start = (0, 0);
        foreach (Chuvadi.Pdf.Rendering.DisplayList.PathSegment seg in geometry.Segments)
        {
            switch (seg.Command)
            {
                case PathCommand.MoveTo:
                    current = new List<(double X, double Y)> { outer.Apply(seg.X1, seg.Y1) };
                    start = current[0];
                    subpaths.Add(current);
                    break;
                case PathCommand.LineTo:
                    current?.Add(outer.Apply(seg.X1, seg.Y1));
                    break;
                case PathCommand.CubicTo:
                    current?.Add(outer.Apply(seg.X1, seg.Y1));
                    current?.Add(outer.Apply(seg.X2, seg.Y2));
                    current?.Add(outer.Apply(seg.X3, seg.Y3));
                    break;
                default:
                    if (current is not null && current.Count > 0)
                    {
                        current.Add(start);
                    }

                    break;
            }
        }

        subpaths.RemoveAll(s => s.Count == 0);
        return subpaths;
    }

    private static bool IsOverlay(List<List<(double X, double Y)>> subpaths, List<RectangleF> regions)
    {
        const double Tol = 0.05;
        if (subpaths.Count != 1)
        {
            return false;
        }

        RectangleF b = Bounds(subpaths[0]);
        foreach (RectangleF r in regions)
        {
            if (Math.Abs(b.X - r.X) < Tol && Math.Abs(b.Y - r.Y) < Tol
                && Math.Abs(b.Right - r.Right) < Tol && Math.Abs(b.Top - r.Top) < Tol)
            {
                return true;
            }
        }

        return false;
    }

    private static bool PolygonMeetsRect(List<(double X, double Y)> poly, RectangleF r)
    {
        // Any vertex inside, any edge crossing, or the rectangle inside the polygon.
        foreach ((double x, double y) in poly)
        {
            if (x > r.X && x < r.Right && y > r.Y && y < r.Top)
            {
                return true;
            }
        }

        for (int i = 0; i < poly.Count; i++)
        {
            if (SegmentMeetsRect(poly[i], poly[(i + 1) % poly.Count], r))
            {
                return true;
            }
        }

        return PointInPolygon(poly, r.X + (r.Width / 2), r.Y + (r.Height / 2));
    }

    // Liang–Barsky: does the segment pass through the open rectangle interior?
    private static bool SegmentMeetsRect((double X, double Y) a, (double X, double Y) b, RectangleF r)
    {
        double t0 = 0, t1 = 1;
        double dx = b.X - a.X;
        double dy = b.Y - a.Y;
        double[] p = { -dx, dx, -dy, dy };
        double[] q = { a.X - r.X, r.Right - a.X, a.Y - r.Y, r.Top - a.Y };
        for (int i = 0; i < 4; i++)
        {
            if (Math.Abs(p[i]) < 1e-12)
            {
                if (q[i] <= 0)
                {
                    return false;
                }

                continue;
            }

            double t = q[i] / p[i];
            if (p[i] < 0)
            {
                t0 = Math.Max(t0, t);
            }
            else
            {
                t1 = Math.Min(t1, t);
            }

            if (t0 >= t1)
            {
                return false;
            }
        }

        return true;
    }

    private static bool PointInPolygon(List<(double X, double Y)> poly, double x, double y)
    {
        bool inside = false;
        for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
        {
            (double xi, double yi) = poly[i];
            (double xj, double yj) = poly[j];
            if (((yi > y) != (yj > y)) && (x < ((xj - xi) * (y - yi) / (yj - yi)) + xi))
            {
                inside = !inside;
            }
        }

        return inside;
    }
}
