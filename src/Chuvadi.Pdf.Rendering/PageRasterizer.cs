// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §8 — Graphics; §9 — Text; §7.8 — Content streams
// PHASE: v2.0.0 R1 D3c-3 — PageRasterizer refactored as a PageDisplayList painter

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Graphics;
using Chuvadi.Pdf.Images;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;
using Chuvadi.Pdf.Rendering.Raster;
using GraphicsPath = Chuvadi.Pdf.Graphics.Path;
using PdfBlendMode = Chuvadi.Pdf.Rendering.DisplayList.PdfBlendMode;
using BlendModes = Chuvadi.Pdf.Rendering.DisplayList.BlendModes;
using Rect = Chuvadi.Pdf.Rendering.DisplayList.Rect;
using PathGeometry = Chuvadi.Pdf.Rendering.DisplayList.PathGeometry;
using PathGeometryAccessors = Chuvadi.Pdf.Rendering.DisplayList.PathGeometryAccessors;

namespace Chuvadi.Pdf.Rendering;

/// <summary>
/// Rasterizes a PDF page to a <see cref="PixelBuffer"/>.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="PageRasterizer"/> is the top-level public API for page rendering.
/// Since v2.0.0, the pipeline is two-stage:
/// </para>
/// <list type="number">
///   <item>
///     <see cref="DisplayListBuilder"/> interprets the page's content stream
///     and produces an immutable <see cref="PageDisplayList"/>. CTM and text
///     matrices are baked into each op's geometry; the list is renderer-neutral.
///   </item>
///   <item>
///     <see cref="PageRasterizer"/> walks the display list and paints each op
///     into a <see cref="PixelBuffer"/>. The painter handles scale and Y-flip
///     only; it does not interpret PDF operators.
///   </item>
/// </list>
/// <para>
/// Clipping recorded by the display list is honoured: each op's
/// <see cref="RenderOp.Clips"/> are transformed to device space and applied
/// as an intersection region by the <see cref="ScanlineRasterizer"/>.
/// Axis-aligned rectangular clips (the common <c>re W n</c> case) take a fast
/// path; arbitrary clip paths are evaluated per scanline against their fill
/// rule. Image painting honours the same region per pixel.
/// </para>
/// <para>
/// PDF 32000-1:2008 §8 — Graphics model.
/// </para>
/// </remarks>
public sealed class PageRasterizer
{
    private readonly PdfObjectStore _objects;
    private readonly RenderOptions _options;
    private readonly ScanlineRasterizer _scanline;
    private readonly StrokeExpander _stroke;
    // 3.34.0 (#42): the coverage of the soft mask in effect at the Do of the
    // form being painted; null outside a masked form.
    private float[]? _ambientMask;

    private readonly Dictionary<RasterSoftMaskInfo, float[]> _softMaskCache =
        new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Initialises a <see cref="PageRasterizer"/> for a document's object store.
    /// </summary>
    /// <param name="objects">The document's object store.</param>
    /// <param name="options">Rendering options. Uses <see cref="RenderOptions.Default"/> when null.</param>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="objects"/> is null.
    /// </exception>
    public PageRasterizer(PdfObjectStore objects, RenderOptions? options = null)
    {
        _objects = objects ?? throw new ArgumentNullException(nameof(objects));
        _options = options ?? RenderOptions.Default;
        _scanline = new ScanlineRasterizer { AntiAlias = _options.AntiAlias, GammaCorrect = _options.GammaCorrect };
        _stroke = new StrokeExpander();
    }

    // ── Public API ────────────────────────────────────────────────────────

    /// <summary>
    /// Rasterizes a PDF page to a <see cref="PixelBuffer"/>.
    /// </summary>
    /// <param name="page">The page to rasterize.</param>
    /// <returns>A pixel buffer in BGRA format containing the rendered page.</returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="page"/> is null.
    /// </exception>
    public PixelBuffer Rasterize(PdfPage page) => Rasterize(page, CancellationToken.None);

    /// <summary>
    /// Rasterizes a PDF page to a <see cref="PixelBuffer"/>, stopping when
    /// <paramref name="cancellationToken"/> is cancelled.
    /// </summary>
    /// <remarks>
    /// The work runs in a <see cref="PdfWorkScope"/> with the limits the
    /// document was opened with (<see cref="PdfObjectStore.Limits"/>): content
    /// operators, decoded streams and buffers are checked as they are
    /// processed, and cancellation is noticed well within a second.
    /// </remarks>
    /// <param name="page">The page to rasterize.</param>
    /// <param name="cancellationToken">A token that cancels the render.</param>
    /// <returns>A pixel buffer in BGRA format containing the rendered page.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="page"/> is null.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    /// <exception cref="PdfLimitExceededException">A limit was exceeded.</exception>
    /// <exception cref="PdfException">
    /// The page could not be read or rendered. Failures the code did not
    /// anticipate are reported as <see cref="PdfCorruptionException"/> with
    /// the original as the inner exception.
    /// </exception>
    public PixelBuffer Rasterize(PdfPage page, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        return Guard(() => RasterizeCore(page), cancellationToken);
    }

    // Runs work in a scope with the document's limits and the caller's token,
    // reporting failures outside the documented set as PdfCorruptionException.
    private T Guard<T>(Func<T> work, CancellationToken cancellationToken)
    {
        using PdfWorkScope scope = PdfWorkScope.Enter(_objects.Limits, cancellationToken, _objects.OnWarning);
        try
        {
            return work();
        }
        catch (Exception ex) when (ex is not (PdfException or OperationCanceledException or OutOfMemoryException or ObjectDisposedException)
            && (ex is not IOException || ex is EndOfStreamException))
        {
            throw new PdfCorruptionException("The page could not be rendered: " + ex.Message, ex);
        }
    }

    private PixelBuffer RasterizeCore(PdfPage page)
    {
        if (!(page.Width > 0) || !(page.Height > 0))
        {
            throw new PdfCorruptionException("The page has an empty or invalid MediaBox.");
        }

        PdfRectangle box = DisplayRect(page, _options.DisplayBox);
        (int finalW, int finalH) = _options.PixelSize(box.Width, box.Height);
        PdfWorkScope.CheckOutputPixels(finalW, finalH);
        return RotateClockwise(RasterizeUpright(page), OutputRotation(page));
    }

    /// <summary>
    /// Returns the size in pixels of the image <see cref="Rasterize(PdfPage)"/>
    /// and <see cref="RasterizeToPng(PdfPage)"/> produce for
    /// <paramref name="page"/> with this rasterizer's options (3.34.0, D-334),
    /// without rendering anything.
    /// </summary>
    /// <param name="page">The page.</param>
    /// <returns>
    /// The shown box (<see cref="PdfPage.GetDisplayBox"/> for
    /// <see cref="RenderOptions.DisplayBox"/>) at <see cref="RenderOptions.Dpi"/>,
    /// with width and height swapped when <see cref="RenderOptions.Rotation"/>,
    /// plus the page's <c>/Rotate</c> when
    /// <see cref="RenderOptions.ApplyPageRotation"/> is set, is 90 or 270
    /// degrees. Super-sampling does not change it.
    /// </returns>
    /// <remarks>
    /// Use this, not <see cref="PdfPage.Width"/> and <see cref="PdfPage.Height"/>
    /// (which report the MediaBox), to size a bitmap or scale output: since
    /// 3.32.0 the shown box is the CropBox by default.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="page"/> is null.</exception>
    /// <exception cref="PdfCorruptionException">The page has an empty or invalid MediaBox.</exception>
    public (int Width, int Height) GetOutputSize(PdfPage page)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (!(page.Width > 0) || !(page.Height > 0))
        {
            throw new PdfCorruptionException("The page has an empty or invalid MediaBox.");
        }

        PdfRectangle box = DisplayRect(page, _options.DisplayBox);
        (int width, int height) = _options.PixelSize(box.Width, box.Height);
        return OutputRotation(page) is 90 or 270 ? (height, width) : (width, height);
    }

    // The clockwise rotation applied to the upright render: RenderOptions.Rotation,
    // plus the page's /Rotate when ApplyPageRotation is set.
    private int OutputRotation(PdfPage page)
    {
        int rotation = _options.Rotation;
        if (_options.ApplyPageRotation)
        {
            // A malformed /Rotate that is not a multiple of 90 contributes its
            // nearest lower multiple rather than failing the render.
            int pageRotate = page.Rotate - (page.Rotate % 90);
            rotation = RenderOptions.NormalizeRotation(rotation + pageRotate, nameof(RenderOptions.Rotation));
        }

        return rotation;
    }

    // Renders the page in its unrotated user space (the historical output).
    private PixelBuffer RasterizeUpright(PdfPage page)
    {
        int s = _options.SuperSample > 1 ? _options.SuperSample : 1;

        if (s == 1)
        {
            return RasterizeInternal(page, _options);
        }

        // Supersample: render at s times the resolution, then box-filter down.
        RenderOptions hi = new RenderOptions
        {
            Dpi = _options.Dpi * s,
            Background = _options.Background,
            FlatnessTolerance = _options.FlatnessTolerance,
            SuperSample = 1,
            AntiAlias = _options.AntiAlias,
            GammaCorrect = _options.GammaCorrect,
            Hinting = _options.Hinting,
            AutohintUnhintedFonts = _options.AutohintUnhintedFonts,
            IgnoreOptionalContent = _options.IgnoreOptionalContent,
            LayerVisibility = _options.LayerVisibility,
            LayerVisibilityById = _options.LayerVisibilityById,
            DisplayBox = _options.DisplayBox,
            AnnotationMode = _options.AnnotationMode,
        };

        PixelBuffer big = RasterizeInternal(page, hi);
        PdfRectangle box = DisplayRect(page, _options.DisplayBox);
        (int dstW, int dstH) = _options.PixelSize(box.Width, box.Height);
        return Downsample(big, dstW, dstH, s);
    }

    private PixelBuffer RasterizeInternal(PdfPage page, RenderOptions options)
    {
        PdfRectangle box = DisplayRect(page, options.DisplayBox);
        double pageW = box.Width;
        double pageH = box.Height;

        (int pixW, int pixH) = options.PixelSize(pageW, pageH);
        PdfWorkScope.ChargeMemory((long)pixW * pixH * 4);
        PixelBuffer buffer = new PixelBuffer(pixW, pixH);
        buffer.Clear(options.Background);

        double hintScale = options.Hinting == HintingMode.Off ? 0.0 : options.Scale;
        bool lightHint = options.Hinting == HintingMode.Light;
        PageDisplayList list = DisplayListBuilder.Build(
            page, _objects, options.VisibilityFor(page), options.AnnotationMode, hintScale, lightHint, options.AutohintUnhintedFonts, options.ViewerStyleStreamJoin, options.CmykOutputIntent, options.CjkFallbackFont);

        if (list.Ops.Count == 0)
        {
            return buffer;
        }

        // 3.31.2: the box's lower-left corner maps to the bottom-left pixel, so
        // a page whose box does not start at 0,0 (every cropped page, for
        // example) is drawn where it is, as RenderRegion already does for a
        // region. 3.32.0 (P2): the box is the display box, the CropBox by
        // default; content outside it falls outside the buffer.
        Transform outer = Transform.CreateTranslation(-box.X1, -box.Y1);
        PageRasterizer painter = new PageRasterizer(_objects, options);
        painter.PaintOpObserver = PaintOpObserver; // 3.37.0 cp6 (D-715): test-only seam; null in normal use
        painter.PaintPageGroup(list, buffer, pageH, outer);
        return buffer;
    }

    // 3.35.0 (backlog 67): a page that uses a blend mode which changes white
    // (any but Normal, Multiply and Darken; see WhiteNeutral) is painted over
    // a transparent backdrop and then composited onto the background, as the
    // page group is (§11.4.7: its initial backdrop is transparent). Blending
    // against the background colour made a Difference group over unpainted
    // white paper invert its colours (pdf.js transparency_group.pdf). Other
    // pages paint straight onto the background, unchanged.
    private void PaintPageGroup(PageDisplayList list, PixelBuffer buffer, double pageHeight, Transform outer)
    {
        // 3.37.0 (overprint cp43, D-463): a page that uses overprint composites in
        // CMYK page-wide so overprint preserves backdrop colorants. Engaged only
        // when the page sets overprint; all other pages take the paths below and
        // stay byte-identical.
        if (UsesOverprint(list))
        {
            PaintPageInCmyk(list, buffer, pageHeight, outer);
            return;
        }

        if (!UsesBlendModes(list))
        {
            PaintDisplayList(list, buffer, pageHeight, outer);
            return;
        }

        int width = buffer.Width;
        int height = buffer.Height;
        PdfWorkScope.ChargeMemory((long)width * height * 4);
        PixelBuffer page = new PixelBuffer(width, height);
        page.Clear(ColorF.Transparent);
        PaintDisplayList(list, page, pageHeight, outer);
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                (byte b, byte g, byte r, byte a) = page.GetPixelBgra(x, y);
                if (a != 0)
                {
                    buffer.BlendPixel(x, y, ColorF.FromRgb(r / 255f, g / 255f, b / 255f, a / 255f), _options.GammaCorrect);
                }
            }
        }
    }

    // Normal, Multiply and Darken give the source colour over white, so over
    // unpainted paper they draw the same whether the page counts as white or
    // as transparent; such pages keep painting straight onto the background
    // (annotation highlights are Multiply).
    private static bool WhiteNeutral(PdfBlendMode mode) =>
        mode is PdfBlendMode.Normal or PdfBlendMode.Multiply or PdfBlendMode.Darken;

    // Looks through the list and every nested list it reaches, each list once
    // (Type 3 glyphs and forms share lists, so a walk without the visited set
    // could take exponential time on a deep shared structure).
    private static bool UsesBlendModes(PageDisplayList root)
    {
        HashSet<PageDisplayList> visited = new HashSet<PageDisplayList>(ReferenceEqualityComparer.Instance);
        Stack<PageDisplayList> pending = new Stack<PageDisplayList>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            PageDisplayList list = pending.Pop();
            if (!visited.Add(list))
            {
                continue;
            }

            foreach (RenderOp op in list.Ops)
            {
                if (!WhiteNeutral(op.BlendMode))
                {
                    return true;
                }

                if (op is NestedDisplayListOp nested)
                {
                    pending.Push(nested.Inner);
                }
                else if (op is TilingFillOp tiling)
                {
                    pending.Push(tiling.Cell);
                }
            }
        }

        return false;
    }

    // The rendered page box: PdfPage.GetDisplayBox, the one rule the raster,
    // SVG and WPF renderers share (3.34.0, D-334).
    internal static PdfRectangle DisplayRect(PdfPage page, PdfDisplayBox which) => page.GetDisplayBox(which);

    // Exact pixel rotation (no resampling) for the clockwise view rotation.
    private static PixelBuffer RotateClockwise(PixelBuffer src, int rotation)
    {
        if (rotation == 0)
        {
            return src;
        }

        int w = src.Width;
        int h = src.Height;
        bool swap = rotation == 90 || rotation == 270;
        PdfWorkScope.ChargeMemory((long)w * h * 4);
        PixelBuffer dst = new PixelBuffer(swap ? h : w, swap ? w : h);

        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                (byte b, byte g, byte r, byte a) = src.GetPixelBgra(x, y);
                (int dx, int dy) = rotation switch
                {
                    90 => (h - 1 - y, x),
                    180 => (w - 1 - x, h - 1 - y),
                    _ => (y, w - 1 - x),
                };
                dst.SetPixelBgra(dx, dy, b, g, r, a);
            }
        }

        return dst;
    }

    private static PixelBuffer Downsample(PixelBuffer src, int dstW, int dstH, int s)
    {
        PdfWorkScope.ChargeMemory((long)dstW * dstH * 4);
        PixelBuffer dst = new PixelBuffer(dstW, dstH);

        for (int y = 0; y < dstH; y++)
        {
            for (int x = 0; x < dstW; x++)
            {
                int sumB = 0;
                int sumG = 0;
                int sumR = 0;
                int sumA = 0;
                int count = 0;

                for (int dy = 0; dy < s; dy++)
                {
                    int sy = (y * s) + dy;

                    if (sy >= src.Height)
                    {
                        continue;
                    }

                    for (int dx = 0; dx < s; dx++)
                    {
                        int sx = (x * s) + dx;

                        if (sx >= src.Width)
                        {
                            continue;
                        }

                        (byte b, byte g, byte r, byte a) = src.GetPixelBgra(sx, sy);
                        sumB += b;
                        sumG += g;
                        sumR += r;
                        sumA += a;
                        count++;
                    }
                }

                if (count == 0)
                {
                    count = 1;
                }

                dst.SetPixelBgra(
                    x, y,
                    (byte)(sumB / count),
                    (byte)(sumG / count),
                    (byte)(sumR / count),
                    (byte)(sumA / count));
            }
        }

        return dst;
    }

    /// <summary>
    /// Rasterizes a page and encodes the result as PNG bytes.
    /// </summary>
    public byte[] RasterizeToPng(PdfPage page) => RasterizeToPng(page, CancellationToken.None);

    /// <summary>
    /// Rasterizes a page and encodes the result as PNG bytes, stopping when
    /// <paramref name="cancellationToken"/> is cancelled. See
    /// <see cref="Rasterize(PdfPage, CancellationToken)"/> for limits and exceptions.
    /// </summary>
    /// <param name="page">The page to rasterize.</param>
    /// <param name="cancellationToken">A token that cancels the render.</param>
    /// <returns>The PNG bytes.</returns>
    public byte[] RasterizeToPng(PdfPage page, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        return Guard(() => EncodePng(RasterizeCore(page)), cancellationToken);
    }

    private static byte[] EncodePng(PixelBuffer buffer)
    {
        ImageFrame frame = new ImageFrame(buffer, ImageColorFormat.Rgb24);

        using (MemoryStream ms = new MemoryStream())
        {
            PngEncoder.Encode(frame, ms);
            return ms.ToArray();
        }
    }

    /// <summary>
    /// Rasterizes a page and encodes the result as a single-page CMYK TIFF
    /// (Photometric=5, 4 samples per pixel, PackBits compression).
    /// </summary>
    /// <remarks>
    /// The pixel buffer is rendered in RGB and converted to CMYK using the
    /// standard subtractive formula. This is NOT a colour-managed transform;
    /// for press-accurate output, layer an ICC transform on the
    /// <see cref="CmykImage"/> returned by <see cref="RasterizeToCmyk"/>.
    /// </remarks>
    public byte[] RasterizeToCmykTiff(PdfPage page)
    {
        ArgumentNullException.ThrowIfNull(page);

        CmykImage cmyk = RasterizeToCmyk(page);
        return CmykTiffEncoder.Encode(cmyk);
    }

    /// <summary>
    /// Rasterizes a page and returns the result as a <see cref="CmykImage"/>.
    /// </summary>
    /// <remarks>
    /// Uses the standard subtractive RGB→CMYK conversion. For press-accurate
    /// output, apply an ICC transform externally.
    /// </remarks>
    public CmykImage RasterizeToCmyk(PdfPage page)
    {
        ArgumentNullException.ThrowIfNull(page);

        PixelBuffer buffer = Rasterize(page);
        return CmykImage.FromBgra(buffer);
    }

    // ── Region / clipped rendering ────────────────────────────────────────

    /// <summary>
    /// Renders a rectangular sub-region of a page to a <see cref="PixelBuffer"/>
    /// at the given resolution. The region is given in page (PDF user) space;
    /// the result is sized <c>region.Width * dpi/72</c> by
    /// <c>region.Height * dpi/72</c> pixels, with the region's top-left corner
    /// at the buffer origin. Lighter than rasterizing the whole page and
    /// cropping.
    /// </summary>
    /// <param name="page">The page to render.</param>
    /// <param name="region">The sub-region in page space (PDF points).</param>
    /// <param name="dpi">Output resolution in dots per inch. Must be positive.</param>
    /// <returns>The rendered region. Never null.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="page"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="dpi"/> is not positive, or <paramref name="region"/> has
    /// a non-positive dimension.
    /// </exception>
    public PixelBuffer RenderRegion(PdfPage page, Rect region, double dpi) =>
        RenderRegion(page, region, dpi, CancellationToken.None);

    /// <summary>
    /// Renders a rectangular sub-region of a page (see
    /// <see cref="RenderRegion(PdfPage, Rect, double)"/>), stopping when
    /// <paramref name="cancellationToken"/> is cancelled. See
    /// <see cref="Rasterize(PdfPage, CancellationToken)"/> for limits and exceptions.
    /// </summary>
    /// <param name="page">The page to render.</param>
    /// <param name="region">The sub-region in page space (PDF points).</param>
    /// <param name="dpi">Output resolution in dots per inch. Must be positive.</param>
    /// <param name="cancellationToken">A token that cancels the render.</param>
    /// <returns>The rendered region. Never null.</returns>
    public PixelBuffer RenderRegion(PdfPage page, Rect region, double dpi, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (dpi <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(dpi), "DPI must be positive.");
        }
        if (region.Width <= 0 || region.Height <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(region), "Region must have positive width and height.");
        }

        return Guard(
            () =>
            {
                RenderOptions options = WithDpi(dpi);
                double scale = dpi / 72.0;
                int width = Math.Max(1, (int)Math.Round(region.Width * scale));
                int height = Math.Max(1, (int)Math.Round(region.Height * scale));

                PdfWorkScope.ChargeRaster(width, height);
                PixelBuffer buffer = new PixelBuffer(width, height);
                buffer.Clear(options.Background);
                PaintRegion(page, options, region, buffer);
                return buffer;
            },
            cancellationToken);
    }

    /// <summary>
    /// Renders the content inside a clip path to a <see cref="PixelBuffer"/> at
    /// the given resolution. The buffer is sized to the clip path's page-space
    /// bounding box (at <paramref name="dpi"/>); pixels outside the clip path
    /// are left fully transparent. The clip path is given in page (PDF user)
    /// space.
    /// </summary>
    /// <param name="page">The page to render.</param>
    /// <param name="clipPageSpace">The clip path in page space.</param>
    /// <param name="dpi">Output resolution in dots per inch. Must be positive.</param>
    /// <returns>
    /// The rendered, clipped region, sized to the clip's bounding box. Pixels
    /// outside the clip are transparent. Never null.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="page"/> or <paramref name="clipPageSpace"/> is null.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="dpi"/> is not positive.</exception>
    /// <exception cref="ArgumentException"><paramref name="clipPageSpace"/> has an empty bounding box.</exception>
    public PixelBuffer RenderClipped(PdfPage page, PathGeometry clipPageSpace, double dpi)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(clipPageSpace);
        if (dpi <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(dpi), "DPI must be positive.");
        }

        Rect bounds = PathGeometryAccessors.Bounds(clipPageSpace);
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            throw new ArgumentException(
                "Clip path has an empty bounding box.", nameof(clipPageSpace));
        }

        RenderOptions options = WithDpi(dpi);
        double scale = dpi / 72.0;
        int width = Math.Max(1, (int)Math.Round(bounds.Width * scale));
        int height = Math.Max(1, (int)Math.Round(bounds.Height * scale));

        PdfWorkScope.ChargeRaster(width, height);
        PixelBuffer buffer = new PixelBuffer(width, height);
        buffer.Clear(options.Background);
        PaintRegion(page, options, bounds, buffer);
        MaskToClip(buffer, clipPageSpace, bounds, scale, options.FlatnessTolerance);
        return buffer;
    }

    /// <summary>
    /// Renders a sub-region (see <see cref="RenderRegion(PdfPage, Rect, double)"/>) and encodes it as
    /// 24-bit RGB PNG bytes.
    /// </summary>
    public byte[] RenderRegionToPng(PdfPage page, Rect region, double dpi)
    {
        PixelBuffer buffer = RenderRegion(page, region, dpi);
        ImageFrame frame = new ImageFrame(buffer, ImageColorFormat.Rgb24);
        using (MemoryStream ms = new MemoryStream())
        {
            PngEncoder.Encode(frame, ms);
            return ms.ToArray();
        }
    }

    /// <summary>
    /// Renders a clipped region (see <see cref="RenderClipped"/>) and encodes it
    /// as 32-bit RGBA PNG bytes, preserving the transparency outside the clip.
    /// </summary>
    public byte[] RenderClippedToPng(PdfPage page, PathGeometry clipPageSpace, double dpi)
    {
        PixelBuffer buffer = RenderClipped(page, clipPageSpace, dpi);
        ImageFrame frame = new ImageFrame(buffer, ImageColorFormat.Rgb24);
        using (MemoryStream ms = new MemoryStream())
        {
            PngEncoder.Encode(frame, ms, includeAlpha: true);
            return ms.ToArray();
        }
    }

    // Clones the instance options with a new DPI.
    private RenderOptions WithDpi(double dpi)
    {
        return new RenderOptions
        {
            Dpi = dpi,
            Background = _options.Background,
            FlatnessTolerance = _options.FlatnessTolerance,
            SuperSample = _options.SuperSample,
            AntiAlias = _options.AntiAlias,
            GammaCorrect = _options.GammaCorrect,
            Hinting = _options.Hinting,
            AutohintUnhintedFonts = _options.AutohintUnhintedFonts,
            IgnoreOptionalContent = _options.IgnoreOptionalContent,
            LayerVisibility = _options.LayerVisibility,
            LayerVisibilityById = _options.LayerVisibilityById,
            AnnotationMode = _options.AnnotationMode,
            ApplyPageRotation = _options.ApplyPageRotation,
            DisplayBox = _options.DisplayBox,
        };
    }

    // Paints the page's display list into a region-sized buffer. The outer
    // transform shifts the region's origin to (0,0); painting uses the region
    // height for the Y-flip so the region's top maps to the buffer's top row.
    private void PaintRegion(PdfPage page, RenderOptions options, Rect region, PixelBuffer buffer)
    {
        double hintScale = options.Hinting == HintingMode.Off ? 0.0 : options.Scale;
        bool lightHint = options.Hinting == HintingMode.Light;
        PageDisplayList list = DisplayListBuilder.Build(
            page, _objects, options.VisibilityFor(page), options.AnnotationMode, hintScale, lightHint, options.AutohintUnhintedFonts, options.ViewerStyleStreamJoin, options.CmykOutputIntent, options.CjkFallbackFont);
        if (list.Ops.Count == 0)
        {
            return;
        }

        PageRasterizer painter = new PageRasterizer(_objects, options);
        Transform outer = Transform.CreateTranslation(-region.X, -region.Y);
        painter.PaintPageGroup(list, buffer, region.Height, outer);
    }

    // Sets pixels whose centres fall outside the clip path to fully transparent.
    // The clip is flattened once; each pixel centre is mapped back to page space
    // and tested with the same non-zero winding rule the renderer's fills use.
    private static void MaskToClip(
        PixelBuffer buffer, PathGeometry clip, Rect bounds, double scale, double tolerance)
    {
        IReadOnlyList<IReadOnlyList<(double X, double Y)>> subpaths =
            PathGeometryAccessors.Flatten(clip, tolerance);

        for (int y = 0; y < buffer.Height; y++)
        {
            double py = bounds.Y + bounds.Height - ((y + 0.5) / scale);
            for (int x = 0; x < buffer.Width; x++)
            {
                double px = bounds.X + ((x + 0.5) / scale);
                if (!PointInSubpaths(subpaths, px, py))
                {
                    buffer.SetPixelBgra(x, y, 0, 0, 0, 0);
                }
            }
        }
    }

    // Non-zero winding point-in-path over pre-flattened subpaths. Mirrors
    // PathGeometryAccessors.Contains so the mask matches the renderer's fills.
    private static bool PointInSubpaths(
        IReadOnlyList<IReadOnlyList<(double X, double Y)>> subpaths, double x, double y)
    {
        int winding = 0;
        foreach (IReadOnlyList<(double X, double Y)> subpath in subpaths)
        {
            int n = subpath.Count;
            if (n < 2)
            {
                continue;
            }

            for (int i = 0; i < n; i++)
            {
                (double X, double Y) a = subpath[i];
                (double X, double Y) b = subpath[(i + 1) % n];
                if ((a.Y > y) != (b.Y > y))
                {
                    double t = (y - a.Y) / (b.Y - a.Y);
                    double crossX = a.X + (t * (b.X - a.X));
                    if (crossX > x)
                    {
                        winding += b.Y > a.Y ? 1 : -1;
                    }
                }
            }
        }

        return winding != 0;
    }

    // ── Display list painter ──────────────────────────────────────────────

    // Test-only seam (3.37.0 cp6, D-715): invoked once per paint operator, just
    // before the per-operator cancellation poll in PaintDisplayList, so a test can
    // cancel from inside the paint phase and prove the paint loop honours
    // cancellation. It is null in all normal use and is set only through
    // InternalsVisibleTo from the render tests; it is not public API and changes
    // no rendered output.
    internal System.Action? PaintOpObserver;

    /// <summary>
    /// Paints a display list into the pixel buffer.
    /// </summary>
    /// <param name="list">The display list to paint.</param>
    /// <param name="buffer">The destination pixel buffer.</param>
    /// <param name="pageHeight">
    /// The outer page's MediaBox height in PDF points. Used for Y-flipping
    /// from PDF user space (Y up, bottom-left origin) to device space
    /// (Y down, top-left origin). Always the OUTER page height, even when
    /// recursing into nested form XObjects.
    /// </param>
    /// <param name="outerTransform">
    /// Composes outer-page-space coordinates from this list's coordinates.
    /// Identity for the top-level page; pre-multiplied by the form XObject's
    /// CtmComposition for each nested call.
    /// </param>
    /// <param name="ambientClip">
    /// A device-space clip inherited from an enclosing form XObject (the clip
    /// active at its <c>Do</c>), intersected with each op's own clips. Null at
    /// the top level, where no outer clip constrains the page content.
    /// </param>
    private void PaintDisplayList(
        PageDisplayList list, PixelBuffer buffer,
        double pageHeight, Transform outerTransform, ClipRegion? ambientClip = null)
    {
        foreach (RenderOp op in list.Ops)
        {
            PaintOpObserver?.Invoke();
            PdfWorkScope.ThrowIfCancellationRequested();
            switch (op)
            {
                case FillPathOp fp:
                    PaintFillOp(fp, buffer, pageHeight, outerTransform, ambientClip);
                    break;
                case StrokePathOp sp:
                    PaintStrokeOp(sp, buffer, pageHeight, outerTransform, ambientClip);
                    break;
                case DrawGlyphOp gp:
                    PaintGlyphOp(gp, buffer, pageHeight, outerTransform, ambientClip);
                    break;
                case DrawImageOp ip:
                    PaintImageOp(ip, buffer, pageHeight, outerTransform, ambientClip);
                    break;
                case NestedDisplayListOp np:
                    PaintNestedOp(np, buffer, pageHeight, outerTransform, ambientClip);
                    break;
                case FunctionShadeOp fsh:
                    PaintFunctionShadeOp(fsh, buffer, pageHeight, outerTransform, ambientClip);
                    break;
                case MeshShadeOp msh:
                    PaintMeshShadeOp(msh, buffer, pageHeight, outerTransform, ambientClip);
                    break;
                case ShadeOp sh:
                    PaintShadeOp(sh, buffer, pageHeight, outerTransform, ambientClip);
                    break;
                case TilingFillOp tf:
                    PaintTilingFillOp(tf, buffer, pageHeight, outerTransform, ambientClip);
                    break;
            }
        }
    }

    // Largest pattern-tile bitmap side, in pixels; finer resolution than this
    // per cell is not visible once the cell repeats thousands of times.
    private const int MaxTileBitmapSide = 2048;

    // Repeated pattern fills may cover at most this many times the output
    // area per rasterizer, so a hostile file with thousands of full-page
    // pattern fills cannot stall rendering; fills beyond the budget are
    // skipped, as every such fill was before 3.21.
    private const long RepeatedFillAreaBudget = 32;
    private long _repeatedFillPixels;

    // Paints a tiling pattern too fine to place tile by tile (3.21): the cell
    // is rendered once into a bitmap covering one repeat period at device
    // resolution, then every device pixel of the filled region is mapped back
    // into pattern space, wrapped by the steps, and sampled from that bitmap.
    // Cost scales with the output area, never with the tile count, and the
    // continuous wrap leaves no seams. A period smaller than about a pixel
    // collapses to the cell's average colour, which is what the eye sees.
    private void PaintTilingFillOp(
        TilingFillOp op, PixelBuffer buffer,
        double pageHeight, Transform outerTransform, ClipRegion? ambientClip)
    {
        double scale = _options.Scale;
        Transform patternToPage = op.PatternMatrix.Multiply(outerTransform);
        Transform pageToPattern;
        try
        {
            pageToPattern = patternToPage.Invert();
        }
        catch (InvalidOperationException)
        {
            return;
        }

        // Device length of one step along each pattern axis.
        double stepXDevice = Math.Sqrt(Square(patternToPage.A * op.XStep) + Square(patternToPage.B * op.XStep)) * scale;
        double stepYDevice = Math.Sqrt(Square(patternToPage.C * op.YStep) + Square(patternToPage.D * op.YStep)) * scale;
        if (!double.IsFinite(stepXDevice) || !double.IsFinite(stepYDevice))
        {
            return;
        }

        // Device-space bounds of the region, clipped to the buffer.
        PointF[] corners =
        {
            outerTransform.TransformPoint(new PointF(op.Region.X, op.Region.Y)),
            outerTransform.TransformPoint(new PointF(op.Region.Right, op.Region.Y)),
            outerTransform.TransformPoint(new PointF(op.Region.Right, op.Region.Top)),
            outerTransform.TransformPoint(new PointF(op.Region.X, op.Region.Top)),
        };
        double minX = double.PositiveInfinity, minY = double.PositiveInfinity;
        double maxX = double.NegativeInfinity, maxY = double.NegativeInfinity;
        foreach (PointF c in corners)
        {
            double dx = c.X * scale;
            double dy = (pageHeight - c.Y) * scale;
            minX = Math.Min(minX, dx);
            maxX = Math.Max(maxX, dx);
            minY = Math.Min(minY, dy);
            maxY = Math.Max(maxY, dy);
        }

        int x0 = Math.Max(0, (int)Math.Floor(minX));
        int y0 = Math.Max(0, (int)Math.Floor(minY));
        int x1 = Math.Min(buffer.Width, (int)Math.Ceiling(maxX));
        int y1 = Math.Min(buffer.Height, (int)Math.Ceiling(maxY));
        if (x1 <= x0 || y1 <= y0)
        {
            return;
        }

        ClipRegion? clip = CombineClips(BuildClipRegion(op.Clips, pageHeight, outerTransform), ambientClip);
        if (clip is not null && clip.IsEmpty)
        {
            return;
        }

        int regionW = x1 - x0;
        int regionH = y1 - y0;
        _repeatedFillPixels += (long)regionW * regionH;
        if (_repeatedFillPixels > RepeatedFillAreaBudget * buffer.Width * buffer.Height)
        {
            return;
        }

        bool average = stepXDevice < 2 && stepYDevice < 2;
        int tileW = average ? 16 : (int)Math.Clamp(Math.Ceiling(stepXDevice), 1, MaxTileBitmapSide);
        int tileH = average ? 16 : (int)Math.Clamp(Math.Ceiling(stepYDevice), 1, MaxTileBitmapSide);
        PixelBuffer tile = RenderPatternPeriod(op, tileW, tileH);
        if (average)
        {
            tile = AverageToSinglePixel(tile);
            tileW = 1;
            tileH = 1;
        }

        ImageFrame region = ImageFrame.Create(regionW, regionH, ImageColorFormat.Rgba32);
        for (int py = 0; py < regionH; py++)
        {
            double pageY = pageHeight - ((y0 + py + 0.5) / scale);
            for (int px = 0; px < regionW; px++)
            {
                PointF p = pageToPattern.TransformPoint(new PointF((x0 + px + 0.5) / scale, pageY));
                double fu = Wrap((p.X - op.CellOriginX) / op.XStep);
                double fv = Wrap((p.Y - op.CellOriginY) / op.YStep);
                int tx = Math.Min(tileW - 1, (int)(fu * tileW));
                int ty = Math.Min(tileH - 1, (int)((1.0 - fv) * tileH));
                (byte b, byte g, byte r, byte a) = tile.GetPixelBgra(tx, ty);
                region.Pixels.SetPixelBgra(px, py, b, g, r, a);
            }
        }

        float[]? smask = MaskFor(op, buffer, pageHeight, outerTransform);
        CompositeImage(region, buffer, x0, y0, regionW, regionH, clip, 1.0, op.BlendMode, smask, buffer.Width);
    }

    // Renders one repeat period of the pattern — the window starting at the
    // cell origin, one step wide and high — into a transparent bitmap. The
    // cell is drawn at the neighbouring offsets too, so content reaching past
    // a step wraps into the window as overlapping tiles would paint it.
    private PixelBuffer RenderPatternPeriod(TilingFillOp op, int tileW, int tileH)
    {
        PdfWorkScope.ChargeMemory((long)tileW * tileH * 4);
        PixelBuffer tile = new PixelBuffer(tileW, tileH);
        PageRasterizer painter = new PageRasterizer(_objects, new RenderOptions
        {
            Dpi = 72,
            AntiAlias = _options.AntiAlias,
            GammaCorrect = _options.GammaCorrect,
            Hinting = HintingMode.Off,
        });

        double sx = tileW / op.XStep;
        double sy = tileH / op.YStep;
        double spanX = Math.Ceiling(op.CellWidth / op.XStep);
        double spanY = Math.Ceiling(op.CellHeight / op.YStep);

        // 3.35.0 (backlog 56): a step thousands of times smaller than the
        // cell (pdf.js tiling-pattern-tiny-steps-large: a 1200-unit cell
        // stepped by 0.001) would draw the cell millions of times into the
        // period. Every point of the period is then covered by the cell's
        // content shifted by some step, so the period takes the colour of
        // that content: the cell is drawn once, and its covered pixels are
        // averaged. Before, such a page took minutes (Poppler and MuPDF
        // take minutes too).
        if (!double.IsFinite(spanX) || !double.IsFinite(spanY) || ((2 * spanX) + 1) * ((2 * spanY) + 1) > MaxPeriodDraws)
        {
            return CoveredColourTile(op, tileW, tileH);
        }

        int reachX = Math.Max(1, (int)spanX);
        int reachY = Math.Max(1, (int)spanY);
        for (int j = -reachY; j <= reachY; j++)
        {
            for (int i = -reachX; i <= reachX; i++)
            {
                Transform cellToTile = new Transform(
                    sx, 0, 0, sy,
                    ((i * op.XStep) - op.CellOriginX) * sx,
                    ((j * op.YStep) - op.CellOriginY) * sy);
                painter.PaintDisplayList(op.Cell, tile, tileH, cellToTile);
            }
        }

        return tile;
    }

    // The most cell draws a repeat period may take before the period is
    // filled with the cell's covered colour instead (3.35.0).
    private const double MaxPeriodDraws = 4096;

    // A period filled with the average colour of the pixels the cell's
    // content covers, drawn once at up to 64 x 64 over the cell; transparent
    // when the cell draws nothing.
    private PixelBuffer CoveredColourTile(TilingFillOp op, int tileW, int tileH)
    {
        const int Side = 64;
        PixelBuffer cell = new PixelBuffer(Side, Side);
        PageRasterizer painter = new PageRasterizer(_objects, new RenderOptions
        {
            Dpi = 72,
            AntiAlias = _options.AntiAlias,
            GammaCorrect = _options.GammaCorrect,
            Hinting = HintingMode.Off,
        });
        double cx = Side / Math.Max(op.CellWidth, 1e-9);
        double cy = Side / Math.Max(op.CellHeight, 1e-9);
        painter.PaintDisplayList(op.Cell, cell, Side, new Transform(cx, 0, 0, cy, -op.CellOriginX * cx, -op.CellOriginY * cy));

        double b = 0, g = 0, r = 0, weight = 0;
        for (int y = 0; y < Side; y++)
        {
            for (int x = 0; x < Side; x++)
            {
                (byte pb, byte pg, byte pr, byte pa) = cell.GetPixelBgra(x, y);
                double w = pa / 255.0;
                b += pb * w;
                g += pg * w;
                r += pr * w;
                weight += w;
            }
        }

        PixelBuffer tile = new PixelBuffer(tileW, tileH);
        if (weight <= 0)
        {
            return tile;
        }

        byte fb = (byte)Math.Round(b / weight);
        byte fg = (byte)Math.Round(g / weight);
        byte fr = (byte)Math.Round(r / weight);
        for (int y = 0; y < tileH; y++)
        {
            for (int x = 0; x < tileW; x++)
            {
                tile.SetPixelBgra(x, y, fb, fg, fr, 255);
            }
        }

        return tile;
    }

    private static PixelBuffer AverageToSinglePixel(PixelBuffer tile)
    {
        double b = 0, g = 0, r = 0, a = 0;
        for (int y = 0; y < tile.Height; y++)
        {
            for (int x = 0; x < tile.Width; x++)
            {
                (byte pb, byte pg, byte pr, byte pa) = tile.GetPixelBgra(x, y);
                double w = pa / 255.0;
                b += pb * w;
                g += pg * w;
                r += pr * w;
                a += pa;
            }
        }

        int n = tile.Width * tile.Height;
        PixelBuffer one = new PixelBuffer(1, 1);
        double alphaSum = a / 255.0;
        if (alphaSum > 0)
        {
            one.SetPixelBgra(
                0, 0,
                (byte)Math.Round(b / alphaSum), (byte)Math.Round(g / alphaSum), (byte)Math.Round(r / alphaSum),
                (byte)Math.Round(a / n));
        }

        return one;
    }

    private static double Wrap(double value)
    {
        double f = value - Math.Floor(value);
        return f >= 1.0 ? 0.0 : f;
    }

    private static double Square(double value) => value * value;

    // Intersects an op's own clip with the ambient (parent-of-form) clip. Both
    // are already in device space, so the combined region is their geometric
    // intersection. A null on either side means "no constraint from that side".
    private static ClipRegion? CombineClips(ClipRegion? own, ClipRegion? ambient)
    {
        if (own is null) { return ambient; }
        if (ambient is null) { return own; }
        return own.Combine(ambient);
    }

    // Snaps thin axis-aligned rectangles (hairline table borders) onto the
    // pixel grid so a sub-pixel-thin fill renders as one crisp, fully-covered
    // line instead of splitting its coverage faintly across two pixel rows or
    // columns. Only near-axis-aligned rectangles thinner than ~1.5px in one
    // dimension are affected; all other fills pass through unchanged.
    private static void SnapThinAxisAlignedRects(List<List<PointF>> subPaths)
    {
        const double thinThreshold = 1.5;

        foreach (List<PointF> sp in subPaths)
        {
            int n = sp.Count;

            // A rectangle is 4 distinct points, optionally repeating the first.
            bool closed = n == 5 && sp[0].X == sp[4].X && sp[0].Y == sp[4].Y;

            if (n != 4 && !closed)
            {
                continue;
            }

            double minX = sp[0].X, maxX = sp[0].X, minY = sp[0].Y, maxY = sp[0].Y;

            for (int i = 1; i < 4; i++)
            {
                if (sp[i].X < minX) { minX = sp[i].X; }
                if (sp[i].X > maxX) { maxX = sp[i].X; }
                if (sp[i].Y < minY) { minY = sp[i].Y; }
                if (sp[i].Y > maxY) { maxY = sp[i].Y; }
            }

            // Verify every vertex sits on a corner of the bounding box, i.e.
            // the shape is an axis-aligned rectangle (no diagonal edges).
            bool axisAligned = true;

            for (int i = 0; i < 4; i++)
            {
                bool onX = sp[i].X == minX || sp[i].X == maxX;
                bool onY = sp[i].Y == minY || sp[i].Y == maxY;

                if (!onX || !onY)
                {
                    axisAligned = false;
                    break;
                }
            }

            if (!axisAligned)
            {
                continue;
            }

            double width = maxX - minX;
            double height = maxY - minY;

            // Thin horizontal bar: snap the Y extent onto one pixel row.
            if (height < thinThreshold && width >= thinThreshold)
            {
                double center = (minY + maxY) / 2.0;
                double top = Math.Floor(center);
                double bottom = top + 1.0;
                ReplaceY(sp, minY, top);
                ReplaceY(sp, maxY, bottom);
            }
            // Thin vertical bar: snap the X extent onto one pixel column.
            else if (width < thinThreshold && height >= thinThreshold)
            {
                double center = (minX + maxX) / 2.0;
                double left = Math.Floor(center);
                double right = left + 1.0;
                ReplaceX(sp, minX, left);
                ReplaceX(sp, maxX, right);
            }
        }
    }

    private static void ReplaceX(List<PointF> sp, double oldX, double newX)
    {
        for (int i = 0; i < sp.Count; i++)
        {
            if (sp[i].X == oldX)
            {
                sp[i] = new PointF(newX, sp[i].Y);
            }
        }
    }

    private static void ReplaceY(List<PointF> sp, double oldY, double newY)
    {
        for (int i = 0; i < sp.Count; i++)
        {
            if (sp[i].Y == oldY)
            {
                sp[i] = new PointF(sp[i].X, newY);
            }
        }
    }

    // Snaps thin axis-aligned stroke segments onto pixel centres so a
    // hairline stroke renders as a single crisp, fully-covered pixel line
    // rather than splitting its coverage faintly across two rows/columns.
    private static void SnapThinStrokePath(List<List<PointF>> subPaths)
    {
        const double tolerance = 0.01;

        foreach (List<PointF> sp in subPaths)
        {
            for (int i = 0; i < sp.Count - 1; i++)
            {
                PointF a = sp[i];
                PointF b = sp[i + 1];

                double dx = Math.Abs(a.X - b.X);
                double dy = Math.Abs(a.Y - b.Y);

                if (dy <= tolerance && dx > tolerance)
                {
                    // Horizontal segment: snap its shared Y to a pixel centre.
                    double snapY = Math.Floor(a.Y) + 0.5;
                    sp[i] = new PointF(a.X, snapY);
                    sp[i + 1] = new PointF(b.X, snapY);
                }
                else if (dx <= tolerance && dy > tolerance)
                {
                    // Vertical segment: snap its shared X to a pixel centre.
                    double snapX = Math.Floor(a.X) + 0.5;
                    sp[i] = new PointF(snapX, a.Y);
                    sp[i + 1] = new PointF(snapX, b.Y);
                }
            }
        }
    }

    private void PaintFillOp(
        FillPathOp op, PixelBuffer buffer,
        double pageHeight, Transform outerTransform, ClipRegion? ambientClip)
    {
        GraphicsPath device = UserSpacePathToDevice(op.Path, pageHeight, outerTransform);
        PathFlattener flattener = new PathFlattener(_options.FlatnessTolerance);
        List<List<PointF>> subPaths = flattener.Flatten(device);
        SnapThinAxisAlignedRects(subPaths);
        ClipRegion? clip = CombineClips(BuildClipRegion(op.Clips, pageHeight, outerTransform), ambientClip);
        _scanline.BlendMode = op.BlendMode;
        _scanline.SoftMask = MaskFor(op, buffer, pageHeight, outerTransform);
        _scanline.SoftMaskWidth = buffer.Width;
        _scanline.Fill(buffer, subPaths, op.DisplayRgb ?? op.Color, op.Rule, clip);
        _scanline.BlendMode = PdfBlendMode.Normal;
        _scanline.SoftMask = null;
    }

    // Dash lengths are in user-space points, like the line width; scale them
    // to device pixels the same way.
    private double[] ScaleDash(double[] pattern, double outerScale)
    {
        double[] scaled = new double[pattern.Length];
        for (int i = 0; i < pattern.Length; i++)
        {
            scaled[i] = pattern[i] * _options.Scale * outerScale;
        }

        return scaled;
    }

    private void PaintStrokeOp(
        StrokePathOp op, PixelBuffer buffer,
        double pageHeight, Transform outerTransform, ClipRegion? ambientClip)
    {
        GraphicsPath device = UserSpacePathToDevice(op.Path, pageHeight, outerTransform);
        PathFlattener flattener = new PathFlattener(_options.FlatnessTolerance);
        List<List<PointF>> subPaths = flattener.Flatten(device);

        // 3.34.0 (#23): the space the list is drawn in scales the stroke too
        // (before, a stroke in a form XObject drawn under a scale kept its
        // unscaled width), and a pen that scales unevenly is elliptical.
        Transform outerLinear = new Transform(outerTransform.A, outerTransform.B, outerTransform.C, outerTransform.D, 0, 0);
        double outerScale = Math.Sqrt(Math.Abs((outerLinear.A * outerLinear.D) - (outerLinear.B * outerLinear.C)));
        if (!double.IsFinite(outerScale) || outerScale <= 0)
        {
            outerScale = 1.0;
        }

        if (op.Pen is Transform pen && TryStrokeElliptical(op, pen, outerLinear, subPaths, out List<List<PointF>>? elliptical))
        {
            PaintStrokeOutline(op, buffer, pageHeight, outerTransform, ambientClip, elliptical);
            return;
        }

        // Stroke width in op.Style is in PDF user-space points; scale to device.
        double deviceWidth = op.Style.Width * _options.Scale * outerScale;

        // Hairline crispening: a thin axis-aligned stroke (e.g. a table-cell
        // border drawn as "re S") whose 1px-wide body straddles a pixel
        // boundary splits its coverage across two rows/columns and renders
        // faint or broken. Snap each axis-aligned segment centre onto a pixel
        // centre and clamp the width to at least one device pixel so the line
        // lands fully within a single row/column at full coverage.
        if (deviceWidth <= 1.5)
        {
            SnapThinStrokePath(subPaths);
            deviceWidth = Math.Max(1.0, deviceWidth);
        }

        StrokeStyle deviceStyle = new StrokeStyle
        {
            Width = deviceWidth,
            Cap = op.Style.Cap,
            Join = op.Style.Join,
            MiterLimit = op.Style.MiterLimit,
            DashPattern = ScaleDash(op.Style.DashPattern, outerScale),
            DashOffset = op.Style.DashOffset * _options.Scale * outerScale,
            Color = op.Style.Color,
        };

        List<List<PointF>> filled = _stroke.Expand(subPaths, deviceStyle);
        PaintStrokeOutline(op, buffer, pageHeight, outerTransform, ambientClip, filled);
    }

    // 3.34.0 (#23): a stroke whose pen (with the drawing space and the device
    // scale) stretches one direction by more than 1% over the other, and
    // whose widest direction is more than 1.5 device pixels, is stroked in its
    // own user space and the outline mapped to the device: the line is wider
    // across the stretched direction, as PDF 32000-1:2008 §8.4.3.2 says.
    // (Before, one width, the square root of the scale's determinant, was
    // used in every direction.) The user space is scaled evenly to device
    // size first, so round caps and joins keep their smoothness.
    private bool TryStrokeElliptical(
        StrokePathOp op, Transform pen, Transform outerLinear, List<List<PointF>> deviceSubPaths, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out List<List<PointF>>? outline)
    {
        outline = null;
        double s = _options.Scale;
        Transform m = pen.Multiply(outerLinear).Multiply(new Transform(s, 0, 0, -s, 0, 0));
        double det = Math.Abs((m.A * m.D) - (m.B * m.C));
        double sumSq = (m.A * m.A) + (m.B * m.B) + (m.C * m.C) + (m.D * m.D);
        double disc = Math.Sqrt(Math.Max(0, (sumSq * sumSq / 4) - (det * det)));
        double stretchMax = Math.Sqrt((sumSq / 2) + disc);
        double stretchMin = Math.Sqrt(Math.Max(0, (sumSq / 2) - disc));
        if (!double.IsFinite(det) || det <= 1e-12 || stretchMin <= 0
            || stretchMax / stretchMin <= 1.01 || op.UserWidth * stretchMax <= 1.5)
        {
            return false;
        }

        double k = Math.Sqrt(det);
        Transform shape = new Transform(m.A / k, m.B / k, m.C / k, m.D / k, 0, 0);
        Transform inverse;
        try
        {
            inverse = shape.Invert();
        }
        catch (InvalidOperationException)
        {
            return false;
        }

        List<List<PointF>> local = new List<List<PointF>>(deviceSubPaths.Count);
        foreach (List<PointF> sub in deviceSubPaths)
        {
            List<PointF> mapped = new List<PointF>(sub.Count);
            foreach (PointF p in sub)
            {
                mapped.Add(Apply(inverse, p));
            }

            local.Add(mapped);
        }

        double[] dash = new double[op.UserDash.Length];
        for (int i = 0; i < dash.Length; i++)
        {
            dash[i] = op.UserDash[i] * k;
        }

        StrokeStyle style = new StrokeStyle
        {
            Width = op.UserWidth * k,
            Cap = op.Style.Cap,
            Join = op.Style.Join,
            MiterLimit = op.Style.MiterLimit,
            DashPattern = dash,
            DashOffset = op.UserDashOffset * k,
            Color = op.Style.Color,
        };

        outline = _stroke.Expand(local, style);
        foreach (List<PointF> sub in outline)
        {
            for (int i = 0; i < sub.Count; i++)
            {
                sub[i] = Apply(shape, sub[i]);
            }
        }

        return true;
    }

    private static PointF Apply(Transform t, PointF p) =>
        new PointF((t.A * p.X) + (t.C * p.Y), (t.B * p.X) + (t.D * p.Y));

    private void PaintStrokeOutline(
        StrokePathOp op, PixelBuffer buffer, double pageHeight, Transform outerTransform, ClipRegion? ambientClip, List<List<PointF>> filled)
    {
        ClipRegion? clip = CombineClips(BuildClipRegion(op.Clips, pageHeight, outerTransform), ambientClip);
        _scanline.BlendMode = op.BlendMode;
        _scanline.SoftMask = MaskFor(op, buffer, pageHeight, outerTransform);
        _scanline.SoftMaskWidth = buffer.Width;
        _scanline.Fill(buffer, filled, op.DisplayRgb ?? op.Style.Color, FillRule.NonZeroWinding, clip);
        _scanline.BlendMode = PdfBlendMode.Normal;
        _scanline.SoftMask = null;
    }

    private void PaintGlyphOp(
        DrawGlyphOp op, PixelBuffer buffer,
        double pageHeight, Transform outerTransform, ClipRegion? ambientClip)
    {
        // The glyph outline is in PDF user space with textMatrix and CTM
        // already applied by DisplayListBuilder. Transform to device space.
        GraphicsPath device = UserSpacePathToDevice(op.Path, pageHeight, outerTransform);

        PathFlattener flattener = new PathFlattener(_options.FlatnessTolerance);
        List<List<PointF>> subPaths = flattener.Flatten(device);
        ClipRegion? clip = CombineClips(BuildClipRegion(op.Clips, pageHeight, outerTransform), ambientClip);
        _scanline.BlendMode = op.BlendMode;
        _scanline.SoftMask = MaskFor(op, buffer, pageHeight, outerTransform);
        _scanline.SoftMaskWidth = buffer.Width;
        _scanline.Fill(buffer, subPaths, op.DisplayRgb ?? op.Color, FillRule.NonZeroWinding, clip);
        _scanline.BlendMode = PdfBlendMode.Normal;
        _scanline.SoftMask = null;
    }

    private void PaintImageOp(
        DrawImageOp op, PixelBuffer buffer,
        double pageHeight, Transform outerTransform, ClipRegion? ambientClip)
    {
        Transform imageToOuter = op.DeviceTransform.Multiply(outerTransform);
        double scale = _options.Scale;

        // 3.34.0 (#50, D-348): an image whose matrix rotates, skews or flips
        // it is drawn through its full matrix. Before, it was drawn as its
        // upright box, skipped (a negative x scale, a 90-degree turn), or
        // drawn unflipped (a negative y scale).
        if (imageToOuter.B != 0 || imageToOuter.C != 0 || !(imageToOuter.A > 0) || !(imageToOuter.D > 0))
        {
            ClipRegion? generalClip = CombineClips(BuildClipRegion(op.Clips, pageHeight, outerTransform), ambientClip);
            if (generalClip is not null && generalClip.IsEmpty)
            {
                return;
            }

            float[]? generalMask = MaskFor(op, buffer, pageHeight, outerTransform);
            CompositeImageAffine(
                op.Image, buffer, imageToOuter, pageHeight, scale, generalClip, op.Alpha,
                op.BlendMode, generalMask, buffer.Width);
            return;
        }

        // Axis-aligned case (matches pre-v2 behaviour exactly):
        //   destX = E * scale
        //   destY = (pageH - F) * scale - destH
        //   destW = A * scale
        //   destH = |D| * scale
        double destX = imageToOuter.E * scale;
        double destY = (pageHeight - imageToOuter.F) * scale;
        double destW = imageToOuter.A * scale;
        double destH = Math.Abs(imageToOuter.D) * scale;

        if (destW <= 0 || destH <= 0)
        {
            return;
        }

        ClipRegion? clip = CombineClips(BuildClipRegion(op.Clips, pageHeight, outerTransform), ambientClip);

        if (clip is not null && clip.IsEmpty)
        {
            return;
        }

        float[]? smask = MaskFor(op, buffer, pageHeight, outerTransform);
        CompositeImage(
            op.Image, buffer, destX, destY - destH, destW, destH, clip, op.Alpha,
            op.BlendMode, smask, buffer.Width);
    }

    // The soft-mask coverage for an op: its own mask, or else the mask in
    // effect at the Do of the form it is in (3.34.0, #42).
    private float[]? MaskFor(RenderOp op, PixelBuffer buffer, double pageHeight, Transform outerTransform) =>
        op.SoftMask is null ? _ambientMask : GetSoftMask(op.SoftMask, buffer, pageHeight, outerTransform);

    private void PaintNestedOp(
        NestedDisplayListOp op, PixelBuffer buffer,
        double pageHeight, Transform outerTransform, ClipRegion? ambientClip)
    {
        // 3.34.0 (#42, D-264): a soft mask set in the graphics state before
        // the Do applies to everything the form paints (PDF 32000-1:2008
        // §11.6.4.3). Its coverage is made in the space of the Do, then each
        // object of the form that sets no mask of its own uses it.
        if (op.Layered)
        {
            // 3.37.0 (#68, cp39c, D-460): an isolated knockout group composites
            // through the shape path, where shape (not alpha) drives replacement,
            // in RGB or CMYK. Non-isolated knockout keeps the existing path.
            if (op.ShapeEngaged && op.Knockout && op.Isolated)
            {
                PaintShapeKnockoutGroup(op, buffer, pageHeight, outerTransform, ambientClip);
                return;
            }

            // 3.37.0 (#68, cp39, D-460): a shape-engaged group (one painting
            // under /AIS) composites with a shape channel so /AIS is exact. This
            // subsumes the CMYK path when the group is also CMYK (channels = 4).
            if (op.ShapeEngaged && !op.Knockout)
            {
                PaintShapeGroup(op, buffer, pageHeight, outerTransform, ambientClip);
                return;
            }

            // 3.37.0 (#68, D-457): an isolated group whose blend colour space is
            // CMYK composites in CMYK. A non-isolated CMYK group with a Normal
            // blend stays on the RGB path (D3), and a CMYK knockout group is a
            // later checkpoint — both fall through to PaintLayeredGroup.
            if (op.BlendSpace == GroupBlendSpace.Cmyk
                && !op.Knockout
                && (op.Isolated || op.BlendMode != PdfBlendMode.Normal))
            {
                PaintCmykIsolatedGroup(op, buffer, pageHeight, outerTransform, ambientClip);
                return;
            }

            PaintLayeredGroup(op, buffer, pageHeight, outerTransform, ambientClip);
            return;
        }

        float[]? outerMask = _ambientMask;
        if (op.SoftMask is not null)
        {
            _ambientMask = GetSoftMask(op.SoftMask, buffer, pageHeight, outerTransform);
        }

        try
        {
            PaintNestedOpCore(op, buffer, pageHeight, outerTransform, ambientClip);
        }
        finally
        {
            _ambientMask = outerMask;
        }
    }

    // Most objects of a knockout group drawn one by one; past this the group
    // is drawn as an ordinary layer.
    private const int MaxKnockoutObjects = 256;

    // 3.37.0 (#68 cp39, D-460 Finding 1): a CMYK or shape-channel group layer is
    // a full-page extra buffer; past these bounds the group falls back SILENTLY
    // to ordinary RGB compositing (the rasterizer has no warning channel, like
    // every other raster budget). Documented in KNOWN-LIMITATIONS.
    private const long MaxGroupLayerPixels = 8_000_000;
    private const int MaxGroupLayerDepth = 4;

    // Nesting depth of CMYK/shape group layers currently being composited.
    private int _groupLayerDepth;

    // 3.35.0 (backlog 64, D-370): a transparency group drawn into a layer of
    // its own, then composited onto the page as one object with the group's
    // alpha, blend mode and soft mask (PDF 32000-1:2008 §11.4).
    //  - An isolated group starts from a transparent layer; the layer is
    //    composited with the group's blend mode.
    //  - A non-isolated group starts from a copy of what is under it, so its
    //    objects blend with that backdrop; the result replaces the backdrop
    //    where the group painted, weighted by the group's alpha and mask.
    //    One composited with a blend mode other than Normal is drawn as
    //    isolated (removing the backdrop from the group's result is not
    //    modelled), which is what Poppler and MuPDF draw for such stacks.
    //  - In a knockout group (§11.4.6) each object is drawn alone over the
    //    group's initial backdrop and replaces, by its shape, what earlier
    //    objects of the group painted.
    private void PaintLayeredGroup(
        NestedDisplayListOp op, PixelBuffer buffer,
        double pageHeight, Transform outerTransform, ClipRegion? ambientClip)
    {
        float[]? mask = op.SoftMask is not null
            ? GetSoftMask(op.SoftMask, buffer, pageHeight, outerTransform)
            : _ambientMask;
        int width = buffer.Width;
        int height = buffer.Height;
        PixelBuffer layer = new PixelBuffer(width, height);
        bool isolated = op.Isolated || op.BlendMode != PdfBlendMode.Normal;
        if (!isolated)
        {
            CopyPixels(buffer, layer, 0, 0, width, height);
        }

        float[]? outerMask = _ambientMask;
        _ambientMask = null;
        try
        {
            if (op.Knockout && op.Inner.Ops.Count > 1 && op.Inner.Ops.Count <= MaxKnockoutObjects)
            {
                PaintKnockoutObjects(op, layer, isolated ? null : buffer, pageHeight, outerTransform, ambientClip);
            }
            else
            {
                PaintNestedOpCore(op, layer, pageHeight, outerTransform, ambientClip);
            }
        }
        finally
        {
            _ambientMask = outerMask;
        }

        float groupAlpha = (float)Math.Clamp(op.LayerAlpha, 0.0, 1.0);
        ReadOnlySpan<byte> before = buffer.Pixels;
        for (int y = 0; y < height; y++)
        {
            PdfWorkScope.ThrowIfCancellationRequested();
            for (int x = 0; x < width; x++)
            {
                (byte b, byte g, byte r, byte a) = layer.GetPixelBgra(x, y);
                if (isolated)
                {
                    if (a == 0)
                    {
                        continue;
                    }

                    ColorF src = ColorF.FromRgb(r / 255f, g / 255f, b / 255f, a / 255f * groupAlpha);
                    WriteBlended(buffer, x, y, src, op.BlendMode, mask, width);
                    continue;
                }

                int o = ((y * width) + x) * 4;
                if (before[o] == b && before[o + 1] == g && before[o + 2] == r && before[o + 3] == a)
                {
                    continue;
                }

                float weight = groupAlpha * (mask is null ? 1f : mask[(y * width) + x]);
                if (weight <= 0f)
                {
                    continue;
                }

                LerpPixel(buffer, x, y, before.Slice(o, 4), b, g, r, a, weight);
            }
        }
    }

    // 3.37.0 (#68, D-457): a transparency group whose blend colour space is
    // CMYK composites its interior in CMYK, so separable blend modes act per
    // cyan/magenta/yellow/key channel rather than per RGB channel. The interior
    // is painted object by object into a CMYK accumulation buffer, then
    // converted to RGB once at the group boundary (the same naive CMYK→RGB
    // formula vector CMYK fills deposit through) and composited onto the page
    // with the group's constant alpha, blend mode and soft mask. Routed here
    // only for isolated CMYK groups; a non-isolated CMYK group with a Normal
    // blend stays on the RGB path (D3) and CMYK knockout is a later checkpoint.
    private void PaintCmykIsolatedGroup(
        NestedDisplayListOp op, PixelBuffer buffer,
        double pageHeight, Transform outerTransform, ClipRegion? ambientClip)
    {
        int width = buffer.Width;
        int height = buffer.Height;

        // D-460 Finding 1: past the caps, fall back silently to RGB compositing.
        if ((long)width * height > MaxGroupLayerPixels || _groupLayerDepth >= MaxGroupLayerDepth)
        {
            PaintLayeredGroup(op, buffer, pageHeight, outerTransform, ambientClip);
            return;
        }

        float[]? mask = op.SoftMask is not null
            ? GetSoftMask(op.SoftMask, buffer, pageHeight, outerTransform)
            : _ambientMask;
        PdfWorkScope.ChargeMemory((long)width * height * CmykBuffer.BytesPerPixel);
        CmykBuffer layer = new CmykBuffer(width, height);
        _groupLayerDepth++;

        Transform innerToPage = op.CtmComposition.Multiply(outerTransform);
        ClipRegion? parentClip = CombineClips(
            BuildClipRegion(op.Clips, pageHeight, outerTransform), ambientClip);

        // Each interior object is rendered alone into a scratch buffer to get its
        // anti-aliased coverage; its native CMYK colour (for a solid-colour fill,
        // stroke or glyph) or, failing that, its rendered colour converted to
        // CMYK is deposited into the CMYK layer in CMYK. Shared with the page-level
        // overprint path (PaintPageInCmyk).
        CompositeOpsIntoCmyk(op.Inner.Ops, layer, width, height, pageHeight, innerToPage, parentClip);

        float groupAlpha = (float)Math.Clamp(op.LayerAlpha, 0.0, 1.0);
        for (int y = 0; y < height; y++)
        {
            PdfWorkScope.ThrowIfCancellationRequested();
            for (int x = 0; x < width; x++)
            {
                (float c, float m, float yv, float k, float a) = layer.Get(x, y);
                if (a <= 0f)
                {
                    continue;
                }

                ColorF rgb = ColorF.FromCmyk(c, m, yv, k).ToRgb();
                ColorF src = ColorF.FromRgb(rgb.R, rgb.G, rgb.B, a * groupAlpha);
                WriteBlended(buffer, x, y, src, op.BlendMode, mask, width);
            }
        }

        _groupLayerDepth--;
    }

    // 3.37.0 (#68 / overprint cp43): composite an op list into a CMYK accumulation
    // buffer. Each op is rendered alone into a scratch RGB buffer for its
    // anti-aliased coverage (clip, soft mask, alpha), then its native/uniform CMYK
    // colour — or, for other content, its rendered colour converted to CMYK — is
    // deposited per CMYK channel, honouring overprint (PDF §8.6.3). Shared by the
    // isolated CMYK group (PaintCmykIsolatedGroup) and the page-level overprint
    // path (PaintPageInCmyk).
    private void CompositeOpsIntoCmyk(
        IReadOnlyList<RenderOp> ops, CmykBuffer layer, int width, int height,
        double pageHeight, Transform innerToPage, ClipRegion? parentClip)
    {
        PixelBuffer shape = new PixelBuffer(width, height);
        float[]? outerMask = _ambientMask;
        _ambientMask = null;
        try
        {
            foreach (RenderOp child in ops)
            {
                PdfWorkScope.ThrowIfCancellationRequested();
                PageDisplayList single = new PageDisplayList(new RenderOp[] { child }, 0, 0);
                PaintDisplayList(single, shape, pageHeight, innerToPage, parentClip);
                if (!Bounds(shape, out int x0, out int y0, out int x1, out int y1, out int _))
                {
                    continue;
                }

                ColorF? solid = UniformColor(child);
                PdfBlendMode childMode = BlendModes.IsNonSeparable(child.BlendMode)
                    ? PdfBlendMode.Normal
                    : child.BlendMode;

                // A CMYK image child deposits native CMYK ink (same geometry as
                // CompositeImage); any other child keeps the RGB-rounded colour.
                // Coverage still comes from the scratch render, so clip, soft mask,
                // alpha and AA are unchanged.
                DrawImageOp? cmykImage = solid is null && child is DrawImageOp dio && dio.Image.HasCmyk ? dio : null;
                Transform imageToOuter = default;
                double imageScale = 0;
                if (cmykImage is not null)
                {
                    imageToOuter = cmykImage.DeviceTransform.Multiply(innerToPage);
                    imageScale = _options.Scale;
                }

                for (int y = y0; y <= y1; y++)
                {
                    for (int x = x0; x <= x1; x++)
                    {
                        (byte sb, byte sg, byte sr, byte sa) = shape.GetPixelBgra(x, y);
                        if (sa == 0)
                        {
                            continue;
                        }

                        float cov = sa / 255f;
                        ColorF srcColour = solid ?? ColorF.FromRgb8(sr, sg, sb);
                        CompositeCmyk(layer, x, y, GroupCmyk(cmykImage, imageToOuter, imageScale, pageHeight, x, y, srcColour), cov, childMode, child.Overprint, child.OverprintMode);
                    }
                }

                for (int y = y0; y <= y1; y++)
                {
                    for (int x = x0; x <= x1; x++)
                    {
                        shape.SetPixelBgra(x, y, 0, 0, 0, 0);
                    }
                }
            }
        }
        finally
        {
            _ambientMask = outerMask;
        }
    }

    // 3.37.0 (overprint cp43, D-463): a page that uses overprint is composited in
    // a CMYK accumulation buffer so overprint preserves backdrop colorants
    // page-wide (PDF §8.6.3), then converted to RGB once and blended over the
    // background. Engaged only when the page sets overprint; otherwise the
    // ordinary RGB page path runs and output is byte-identical. Past the group-
    // layer caps it falls back silently to the RGB page path (overprint then not
    // simulated), as every raster budget does.
    private void PaintPageInCmyk(PageDisplayList list, PixelBuffer buffer, double pageHeight, Transform outer)
    {
        int width = buffer.Width;
        int height = buffer.Height;
        if ((long)width * height > MaxGroupLayerPixels || _groupLayerDepth >= MaxGroupLayerDepth)
        {
            PaintDisplayList(list, buffer, pageHeight, outer);
            return;
        }

        PdfWorkScope.ChargeMemory((long)width * height * CmykBuffer.BytesPerPixel);
        CmykBuffer layer = new CmykBuffer(width, height);
        _groupLayerDepth++;
        CompositeOpsIntoCmyk(list.Ops, layer, width, height, pageHeight, outer, null);
        _groupLayerDepth--;

        for (int y = 0; y < height; y++)
        {
            PdfWorkScope.ThrowIfCancellationRequested();
            for (int x = 0; x < width; x++)
            {
                (float c, float m, float yv, float k, float a) = layer.Get(x, y);
                if (a <= 0f)
                {
                    continue;
                }

                ColorF rgb = ColorF.FromCmyk(c, m, yv, k).ToRgb();
                buffer.BlendPixel(x, y, ColorF.FromRgb(rgb.R, rgb.G, rgb.B, a), _options.GammaCorrect);
            }
        }
    }

    // True when the display list, or any list it reaches, paints an op with
    // overprint on (ExtGState /OP or /op). Mirrors UsesBlendModes' shared-list
    // walk. Drives the page-level CMYK overprint path.
    private static bool UsesOverprint(PageDisplayList root)
    {
        HashSet<PageDisplayList> visited = new HashSet<PageDisplayList>(ReferenceEqualityComparer.Instance);
        Stack<PageDisplayList> pending = new Stack<PageDisplayList>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            PageDisplayList list = pending.Pop();
            if (!visited.Add(list))
            {
                continue;
            }

            foreach (RenderOp op in list.Ops)
            {
                if (op.Overprint)
                {
                    return true;
                }

                if (op is NestedDisplayListOp nested)
                {
                    pending.Push(nested.Inner);
                }
                else if (op is TilingFillOp tiling)
                {
                    pending.Push(tiling.Cell);
                }
            }
        }

        return false;
    }

    // 3.37.0 (#68 cp39, D-460): a shape-engaged group (one painting under /AIS)
    // composites its interior in a ShapeLayer that tracks colour, alpha AND
    // shape separately, so the alpha-is-shape split is exact. Colour channels are
    // RGB (3) or, for a CMYK-blend-space group, CMYK (4); the layer converts to
    // RGB only at the boundary. Routed here for non-knockout shape-engaged groups
    // (knockout is cp39c); past the caps it falls back silently to RGB.
    private void PaintShapeGroup(
        NestedDisplayListOp op, PixelBuffer buffer,
        double pageHeight, Transform outerTransform, ClipRegion? ambientClip)
    {
        int width = buffer.Width;
        int height = buffer.Height;
        if ((long)width * height > MaxGroupLayerPixels || _groupLayerDepth >= MaxGroupLayerDepth)
        {
            PaintLayeredGroup(op, buffer, pageHeight, outerTransform, ambientClip);
            return;
        }

        int channels = op.BlendSpace == GroupBlendSpace.Cmyk ? 4 : 3;
        float[]? mask = op.SoftMask is not null
            ? GetSoftMask(op.SoftMask, buffer, pageHeight, outerTransform)
            : _ambientMask;
        PdfWorkScope.ChargeMemory((long)width * height * (channels + 2));
        ShapeLayer layer = new ShapeLayer(width, height, channels);
        _groupLayerDepth++;

        Transform innerToPage = op.CtmComposition.Multiply(outerTransform);
        ClipRegion? parentClip = CombineClips(
            BuildClipRegion(op.Clips, pageHeight, outerTransform), ambientClip);

        PixelBuffer shape = new PixelBuffer(width, height);
        float[] cs = new float[4];
        float[] cb = new float[4];
        float[] co = new float[4];
        float[]? outerMask = _ambientMask;
        _ambientMask = null;
        try
        {
            foreach (RenderOp child in op.Inner.Ops)
            {
                PdfWorkScope.ThrowIfCancellationRequested();
                PageDisplayList single = new PageDisplayList(new RenderOp[] { child }, 0, 0);
                PaintDisplayList(single, shape, pageHeight, innerToPage, parentClip);
                if (!Bounds(shape, out int x0, out int y0, out int x1, out int y1, out int _))
                {
                    continue;
                }

                ColorF? solid = UniformColor(child);
                double q = child.Opacity <= 0.0 ? 0.0 : (child.Opacity >= 1.0 ? 1.0 : child.Opacity);
                bool alphaIsShape = child.AlphaIsShape;
                PdfBlendMode childMode = BlendModes.IsNonSeparable(child.BlendMode)
                    ? PdfBlendMode.Normal
                    : child.BlendMode;

                // 3.37.0 (#68 cp40, D-461): a CMYK image child in a CMYK-space
                // shape group deposits native CMYK ink; see GroupCmyk.
                DrawImageOp? cmykImage = channels == 4 && solid is null && child is DrawImageOp dio && dio.Image.HasCmyk ? dio : null;
                Transform imageToOuter = default;
                double imageScale = 0;
                if (cmykImage is not null)
                {
                    imageToOuter = cmykImage.DeviceTransform.Multiply(innerToPage);
                    imageScale = _options.Scale;
                }

                for (int y = y0; y <= y1; y++)
                {
                    for (int x = x0; x <= x1; x++)
                    {
                        (byte sb, byte sg, byte sr, byte sa) = shape.GetPixelBgra(x, y);
                        if (sa == 0)
                        {
                            continue;
                        }

                        float cov = sa / 255f;
                        ColorF srcColour = solid ?? ColorF.FromRgb8(sr, sg, sb);
                        if (channels == 4)
                        {
                            ColorF cmyk = GroupCmyk(cmykImage, imageToOuter, imageScale, pageHeight, x, y, srcColour);
                            cs[0] = cmyk.C0;
                            cs[1] = cmyk.C1;
                            cs[2] = cmyk.C2;
                            cs[3] = cmyk.C3;
                        }
                        else
                        {
                            ColorF rgb = srcColour.ToRgb();
                            cs[0] = rgb.R;
                            cs[1] = rgb.G;
                            cs[2] = rgb.B;
                        }

                        float srcAlpha = cov * (float)q;
                        float srcShape = alphaIsShape ? (cov * (float)q) : cov;
                        CompositeShape(layer, x, y, cs, channels, srcAlpha, srcShape, childMode, cb, co);
                    }
                }

                for (int y = y0; y <= y1; y++)
                {
                    for (int x = x0; x <= x1; x++)
                    {
                        shape.SetPixelBgra(x, y, 0, 0, 0, 0);
                    }
                }
            }
        }
        finally
        {
            _ambientMask = outerMask;
        }

        float groupAlpha = (float)Math.Clamp(op.LayerAlpha, 0.0, 1.0);
        for (int y = 0; y < height; y++)
        {
            PdfWorkScope.ThrowIfCancellationRequested();
            for (int x = 0; x < width; x++)
            {
                layer.Get(x, y, cb, out float a, out float _);
                if (a <= 0f)
                {
                    continue;
                }

                ColorF rgb = channels == 4
                    ? ColorF.FromCmyk(cb[0], cb[1], cb[2], cb[3]).ToRgb()
                    : ColorF.FromRgb(cb[0], cb[1], cb[2]);
                ColorF src = ColorF.FromRgb(rgb.R, rgb.G, rgb.B, a * groupAlpha);
                WriteBlended(buffer, x, y, src, op.BlendMode, mask, width);
            }
        }

        _groupLayerDepth--;
    }

    // One object composited into a shape layer with the full separable-blend
    // compositing formula (PDF 32000-1:2008 §11.3.6-7): alpha and shape union
    // independently, colour weighted by alpha. cb/co are per-call scratch.
    private static void CompositeShape(
        ShapeLayer layer, int x, int y, float[] cs, int channels,
        float srcAlpha, float srcShape, PdfBlendMode mode, float[] cb, float[] co)
    {
        if (srcAlpha <= 0f && srcShape <= 0f)
        {
            return;
        }

        layer.Get(x, y, cb, out float backA, out float backShape);
        float outA = srcAlpha + (backA * (1f - srcAlpha));
        float outShape = srcShape + (backShape * (1f - srcShape));
        if (outA <= 0f)
        {
            layer.Set(x, y, cs, 0f, outShape);
            return;
        }

        for (int c = 0; c < channels; c++)
        {
            double blended = mode == PdfBlendMode.Normal ? cs[c] : BlendModes.Blend(mode, cb[c], cs[c]);
            double num =
                ((1.0 - backA) * srcAlpha * cs[c])
                + (backA * srcAlpha * blended)
                + ((1.0 - srcAlpha) * backA * cb[c]);
            co[c] = (float)(num / outA);
        }

        layer.Set(x, y, co, outA, outShape);
    }

    // 3.37.0 (#68 cp39c, D-460): an isolated knockout group through the shape
    // channel. Each element composites over the group's initial (transparent)
    // backdrop, and its SHAPE — not its alpha — decides how much it replaces of
    // the elements before it (PDF 32000-1:2008 §11.4.6). Colour channels are RGB
    // (3) or CMYK (4); the layer converts to RGB at the boundary. Past the caps
    // it falls back silently to the ordinary RGB knockout path.
    private void PaintShapeKnockoutGroup(
        NestedDisplayListOp op, PixelBuffer buffer,
        double pageHeight, Transform outerTransform, ClipRegion? ambientClip)
    {
        int width = buffer.Width;
        int height = buffer.Height;
        if ((long)width * height > MaxGroupLayerPixels || _groupLayerDepth >= MaxGroupLayerDepth)
        {
            PaintLayeredGroup(op, buffer, pageHeight, outerTransform, ambientClip);
            return;
        }

        int channels = op.BlendSpace == GroupBlendSpace.Cmyk ? 4 : 3;
        float[]? mask = op.SoftMask is not null
            ? GetSoftMask(op.SoftMask, buffer, pageHeight, outerTransform)
            : _ambientMask;
        PdfWorkScope.ChargeMemory((long)width * height * (channels + 2));
        ShapeLayer layer = new ShapeLayer(width, height, channels);
        _groupLayerDepth++;

        Transform innerToPage = op.CtmComposition.Multiply(outerTransform);
        ClipRegion? parentClip = CombineClips(
            BuildClipRegion(op.Clips, pageHeight, outerTransform), ambientClip);

        PixelBuffer shape = new PixelBuffer(width, height);
        float[] cs = new float[4];
        float[] cb = new float[4];
        float[] co = new float[4];
        float[]? outerMask = _ambientMask;
        _ambientMask = null;
        try
        {
            foreach (RenderOp child in op.Inner.Ops)
            {
                PdfWorkScope.ThrowIfCancellationRequested();
                PageDisplayList single = new PageDisplayList(new RenderOp[] { child }, 0, 0);
                PaintDisplayList(single, shape, pageHeight, innerToPage, parentClip);
                if (!Bounds(shape, out int x0, out int y0, out int x1, out int y1, out int _))
                {
                    continue;
                }

                ColorF? solid = UniformColor(child);
                double q = child.Opacity <= 0.0 ? 0.0 : (child.Opacity >= 1.0 ? 1.0 : child.Opacity);
                bool alphaIsShape = child.AlphaIsShape;

                // 3.37.0 (#68 cp40, D-461): a CMYK image child in a CMYK-space
                // knockout group deposits native CMYK ink; see GroupCmyk.
                DrawImageOp? cmykImage = channels == 4 && solid is null && child is DrawImageOp dio && dio.Image.HasCmyk ? dio : null;
                Transform imageToOuter = default;
                double imageScale = 0;
                if (cmykImage is not null)
                {
                    imageToOuter = cmykImage.DeviceTransform.Multiply(innerToPage);
                    imageScale = _options.Scale;
                }

                for (int y = y0; y <= y1; y++)
                {
                    for (int x = x0; x <= x1; x++)
                    {
                        (byte sb, byte sg, byte sr, byte sa) = shape.GetPixelBgra(x, y);
                        if (sa == 0)
                        {
                            continue;
                        }

                        float cov = sa / 255f;
                        ColorF srcColour = solid ?? ColorF.FromRgb8(sr, sg, sb);
                        if (channels == 4)
                        {
                            ColorF cmyk = GroupCmyk(cmykImage, imageToOuter, imageScale, pageHeight, x, y, srcColour);
                            cs[0] = cmyk.C0;
                            cs[1] = cmyk.C1;
                            cs[2] = cmyk.C2;
                            cs[3] = cmyk.C3;
                        }
                        else
                        {
                            ColorF rgb = srcColour.ToRgb();
                            cs[0] = rgb.R;
                            cs[1] = rgb.G;
                            cs[2] = rgb.B;
                        }

                        float srcAlpha = cov * (float)q;
                        float srcShape = alphaIsShape ? (cov * (float)q) : cov;
                        KnockoutShape(layer, x, y, cs, channels, srcAlpha, srcShape, cb, co);
                    }
                }

                for (int y = y0; y <= y1; y++)
                {
                    for (int x = x0; x <= x1; x++)
                    {
                        shape.SetPixelBgra(x, y, 0, 0, 0, 0);
                    }
                }
            }
        }
        finally
        {
            _ambientMask = outerMask;
        }

        float groupAlpha = (float)Math.Clamp(op.LayerAlpha, 0.0, 1.0);
        for (int y = 0; y < height; y++)
        {
            PdfWorkScope.ThrowIfCancellationRequested();
            for (int x = 0; x < width; x++)
            {
                layer.Get(x, y, cb, out float a, out float _);
                if (a <= 0f)
                {
                    continue;
                }

                ColorF rgb = channels == 4
                    ? ColorF.FromCmyk(cb[0], cb[1], cb[2], cb[3]).ToRgb()
                    : ColorF.FromRgb(cb[0], cb[1], cb[2]);
                ColorF src = ColorF.FromRgb(rgb.R, rgb.G, rgb.B, a * groupAlpha);
                WriteBlended(buffer, x, y, src, op.BlendMode, mask, width);
            }
        }

        _groupLayerDepth--;
    }

    // One element of an isolated knockout group composited over the transparent
    // initial backdrop: it REPLACES the accumulation by its shape (PDF §11.4.6).
    // alpha = srcShape-weighted union; colour weighted by alpha. No blend against
    // the (empty) backdrop. cb/co are per-call scratch.
    private static void KnockoutShape(
        ShapeLayer layer, int x, int y, float[] cs, int channels,
        float srcAlpha, float srcShape, float[] cb, float[] co)
    {
        layer.Get(x, y, cb, out float backA, out float backShape);
        float keep = 1f - srcShape;
        float outA = srcAlpha + (backA * keep);
        float outShape = srcShape + (backShape * keep);
        if (outA <= 0f)
        {
            layer.Set(x, y, cs, 0f, outShape);
            return;
        }

        for (int c = 0; c < channels; c++)
        {
            co[c] = (float)(((cs[c] * srcAlpha) + (cb[c] * backA * keep)) / outA);
        }

        layer.Set(x, y, co, outA, outShape);
    }

    // The uniform colour of a solid-colour interior object (fill, stroke or
    // glyph), or null for an object whose colour varies per pixel (image,
    // shading, pattern or nested group), which is deposited from its rendered
    // pixels instead.
    private static ColorF? UniformColor(RenderOp op) => op switch
    {
        FillPathOp f => f.Color,
        StrokePathOp s => s.Style.Color,
        DrawGlyphOp g => g.Color,
        _ => (ColorF?)null,
    };

    // 3.37.0 (#68 cp40, D-461): the native CMYK ink to deposit for a covered
    // pixel of a CMYK-group child. A CMYK image child samples its native CMYK
    // through the same device->image geometry CompositeImage / CompositeImageAffine
    // use, so the colour aligns with the coverage the scratch render produced; any
    // other child (or a pixel that maps outside the image) falls back to the
    // RGB-rounded colour converted to CMYK, exactly as before cp40.
    private static ColorF GroupCmyk(
        DrawImageOp? cmykImage, Transform imageToOuter, double imageScale, double pageHeight, int x, int y, ColorF fallback)
    {
        if (cmykImage is not null
            && TryImageCmyk(cmykImage.Image, imageToOuter, imageScale, pageHeight, x, y, out float c, out float m, out float yv, out float k))
        {
            return ColorF.FromCmyk(c, m, yv, k);
        }

        return fallback.ToCmyk();
    }

    // Native CMYK sample of a CMYK image at device pixel (px, py), mapped back
    // through the image's placement exactly as CompositeImage (axis-aligned) and
    // CompositeImageAffine (general matrix) map it, nearest-neighbour: the exact
    // source ink at the pixel centre (edge anti-aliasing is carried by the
    // scratch-render coverage, not re-done here). Returns false when the pixel
    // falls outside the image's unit square or the frame carries no native CMYK.
    private static bool TryImageCmyk(
        ImageFrame frame, Transform imageToOuter, double scale, double pageHeight, int px, int py,
        out float c, out float m, out float yv, out float k)
    {
        c = 0f;
        m = 0f;
        yv = 0f;
        k = 0f;
        int fw = frame.Width;
        int fh = frame.Height;
        if (fw <= 0 || fh <= 0 || !frame.HasCmyk)
        {
            return false;
        }

        int srcX;
        int srcY;
        double a = imageToOuter.A;
        double b = imageToOuter.B;
        double cc = imageToOuter.C;
        double d = imageToOuter.D;
        if (b != 0 || cc != 0 || !(a > 0) || !(d > 0))
        {
            double det = (a * d) - (b * cc);
            if (Math.Abs(det) < 1e-12)
            {
                return false;
            }

            double ia = d / det;
            double ib = -b / det;
            double ic = -cc / det;
            double id = a / det;
            double pageX = ((px + 0.5) / scale) - imageToOuter.E;
            double pageY = pageHeight - ((py + 0.5) / scale) - imageToOuter.F;
            double u = (ia * pageX) + (ic * pageY);
            double v = (ib * pageX) + (id * pageY);
            if (u < 0 || u >= 1 || v <= 0 || v > 1)
            {
                return false;
            }

            srcX = Math.Min(fw - 1, (int)(u * fw));
            srcY = Math.Min(fh - 1, (int)((1 - v) * fh));
        }
        else
        {
            double destX = imageToOuter.E * scale;
            double destW = a * scale;
            double destH = Math.Abs(d) * scale;
            double top = ((pageHeight - imageToOuter.F) * scale) - destH;
            if (destW <= 0 || destH <= 0)
            {
                return false;
            }

            double fracX = (px - destX) / destW;
            double fracY = (py - top) / destH;
            if (fracX < 0 || fracX >= 1 || fracY < 0 || fracY >= 1)
            {
                return false;
            }

            srcX = Math.Max(0, Math.Min(fw - 1, (int)(fracX * fw)));
            srcY = Math.Max(0, Math.Min(fh - 1, (int)(fracY * fh)));
        }

        (byte cb, byte mb, byte yb, byte kb) = frame.GetCmyk(srcX, srcY);
        c = cb / 255f;
        m = mb / 255f;
        yv = yb / 255f;
        k = kb / 255f;
        return true;
    }

    // Composites a source CMYK colour with coverage srcAlpha over one CMYK layer
    // pixel, applying the separable blend mode per channel against the backdrop
    // before the source-over (PDF 32000-1:2008 §11.3.5-6).
    private static void CompositeCmyk(
        CmykBuffer layer, int x, int y, ColorF src, float srcAlpha, PdfBlendMode mode,
        bool overprint = false, int overprintMode = 0)
    {
        if (srcAlpha <= 0f)
        {
            return;
        }

        (float bc, float bm, float by, float bk, float ba) = layer.Get(x, y);
        float outA = srcAlpha + (ba * (1f - srcAlpha));
        if (outA <= 0f)
        {
            layer.Set(x, y, 0f, 0f, 0f, 0f, 0f);
            return;
        }

        // Overprint (PDF §8.6.3, §8.6.3.2): a colorant the source does not paint is
        // left at the backdrop value instead of being composited. OPM 1 ("nonzero
        // overprint") leaves a colorant whose source value is 0; OPM 0 paints every
        // colorant of a DeviceCMYK source (so overprint then has no effect).
        float oc = LeavesBackdrop(overprint, overprintMode, src.C0) ? bc : CompositeCmykChannel(src.C0, bc, srcAlpha, ba, outA, mode);
        float om = LeavesBackdrop(overprint, overprintMode, src.C1) ? bm : CompositeCmykChannel(src.C1, bm, srcAlpha, ba, outA, mode);
        float oy = LeavesBackdrop(overprint, overprintMode, src.C2) ? by : CompositeCmykChannel(src.C2, by, srcAlpha, ba, outA, mode);
        float ok = LeavesBackdrop(overprint, overprintMode, src.C3) ? bk : CompositeCmykChannel(src.C3, bk, srcAlpha, ba, outA, mode);
        layer.Set(x, y, oc, om, oy, ok, outA);
    }

    // True when overprint leaves this colorant at the backdrop value: overprint on,
    // overprint mode 1, and the source colorant is zero (PDF §8.6.3.2).
    private static bool LeavesBackdrop(bool overprint, int overprintMode, float sourceValue)
    {
        return overprint && overprintMode == 1 && sourceValue == 0f;
    }

    // One colour channel of the general compositing formula (PDF §11.3.6):
    // Co·αo = (1-αb)·αs·Cs + αb·αs·B(Cb,Cs) + (1-αs)·αb·Cb, with B the separable
    // blend mode applied to the backdrop and source channel values directly.
    private static float CompositeCmykChannel(
        float cs, float cb, float srcA, float backA, float outA, PdfBlendMode mode)
    {
        double blended = mode == PdfBlendMode.Normal ? cs : BlendModes.Blend(mode, cb, cs);
        double num =
            ((1.0 - backA) * srcA * cs)
            + (backA * srcA * blended)
            + ((1.0 - srcA) * backA * cb);
        return (float)(num / outA);
    }

    // The objects of a knockout group, one at a time: each is drawn alone
    // (over a copy of the backdrop for a non-isolated group, else over
    // transparency) and its shape (drawn alone over transparency: its alpha
    // over its largest alpha, which is its coverage for an object of constant
    // alpha) decides how much it replaces of the layer.
    private void PaintKnockoutObjects(
        NestedDisplayListOp op, PixelBuffer layer, PixelBuffer? backdrop,
        double pageHeight, Transform outerTransform, ClipRegion? ambientClip)
    {
        int width = layer.Width;
        int height = layer.Height;
        Transform innerToPage = op.CtmComposition.Multiply(outerTransform);
        ClipRegion? parentClip = CombineClips(BuildClipRegion(op.Clips, pageHeight, outerTransform), ambientClip);
        PixelBuffer shape = new PixelBuffer(width, height);
        PixelBuffer? colour = backdrop is null ? null : new PixelBuffer(width, height);
        if (colour is not null)
        {
            CopyPixels(backdrop!, colour, 0, 0, width, height);
        }

        foreach (RenderOp child in op.Inner.Ops)
        {
            PdfWorkScope.ThrowIfCancellationRequested();
            PageDisplayList single = new PageDisplayList(new[] { child }, 0, 0);
            PaintDisplayList(single, shape, pageHeight, innerToPage, parentClip);
            if (!Bounds(shape, out int x0, out int y0, out int x1, out int y1, out int maxAlpha))
            {
                continue;
            }

            if (colour is not null)
            {
                PaintDisplayList(single, colour, pageHeight, innerToPage, parentClip);
            }

            PixelBuffer source = colour ?? shape;
            for (int y = y0; y <= y1; y++)
            {
                for (int x = x0; x <= x1; x++)
                {
                    (byte _, byte _, byte _, byte sa) = shape.GetPixelBgra(x, y);
                    if (sa == 0)
                    {
                        continue;
                    }

                    double f = Math.Min(1.0, (double)sa / maxAlpha);
                    (byte sb, byte sg, byte sr, byte sourceAlpha) = source.GetPixelBgra(x, y);
                    (byte lb, byte lg, byte lr, byte la) = layer.GetPixelBgra(x, y);
                    if (colour is not null)
                    {
                        // Over the backdrop the object's colour is final:
                        // replace the layer by its shape.
                        layer.SetPixelBgra(x, y, Lerp(lb, sb, (float)f), Lerp(lg, sg, (float)f), Lerp(lr, sr, (float)f), Lerp(la, sourceAlpha, (float)f));
                        continue;
                    }

                    // Over transparency, premultiplied: layer = object + (1 - shape) * layer.
                    double s = sa / 255.0;
                    double keep = (1.0 - f) * (la / 255.0);
                    double outA = s + keep;
                    if (outA <= 0.0)
                    {
                        layer.SetPixelBgra(x, y, 0, 0, 0, 0);
                        continue;
                    }

                    layer.SetPixelBgra(
                        x,
                        y,
                        Channel(((sb * s) + (lb * keep)) / outA),
                        Channel(((sg * s) + (lg * keep)) / outA),
                        Channel(((sr * s) + (lr * keep)) / outA),
                        Channel(outA * 255.0));
                }
            }

            // Reset the scratch buffers where the object drew.
            for (int y = y0; y <= y1; y++)
            {
                for (int x = x0; x <= x1; x++)
                {
                    shape.SetPixelBgra(x, y, 0, 0, 0, 0);
                }
            }

            if (colour is not null)
            {
                CopyPixels(backdrop!, colour, x0, y0, x1, y1);
            }
        }
    }

    // The bounds of the pixels with any alpha, and the largest alpha.
    private static bool Bounds(PixelBuffer buffer, out int x0, out int y0, out int x1, out int y1, out int maxAlpha)
    {
        x0 = int.MaxValue;
        y0 = int.MaxValue;
        x1 = -1;
        y1 = -1;
        maxAlpha = 0;
        ReadOnlySpan<byte> pixels = buffer.Pixels;
        int width = buffer.Width;
        for (int i = 3; i < pixels.Length; i += 4)
        {
            byte a = pixels[i];
            if (a == 0)
            {
                continue;
            }

            int index = i / 4;
            int x = index % width;
            int y = index / width;
            x0 = Math.Min(x0, x);
            x1 = Math.Max(x1, x);
            y0 = Math.Min(y0, y);
            y1 = Math.Max(y1, y);
            maxAlpha = Math.Max(maxAlpha, a);
        }

        return x1 >= 0;
    }

    // Copies the pixels of the rectangle [x0, x1] x [y0, y1] (inclusive; the
    // whole buffer when given 0, 0, width, height).
    private static void CopyPixels(PixelBuffer from, PixelBuffer to, int x0, int y0, int x1, int y1)
    {
        int xEnd = Math.Min(x1, from.Width - 1);
        int yEnd = Math.Min(y1, from.Height - 1);
        for (int y = y0; y <= yEnd; y++)
        {
            for (int x = x0; x <= xEnd; x++)
            {
                (byte b, byte g, byte r, byte a) = from.GetPixelBgra(x, y);
                to.SetPixelBgra(x, y, b, g, r, a);
            }
        }
    }

    // Mixes a pixel towards (b, g, r, a) by the weight with premultiplied
    // colour, so a backdrop pixel that is still transparent adds no colour.
    private static void LerpPixel(PixelBuffer buffer, int x, int y, ReadOnlySpan<byte> from, byte b, byte g, byte r, byte a, float weight)
    {
        double a0 = from[3] * (1.0 - weight);
        double a1 = a * (double)weight;
        double outA = a0 + a1;
        if (outA <= 0.0)
        {
            buffer.SetPixelBgra(x, y, 0, 0, 0, 0);
            return;
        }

        buffer.SetPixelBgra(
            x,
            y,
            Channel(((from[0] * a0) + (b * a1)) / outA),
            Channel(((from[1] * a0) + (g * a1)) / outA),
            Channel(((from[2] * a0) + (r * a1)) / outA),
            Channel(outA));
    }

    private static byte Lerp(byte from, byte to, float weight) =>
        (byte)Math.Clamp((int)Math.Round(from + ((to - from) * weight)), 0, 255);

    private static byte Channel(double v) => (byte)Math.Clamp((int)Math.Round(v), 0, 255);

    private void PaintNestedOpCore(
        NestedDisplayListOp op, PixelBuffer buffer,
        double pageHeight, Transform outerTransform, ClipRegion? ambientClip)
    {
        // Compose the form XObject's contribution: inner-space → outer-space
        // is op.CtmComposition; outer-space → page-space is outerTransform.
        Transform innerToPage = op.CtmComposition.Multiply(outerTransform);

        // The clip active at the Do (op.Clips, captured in the parent's space)
        // must constrain everything the form paints. Build it in device space
        // with the OUTER transform, fold in any ambient clip inherited from an
        // enclosing form, and pass the result down so each inner op intersects
        // it with its own clips. Without this the form content ignores the
        // page-level clip (W n) and bleeds outside it.
        ClipRegion? parentClip = CombineClips(
            BuildClipRegion(op.Clips, pageHeight, outerTransform), ambientClip);

        PaintDisplayList(op.Inner, buffer, pageHeight, innerToPage, parentClip);
    }

    // Paints an axial or radial shading (the sh operator). The gradient geometry
    // is in page space; each device pixel inside the active clip is mapped back
    // to page space, its parametric position computed, and the interpolated stop
    // colour written. Pixels outside the (optionally extended) domain are left
    // untouched, matching the transparent regions of an unextended shading.
    private void PaintShadeOp(
        ShadeOp op, PixelBuffer buffer,
        double pageHeight, Transform outerTransform, ClipRegion? ambientClip)
    {
        if (op.Stops.Count == 0)
        {
            return;
        }

        ClipRegion? clip = CombineClips(BuildClipRegion(op.Clips, pageHeight, outerTransform), ambientClip);
        if (clip is not null && clip.IsEmpty)
        {
            return;
        }

        float[]? smask = MaskFor(op, buffer, pageHeight, outerTransform);
        int smW = buffer.Width;
        float alpha = (float)Math.Clamp(op.Alpha, 0.0, 1.0);
        if (alpha <= 0f)
        {
            return;
        }

        double scale = _options.Scale;
        Transform inverseOuter;
        try
        {
            inverseOuter = outerTransform.Invert();
        }
        catch (InvalidOperationException)
        {
            // Degenerate composition (collapsed form XObject) — nothing to paint.
            return;
        }

        // Precomputed axial axis terms.
        double axdx = op.X1 - op.X0;
        double axdy = op.Y1 - op.Y0;
        double axisLenSq = (axdx * axdx) + (axdy * axdy);

        // Precomputed radial terms.
        double cdx = op.X1 - op.X0;
        double cdy = op.Y1 - op.Y0;
        double dr = op.R1 - op.R0;
        double aQuad = (cdx * cdx) + (cdy * cdy) - (dr * dr);

        // Radial geometry kept in shading space (a non-conformal CTM): each
        // page point is mapped back before evaluating.
        Transform? toShading = null;
        if (op.ShadingToPage is Transform shadingToPage)
        {
            try
            {
                toShading = shadingToPage.Invert();
            }
            catch (InvalidOperationException)
            {
                return;
            }
        }

        for (int py = 0; py < buffer.Height; py++)
        {
            PdfWorkScope.ThrowIfCancellationRequested();
            List<(double Start, double End)>? allowed = clip?.AllowedIntervals(py + 0.5);
            if (allowed is not null && allowed.Count == 0)
            {
                continue;
            }

            for (int px = 0; px < buffer.Width; px++)
            {
                if (allowed is not null && !InAnyInterval(allowed, px + 0.5))
                {
                    continue;
                }

                // Device pixel centre → outer space → page space.
                double outerX = (px + 0.5) / scale;
                double outerY = pageHeight - ((py + 0.5) / scale);
                PointF page = inverseOuter.TransformPoint(new PointF(outerX, outerY));
                if (toShading is Transform back)
                {
                    page = back.TransformPoint(page);
                }

                double t;
                bool inside = op.IsRadial
                    ? TryRadialParameter(op, page.X, page.Y, cdx, cdy, dr, aQuad, out t)
                    : TryAxialParameter(op, page.X, page.Y, axdx, axdy, axisLenSq, out t);

                if (!inside)
                {
                    continue;
                }

                ColorF color = SampleStops(op.Stops, t);
                if (op.BlendMode == PdfBlendMode.Normal && smask is null && alpha >= 1f)
                {
                    buffer.SetPixelBgra(
                        px, py, ToByte(color.B), ToByte(color.G), ToByte(color.R), 255);
                }
                else
                {
                    WriteBlended(
                        buffer, px, py,
                        ColorF.FromRgb(color.R, color.G, color.B, alpha), op.BlendMode, smask, smW);
                }
            }
        }
    }

    // 3.37.0 (shadings cp44, D-463): paints a Type 1 (function-based) shading.
    // Each covered device pixel is mapped device → page → shading domain; when it
    // falls inside /Domain, its colour is evaluated from the shading's /Function
    // and converted to RGB. Mirrors PaintShadeOp's clip walk and deposit.
    private void PaintFunctionShadeOp(
        FunctionShadeOp op, PixelBuffer buffer,
        double pageHeight, Transform outerTransform, ClipRegion? ambientClip)
    {
        ClipRegion? clip = CombineClips(BuildClipRegion(op.Clips, pageHeight, outerTransform), ambientClip);
        if (clip is not null && clip.IsEmpty)
        {
            return;
        }

        float[]? smask = MaskFor(op, buffer, pageHeight, outerTransform);
        int smW = buffer.Width;
        float alpha = (float)Math.Clamp(op.Alpha, 0.0, 1.0);
        if (alpha <= 0f)
        {
            return;
        }

        double scale = _options.Scale;
        Transform inverseOuter;
        Transform toDomain;
        try
        {
            inverseOuter = outerTransform.Invert();
            toDomain = op.DomainToPage.Invert();
        }
        catch (InvalidOperationException)
        {
            // Degenerate composition or domain matrix — nothing to paint.
            return;
        }

        double minX = Math.Min(op.Domain[0], op.Domain[1]);
        double maxX = Math.Max(op.Domain[0], op.Domain[1]);
        double minY = Math.Min(op.Domain[2], op.Domain[3]);
        double maxY = Math.Max(op.Domain[2], op.Domain[3]);
        double[] input = new double[2];

        for (int py = 0; py < buffer.Height; py++)
        {
            PdfWorkScope.ThrowIfCancellationRequested();
            List<(double Start, double End)>? allowed = clip?.AllowedIntervals(py + 0.5);
            if (allowed is not null && allowed.Count == 0)
            {
                continue;
            }

            for (int px = 0; px < buffer.Width; px++)
            {
                if (allowed is not null && !InAnyInterval(allowed, px + 0.5))
                {
                    continue;
                }

                double outerX = (px + 0.5) / scale;
                double outerY = pageHeight - ((py + 0.5) / scale);
                PointF page = inverseOuter.TransformPoint(new PointF(outerX, outerY));
                PointF d = toDomain.TransformPoint(page);
                if (d.X < minX || d.X > maxX || d.Y < minY || d.Y > maxY)
                {
                    continue;
                }

                input[0] = d.X;
                input[1] = d.Y;
                ColorF color = FunctionColor(op, op.Function.Evaluate(input));
                if (op.BlendMode == PdfBlendMode.Normal && smask is null && alpha >= 1f)
                {
                    buffer.SetPixelBgra(px, py, ToByte(color.B), ToByte(color.G), ToByte(color.R), 255);
                }
                else
                {
                    WriteBlended(
                        buffer, px, py,
                        ColorF.FromRgb(color.R, color.G, color.B, alpha), op.BlendMode, smask, smW);
                }
            }
        }
    }

    // Converts a function-based shading's colour components to RGB: through the
    // resolved colour space when present, else by component count (1 gray,
    // 4 CMYK, otherwise the first three as RGB).
    private static ColorF FunctionColor(FunctionShadeOp op, double[] components)
    {
        // #61: a DeviceCMYK/ICC-CMYK function shading converts through its ICC
        // converter (own profile or the document output intent) when present.
        if (op.CmykConverter is not null)
        {
            double[] converted = op.CmykConverter.ToRgb(components);
            return ColorF.FromRgb(
                (float)(converted.Length > 0 ? converted[0] : 0.0),
                (float)(converted.Length > 1 ? converted[1] : 0.0),
                (float)(converted.Length > 2 ? converted[2] : 0.0));
        }

        if (op.ColorSpace is not null)
        {
            double[] rgb = op.ColorSpace.ToRgb(components);
            return ColorF.FromRgb(
                (float)(rgb.Length > 0 ? rgb[0] : 0.0),
                (float)(rgb.Length > 1 ? rgb[1] : 0.0),
                (float)(rgb.Length > 2 ? rgb[2] : 0.0));
        }

        if (op.ComponentCount == 1 && components.Length >= 1)
        {
            float g = (float)components[0];
            return ColorF.FromRgb(g, g, g);
        }

        if (op.ComponentCount == 4 && components.Length >= 4)
        {
            return ColorF.FromCmyk(
                (float)components[0], (float)components[1], (float)components[2], (float)components[3]).ToRgb();
        }

        return ColorF.FromRgb(
            (float)(components.Length > 0 ? components[0] : 0.0),
            (float)(components.Length > 1 ? components[1] : 0.0),
            (float)(components.Length > 2 ? components[2] : 0.0));
    }

    // 3.37.0 (shadings cp45, D-464): paints a Gouraud triangle mesh shading. Each
    // triangle's page-space vertices map to device space and its interior is filled
    // by barycentric interpolation of the vertex colours, within the active clip.
    private void PaintMeshShadeOp(
        MeshShadeOp op, PixelBuffer buffer,
        double pageHeight, Transform outerTransform, ClipRegion? ambientClip)
    {
        if (op.Triangles.Count == 0)
        {
            return;
        }

        ClipRegion? clip = CombineClips(BuildClipRegion(op.Clips, pageHeight, outerTransform), ambientClip);
        if (clip is not null && clip.IsEmpty)
        {
            return;
        }

        float[]? smask = MaskFor(op, buffer, pageHeight, outerTransform);
        int smW = buffer.Width;
        float alpha = (float)Math.Clamp(op.Alpha, 0.0, 1.0);
        if (alpha <= 0f)
        {
            return;
        }

        double scale = _options.Scale;
        foreach (MeshShadeOp.MeshTriangle tri in op.Triangles)
        {
            PaintMeshTriangle(tri, buffer, pageHeight, outerTransform, scale, clip, smask, smW, alpha, op.BlendMode);
        }
    }

    private void PaintMeshTriangle(
        MeshShadeOp.MeshTriangle tri, PixelBuffer buffer, double pageHeight, Transform outerTransform,
        double scale, ClipRegion? clip, float[]? smask, int smW, float alpha, PdfBlendMode mode)
    {
        (double x0, double y0) = MeshToDevice(tri.A, outerTransform, pageHeight, scale);
        (double x1, double y1) = MeshToDevice(tri.B, outerTransform, pageHeight, scale);
        (double x2, double y2) = MeshToDevice(tri.C, outerTransform, pageHeight, scale);
        double den = ((y1 - y2) * (x0 - x2)) + ((x2 - x1) * (y0 - y2));
        if (Math.Abs(den) < 1e-9)
        {
            return;
        }

        int minPy = Math.Max(0, (int)Math.Floor(Math.Min(y0, Math.Min(y1, y2))));
        int maxPy = Math.Min(buffer.Height - 1, (int)Math.Ceiling(Math.Max(y0, Math.Max(y1, y2))));
        int minPx = Math.Max(0, (int)Math.Floor(Math.Min(x0, Math.Min(x1, x2))));
        int maxPx = Math.Min(buffer.Width - 1, (int)Math.Ceiling(Math.Max(x0, Math.Max(x1, x2))));
        ColorF cA = tri.A.Color;
        ColorF cB = tri.B.Color;
        ColorF cC = tri.C.Color;
        for (int py = minPy; py <= maxPy; py++)
        {
            PdfWorkScope.ThrowIfCancellationRequested();
            List<(double Start, double End)>? allowed = clip?.AllowedIntervals(py + 0.5);
            if (allowed is not null && allowed.Count == 0)
            {
                continue;
            }

            double fy = py + 0.5;
            for (int px = minPx; px <= maxPx; px++)
            {
                if (allowed is not null && !InAnyInterval(allowed, px + 0.5))
                {
                    continue;
                }

                double fx = px + 0.5;
                double a = (((y1 - y2) * (fx - x2)) + ((x2 - x1) * (fy - y2))) / den;
                double b = (((y2 - y0) * (fx - x2)) + ((x0 - x2) * (fy - y2))) / den;
                double c = 1.0 - a - b;
                if (a < -0.001 || b < -0.001 || c < -0.001)
                {
                    continue;
                }

                float r = (float)((a * cA.R) + (b * cB.R) + (c * cC.R));
                float g = (float)((a * cA.G) + (b * cB.G) + (c * cC.G));
                float bl = (float)((a * cA.B) + (b * cB.B) + (c * cC.B));
                if (mode == PdfBlendMode.Normal && smask is null && alpha >= 1f)
                {
                    buffer.SetPixelBgra(px, py, ToByte(bl), ToByte(g), ToByte(r), 255);
                }
                else
                {
                    WriteBlended(buffer, px, py, ColorF.FromRgb(r, g, bl, alpha), mode, smask, smW);
                }
            }
        }
    }

    private static (double X, double Y) MeshToDevice(
        MeshShadeOp.Vertex v, Transform outerTransform, double pageHeight, double scale)
    {
        PointF outer = outerTransform.TransformPoint(new PointF(v.X, v.Y));
        return (outer.X * scale, (pageHeight - outer.Y) * scale);
    }

    private static bool TryAxialParameter(
        ShadeOp op, double gx, double gy,
        double axdx, double axdy, double axisLenSq, out double t)
    {
        if (axisLenSq < 1e-12)
        {
            t = 0.0;
            return true;
        }

        double s = (((gx - op.X0) * axdx) + ((gy - op.Y0) * axdy)) / axisLenSq;
        return ClampToDomain(op, s, out t);
    }

    private static bool TryRadialParameter(
        ShadeOp op, double gx, double gy,
        double cdx, double cdy, double dr, double aQuad, out double t)
    {
        double px = gx - op.X0;
        double py = gy - op.Y0;
        double bQuad = (px * cdx) + (py * cdy) + (op.R0 * dr);
        double cQuad = (px * px) + (py * py) - (op.R0 * op.R0);

        // Solve aQuad*s^2 - 2*bQuad*s + cQuad = 0 for the largest s whose circle
        // has non-negative radius and lies within the (extended) domain.
        if (Math.Abs(aQuad) < 1e-9)
        {
            if (Math.Abs(bQuad) < 1e-12)
            {
                t = 0.0;
                return false;
            }

            double sLin = cQuad / (2.0 * bQuad);
            return AcceptRadialRoot(op, sLin, dr, out t);
        }

        double disc = (bQuad * bQuad) - (aQuad * cQuad);
        if (disc < 0.0)
        {
            t = 0.0;
            return false;
        }

        double sq = Math.Sqrt(disc);
        double sHi = (bQuad + sq) / aQuad;
        double sLo = (bQuad - sq) / aQuad;
        if (sLo > sHi)
        {
            (sHi, sLo) = (sLo, sHi);
        }

        if (AcceptRadialRoot(op, sHi, dr, out t))
        {
            return true;
        }

        return AcceptRadialRoot(op, sLo, dr, out t);
    }

    private static bool AcceptRadialRoot(ShadeOp op, double s, double dr, out double t)
    {
        // The interpolated circle radius must be non-negative.
        if (op.R0 + (s * dr) < 0.0)
        {
            t = 0.0;
            return false;
        }

        return ClampToDomain(op, s, out t);
    }

    private static bool ClampToDomain(ShadeOp op, double s, out double t)
    {
        if (s < 0.0)
        {
            if (!op.ExtendStart)
            {
                t = 0.0;
                return false;
            }

            t = 0.0;
            return true;
        }

        if (s > 1.0)
        {
            if (!op.ExtendEnd)
            {
                t = 0.0;
                return false;
            }

            t = 1.0;
            return true;
        }

        t = s;
        return true;
    }

    private static ColorF SampleStops(IReadOnlyList<GradientStop> stops, double t)
    {
        int n = stops.Count;
        if (n == 1)
        {
            return stops[0].Color;
        }

        // Stops are emitted at evenly spaced offsets i/(n-1), so the bracketing
        // pair is a direct index — no search needed.
        double pos = t * (n - 1);
        if (pos <= 0.0)
        {
            return stops[0].Color;
        }

        if (pos >= n - 1)
        {
            return stops[n - 1].Color;
        }

        int i0 = (int)pos;
        double frac = pos - i0;
        ColorF c0 = stops[i0].Color;
        ColorF c1 = stops[i0 + 1].Color;
        return ColorF.FromRgb(
            (float)(c0.R + ((c1.R - c0.R) * frac)),
            (float)(c0.G + ((c1.G - c0.G) * frac)),
            (float)(c0.B + ((c1.B - c0.B) * frac)));
    }

    private static byte ToByte(float component)
    {
        int v = (int)Math.Round(component * 255.0f);
        if (v < 0)
        {
            v = 0;
        }
        else if (v > 255)
        {
            v = 255;
        }

        return (byte)v;
    }

    // Composites a source colour into one pixel, applying a separable blend mode
    // against the current backdrop before the source-over (PDF §11.3.5). Used by
    // the direct-write paths (images, shadings); the scanline filler has its own
    // equivalent for fills/strokes/glyphs.
    private static void WriteBlended(
        PixelBuffer buffer, int x, int y, ColorF src, PdfBlendMode mode, float[]? smask, int smW)
    {
        ColorF s = src.ToRgb();
        float alpha = s.Alpha;
        if (smask is not null)
        {
            float cov = smask[(y * smW) + x];
            if (cov <= 0f)
            {
                return;
            }

            alpha *= cov;
        }

        if (mode == PdfBlendMode.Normal)
        {
            buffer.BlendPixel(x, y, ColorF.FromRgb(s.R, s.G, s.B, alpha), gammaCorrect: false);
            return;
        }

        (byte db, byte dg, byte dr, byte da) = buffer.GetPixelBgra(x, y);
        double ab = da / 255.0;
        (double br, double bg, double bb) = BlendModes.BlendRgb(mode, (dr / 255.0, dg / 255.0, db / 255.0), (s.R, s.G, s.B));
        double crR = ((1.0 - ab) * s.R) + (ab * br);
        double crG = ((1.0 - ab) * s.G) + (ab * bg);
        double crB = ((1.0 - ab) * s.B) + (ab * bb);
        buffer.BlendPixel(
            x, y, ColorF.FromRgb((float)crR, (float)crG, (float)crB, alpha), gammaCorrect: false);
    }

    // Returns the device-space coverage (0..1 per pixel) for a soft mask,
    // rendering its group once and caching by mask identity.
    private float[] GetSoftMask(
        RasterSoftMaskInfo mask, PixelBuffer buffer, double pageHeight, Transform outerTransform)
    {
        if (_softMaskCache.TryGetValue(mask, out float[]? cached))
        {
            return cached;
        }

        float[] coverage = RenderSoftMask(mask, buffer, pageHeight, outerTransform);
        _softMaskCache[mask] = coverage;
        return coverage;
    }

    // Renders the masking group to its own buffer and derives per-pixel coverage:
    // luminosity of the result over the backdrop, or the group's own alpha.
    private float[] RenderSoftMask(
        RasterSoftMaskInfo mask, PixelBuffer buffer, double pageHeight, Transform outerTransform)
    {
        int w = buffer.Width;
        int h = buffer.Height;
        PdfWorkScope.ChargeMemory((long)w * h * 4);
        PixelBuffer maskBuffer = new PixelBuffer(w, h);

        if (mask.IsLuminosity)
        {
            // Luminosity masks composite over an opaque backdrop (/BC, default
            // black); unpainted areas therefore read as the backdrop luminosity.
            float bd = (float)mask.Backdrop;
            maskBuffer.Clear(ColorF.FromRgb(bd, bd, bd, 1f));
        }

        Transform groupToPage = mask.Composition.Multiply(outerTransform);
        float[]? outerMask = _ambientMask;
        _ambientMask = null; // the mask group itself is not masked
        try
        {
            PaintDisplayList(mask.Group, maskBuffer, pageHeight, groupToPage);
        }
        finally
        {
            _ambientMask = outerMask;
        }

        float[] coverage = new float[w * h];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                (byte b, byte g, byte r, byte a) = maskBuffer.GetPixelBgra(x, y);
                coverage[(y * w) + x] = mask.IsLuminosity
                    ? (((0.299f * r) + (0.587f * g) + (0.114f * b)) / 255f)
                    : (a / 255f);
            }
        }

        return coverage;
    }

    // ── Clip helpers ──────────────────────────────────────────────────────

    /// <summary>
    /// Builds a device-space <see cref="ClipRegion"/> from an op's clip paths,
    /// or returns null when the op is unclipped. Each clip path is transformed
    /// through the same user-space-to-device pipeline as the op's own geometry,
    /// so the clip and the painted content share one coordinate frame.
    /// </summary>
    private ClipRegion? BuildClipRegion(
        IReadOnlyList<ClipPath> clips, double pageHeight, Transform outerTransform)
    {
        if (clips.Count == 0)
        {
            return null;
        }

        List<List<List<PointF>>> deviceClips = new List<List<List<PointF>>>(clips.Count);
        List<FillRule> rules = new List<FillRule>(clips.Count);
        PathFlattener flattener = new PathFlattener(_options.FlatnessTolerance);

        foreach (ClipPath clip in clips)
        {
            GraphicsPath device = UserSpacePathToDevice(clip.Path, pageHeight, outerTransform);
            List<List<PointF>> flattened = flattener.Flatten(device);

            if (clip.Stroke is StrokeStyle stroke)
            {
                // A stroke-outline clip (pattern-painted stroke): the region is
                // the stroke's painted area, expanded exactly as a stroke op is
                // (device width, at least one pixel).
                StrokeStyle deviceStyle = new StrokeStyle
                {
                    Width = Math.Max(1.0, stroke.Width * _options.Scale),
                    Cap = stroke.Cap,
                    Join = stroke.Join,
                    MiterLimit = stroke.MiterLimit,
                    DashPattern = ScaleDash(stroke.DashPattern, 1.0),
                    DashOffset = stroke.DashOffset * _options.Scale,
                    Color = stroke.Color,
                };
                flattened = _stroke.Expand(flattened, deviceStyle);
            }

            deviceClips.Add(flattened);
            rules.Add(clip.Rule);
        }

        return ClipRegion.Build(deviceClips, rules);
    }

    // ── Geometry helpers ──────────────────────────────────────────────────

    /// <summary>
    /// Transforms a path from user space (Y up, bottom-left origin) to device
    /// pixel space (Y down, top-left origin), applying scale and Y-flip.
    /// </summary>
    /// <remarks>
    /// The display list's path coordinates are in PDF user space, with CTM
    /// already applied by <see cref="DisplayListBuilder"/>. This method only
    /// applies the device transform: scale by DPI and flip Y around the page
    /// height. When painting nested form XObjects, the form's CTM contribution
    /// is composed via <paramref name="outerTransform"/> before the device
    /// flip.
    /// </remarks>
    private GraphicsPath UserSpacePathToDevice(
        GraphicsPath source, double pageHeight, Transform outerTransform)
    {
        GraphicsPath result = new GraphicsPath();
        double scale = _options.Scale;

        foreach (PathSegment seg in source.Segments)
        {
            switch (seg.Kind)
            {
                case PathSegmentKind.MoveTo:
                    PointF mp = ToDevice(seg.P0, outerTransform, scale, pageHeight);
                    result.MoveTo(mp.X, mp.Y);
                    break;
                case PathSegmentKind.LineTo:
                    PointF lp = ToDevice(seg.P0, outerTransform, scale, pageHeight);
                    result.LineTo(lp.X, lp.Y);
                    break;
                case PathSegmentKind.CubicBezierTo:
                    result.CubicBezierTo(
                        ToDevice(seg.P0, outerTransform, scale, pageHeight),
                        ToDevice(seg.P1, outerTransform, scale, pageHeight),
                        ToDevice(seg.P2, outerTransform, scale, pageHeight));
                    break;
                case PathSegmentKind.ClosePath:
                    result.ClosePath();
                    break;
            }
        }

        return result;
    }

    private static PointF ToDevice(PointF p, Transform outerTransform, double scale, double pageHeight)
    {
        // Apply the outer transform (identity for top-level page; the form
        // XObject composition for nested calls), then PDF→device:
        //   device_x = user_x * scale
        //   device_y = (pageH - user_y) * scale
        PointF outer = outerTransform.TransformPoint(p);
        return new PointF(outer.X * scale, (pageHeight - outer.Y) * scale);
    }

    private static void CompositeImage(
        ImageFrame frame, PixelBuffer buffer,
        double x, double y, double w, double h,
        ClipRegion? clip, double alpha = 1.0, PdfBlendMode mode = PdfBlendMode.Normal,
        float[]? smask = null, int smW = 0)
    {
        int dstX0 = Math.Max(0, (int)Math.Round(x));
        int dstY0 = Math.Max(0, (int)Math.Round(y));
        int dstX1 = Math.Min(buffer.Width - 1, (int)Math.Round(x + w));
        int dstY1 = Math.Min(buffer.Height - 1, (int)Math.Round(y + h));

        // Source pixels per device pixel; an image drawn at least four times
        // larger keeps its pixels sharp (nearest), as Poppler does.
        double footX = frame.Width / w;
        double footY = frame.Height / h;
        bool smooth = footX > 0.25 && footY > 0.25;

        for (int py = dstY0; py <= dstY1; py++)
        {
            PdfWorkScope.ThrowIfCancellationRequested();
            // Allowed x-intervals from the clip region for this row (null = all).
            List<(double Start, double End)>? allowed =
                clip?.AllowedIntervals(py + 0.5);

            if (allowed is not null && allowed.Count == 0)
            {
                continue;
            }

            for (int px = dstX0; px <= dstX1; px++)
            {
                if (allowed is not null && !InAnyInterval(allowed, px + 0.5))
                {
                    continue;
                }

                byte sb, sg, sr, sa;
                if (smooth)
                {
                    // 3.35.0 (item 55): sampled at the device pixel's centre,
                    // averaged when the image is drawn smaller than its
                    // pixels and interpolated when it is drawn up to four
                    // times larger.
                    (sb, sg, sr, sa) = SampleSmooth(
                        frame, (px + 0.5 - x) / w * frame.Width, (py + 0.5 - y) / h * frame.Height, footX, footY);
                }
                else
                {
                    double srcFracX = (px - x) / w;
                    double srcFracY = (py - y) / h;
                    int srcX = (int)(srcFracX * frame.Width);
                    int srcY = (int)(srcFracY * frame.Height);
                    srcX = Math.Max(0, Math.Min(frame.Width - 1, srcX));
                    srcY = Math.Max(0, Math.Min(frame.Height - 1, srcY));
                    (sb, sg, sr, sa) = frame.Pixels.GetPixelBgra(srcX, srcY);
                }

                // Fold the constant ExtGState alpha (/ca) into the per-pixel alpha.
                int effA = alpha >= 1.0 ? sa : (int)((sa * alpha) + 0.5);
                if (effA <= 0)
                {
                    continue;
                }

                if (mode != PdfBlendMode.Normal || smask is not null)
                {
                    WriteBlended(
                        buffer, px, py, ColorF.FromRgb8(sr, sg, sb, (byte)effA), mode, smask, smW);
                }
                else if (effA >= 255)
                {
                    buffer.SetPixelBgra(px, py, sb, sg, sr, 255);
                }
                else
                {
                    buffer.BlendPixel(px, py, ColorF.FromRgb8(sr, sg, sb, (byte)effA), gammaCorrect: false);
                }
            }
        }
    }

    // A source sample at (sx, sy) in source pixels (pixel i covers [i, i+1)),
    // for a device pixel covering footX by footY source pixels: the
    // alpha-weighted mean of the pixels under it when it covers more than
    // one along an axis, otherwise bilinear interpolation between the
    // neighbouring pixel centres, with colour weighted by alpha so that
    // transparent pixels add no colour.
    private static (byte B, byte G, byte R, byte A) SampleSmooth(ImageFrame frame, double sx, double sy, double footX, double footY)
    {
        if (footX > 1 || footY > 1)
        {
            double hx = Math.Max(1, footX) / 2;
            double hy = Math.Max(1, footY) / 2;
            int x0 = Math.Clamp((int)Math.Floor(sx - hx + 0.5), 0, frame.Width - 1);
            int x1 = Math.Clamp((int)Math.Floor(sx + hx + 0.5), x0 + 1, frame.Width);
            int y0 = Math.Clamp((int)Math.Floor(sy - hy + 0.5), 0, frame.Height - 1);
            int y1 = Math.Clamp((int)Math.Floor(sy + hy + 0.5), y0 + 1, frame.Height);
            long sumB = 0, sumG = 0, sumR = 0, sumA = 0;
            for (int yy = y0; yy < y1; yy++)
            {
                for (int xx = x0; xx < x1; xx++)
                {
                    (byte b, byte g, byte r, byte a) = frame.Pixels.GetPixelBgra(xx, yy);
                    sumB += b * a;
                    sumG += g * a;
                    sumR += r * a;
                    sumA += a;
                }
            }

            long count = (long)(x1 - x0) * (y1 - y0);
            if (sumA == 0)
            {
                return (0, 0, 0, 0);
            }

            return (
                (byte)((sumB + (sumA / 2)) / sumA),
                (byte)((sumG + (sumA / 2)) / sumA),
                (byte)((sumR + (sumA / 2)) / sumA),
                (byte)((sumA + (count / 2)) / count));
        }

        double fx = Math.Clamp(sx - 0.5, 0, frame.Width - 1);
        double fy = Math.Clamp(sy - 0.5, 0, frame.Height - 1);
        int ix = Math.Min((int)fx, frame.Width - 1);
        int iy = Math.Min((int)fy, frame.Height - 1);
        int jx = Math.Min(ix + 1, frame.Width - 1);
        int jy = Math.Min(iy + 1, frame.Height - 1);
        double tx = fx - ix;
        double ty = fy - iy;
        double wB = 0, wG = 0, wR = 0, wA = 0;
        AddCorner(frame, ix, iy, (1 - tx) * (1 - ty), ref wB, ref wG, ref wR, ref wA);
        AddCorner(frame, jx, iy, tx * (1 - ty), ref wB, ref wG, ref wR, ref wA);
        AddCorner(frame, ix, jy, (1 - tx) * ty, ref wB, ref wG, ref wR, ref wA);
        AddCorner(frame, jx, jy, tx * ty, ref wB, ref wG, ref wR, ref wA);
        if (wA <= 0)
        {
            return (0, 0, 0, 0);
        }

        return (
            (byte)Math.Clamp(Math.Round(wB / wA), 0, 255),
            (byte)Math.Clamp(Math.Round(wG / wA), 0, 255),
            (byte)Math.Clamp(Math.Round(wR / wA), 0, 255),
            (byte)Math.Clamp(Math.Round(wA), 0, 255));
    }

    private static void AddCorner(ImageFrame frame, int x, int y, double weight, ref double b, ref double g, ref double r, ref double a)
    {
        (byte pb, byte pg, byte pr, byte pa) = frame.Pixels.GetPixelBgra(x, y);
        double w = weight * pa;
        b += pb * w;
        g += pg * w;
        r += pr * w;
        a += w;
    }

    // Draws an image through a general matrix (3.34.0, #50): each device
    // pixel centre inside the image's parallelogram is mapped back into the
    // unit square and sampled nearest-neighbour, as CompositeImage does.
    // Image row 0 is the top of the unit square (v = 1).
    private static void CompositeImageAffine(
        ImageFrame frame, PixelBuffer buffer, Transform imageToPage, double pageHeight, double scale,
        ClipRegion? clip, double alpha, PdfBlendMode mode, float[]? smask, int smW)
    {
        double a = imageToPage.A, b = imageToPage.B, c = imageToPage.C, d = imageToPage.D;
        double det = (a * d) - (b * c);
        if (Math.Abs(det) < 1e-12 || frame.Width <= 0 || frame.Height <= 0)
        {
            return;
        }

        // Device-space bounds of the unit square.
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        foreach ((double u, double v) in new[] { (0.0, 0.0), (1.0, 0.0), (0.0, 1.0), (1.0, 1.0) })
        {
            double dx = ((a * u) + (c * v) + imageToPage.E) * scale;
            double dy = (pageHeight - ((b * u) + (d * v) + imageToPage.F)) * scale;
            minX = Math.Min(minX, dx);
            maxX = Math.Max(maxX, dx);
            minY = Math.Min(minY, dy);
            maxY = Math.Max(maxY, dy);
        }

        int dstX0 = Math.Max(0, (int)Math.Floor(minX));
        int dstY0 = Math.Max(0, (int)Math.Floor(minY));
        int dstX1 = Math.Min(buffer.Width - 1, (int)Math.Ceiling(maxX));
        int dstY1 = Math.Min(buffer.Height - 1, (int)Math.Ceiling(maxY));
        if (dstX0 > dstX1 || dstY0 > dstY1)
        {
            return;
        }

        // Inverse of [a c; b d].
        double ia = d / det, ib = -b / det, ic = -c / det, id = a / det;

        // Source pixels per device pixel along the image's own axes.
        double footX = frame.Width / (Math.Sqrt((a * a) + (b * b)) * scale);
        double footY = frame.Height / (Math.Sqrt((c * c) + (d * d)) * scale);
        bool smooth = footX > 0.25 && footY > 0.25;
        for (int py = dstY0; py <= dstY1; py++)
        {
            PdfWorkScope.ThrowIfCancellationRequested();
            List<(double Start, double End)>? allowed = clip?.AllowedIntervals(py + 0.5);
            if (allowed is not null && allowed.Count == 0)
            {
                continue;
            }

            double pageY = pageHeight - ((py + 0.5) / scale) - imageToPage.F;
            for (int px = dstX0; px <= dstX1; px++)
            {
                if (allowed is not null && !InAnyInterval(allowed, px + 0.5))
                {
                    continue;
                }

                double pageX = ((px + 0.5) / scale) - imageToPage.E;
                double u = (ia * pageX) + (ic * pageY);
                double v = (ib * pageX) + (id * pageY);
                if (u < 0 || u >= 1 || v <= 0 || v > 1)
                {
                    continue;
                }

                byte sb, sg, sr, sa;
                if (smooth)
                {
                    // 3.35.0 (item 55): averaged or interpolated, as in CompositeImage.
                    (sb, sg, sr, sa) = SampleSmooth(frame, u * frame.Width, (1 - v) * frame.Height, footX, footY);
                }
                else
                {
                    int srcX = Math.Min(frame.Width - 1, (int)(u * frame.Width));
                    int srcY = Math.Min(frame.Height - 1, (int)((1 - v) * frame.Height));
                    (sb, sg, sr, sa) = frame.Pixels.GetPixelBgra(srcX, srcY);
                }
                int effA = alpha >= 1.0 ? sa : (int)((sa * alpha) + 0.5);
                if (effA <= 0)
                {
                    continue;
                }

                if (mode != PdfBlendMode.Normal || smask is not null)
                {
                    WriteBlended(buffer, px, py, ColorF.FromRgb8(sr, sg, sb, (byte)effA), mode, smask, smW);
                }
                else if (effA >= 255)
                {
                    buffer.SetPixelBgra(px, py, sb, sg, sr, 255);
                }
                else
                {
                    buffer.BlendPixel(px, py, ColorF.FromRgb8(sr, sg, sb, (byte)effA), gammaCorrect: false);
                }
            }
        }
    }

    private static bool InAnyInterval(List<(double Start, double End)> intervals, double x)
    {
        foreach ((double Start, double End) interval in intervals)
        {
            if (x >= interval.Start && x < interval.End)
            {
                return true;
            }
        }

        return false;
    }
}
