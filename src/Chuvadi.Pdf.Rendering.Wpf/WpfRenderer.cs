// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: Phase 2.1 — WPF rendering adapter
// 3.37.0 (D-491): the WPF sink no longer silently drops content. Axial/radial
// shadings draw with native WPF gradient brushes and mesh shadings (types 4-7)
// draw as flat-filled triangles (the same page-space tessellation the SVG
// renderer uses). Every image the shared raster decoder can decode is drawn
// (via ImageDecoding, the same bridge the SVG image fix uses). Anything still
// undrawable — a function-based shading already reported by the display-list
// builder, a Type 3 glyph use or a tiling pattern — is reported through the
// OnWarning channel instead of a silent `default: break`.

using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Rendering.DisplayList;
using PathSegment = Chuvadi.Pdf.Rendering.DisplayList.PathSegment;
using FillRule = Chuvadi.Pdf.Rendering.DisplayList.FillRule;

namespace Chuvadi.Pdf.Rendering.Wpf;

/// <summary>
/// Renders a <see cref="PageDisplayList"/> into a WPF <see cref="DrawingVisual"/>.
/// </summary>
/// <remarks>
/// <para>
/// Translates each <see cref="RenderOp"/> into WPF drawing primitives via
/// <see cref="DrawingContext"/>. <see cref="PathOp"/> becomes a
/// <see cref="StreamGeometry"/> drawn with <see cref="DrawingContext.DrawGeometry"/>;
/// <see cref="TextOp"/> becomes a <see cref="FormattedText"/> drawn with
/// <see cref="DrawingContext.DrawText"/>; <see cref="ImageOp"/> becomes a
/// <see cref="BitmapSource"/> drawn with <see cref="DrawingContext"/>;
/// <see cref="ShadingOp"/> becomes a gradient brush (axial/radial) or flat-filled
/// mesh triangles (3.37.0, D-491).
/// </para>
/// <para>
/// Coordinate handling: the renderer applies an outer
/// <c>(1, 0, 0, -1, -x0, y0 + height)</c> transform, where <c>x0</c>, <c>y0</c>,
/// <c>height</c> are the shown page box's corner and height, so PDF
/// coordinates flow through directly and the box's lower-left corner lands at
/// the visual's bottom-left. Text runs receive a local counter-flip so glyphs
/// read upright. Since 3.32.0 the shown box is the CropBox by default (see
/// <see cref="DisplayBox"/>), the visual is clipped to it, and a box that does
/// not start at 0,0 is drawn where it is (backlog 38).
/// </para>
/// </remarks>
public sealed class WpfRenderer
{
    // Half the side of the page-space square a shading fills; the active clip
    // (the shown box plus any open clip groups) bounds it, as `sh` fills the
    // current clip. Matches the SVG renderer's nested-shading reach.
    private const double ShadingReach = 20000;

    /// <summary>
    /// Gets or initialises which page box is shown (3.32.0, P2): the CropBox
    /// intersected with the MediaBox by default, or the whole MediaBox as
    /// before 3.32.0. The visual is clipped to the box, which spans
    /// 0..width by 0..height.
    /// </summary>
    public PdfDisplayBox DisplayBox { get; init; }

    // D-495: WPF fidelity gaps are reported once (not silently ignored). WPF's
    // DrawingContext has no PDF blend-mode or per-operator soft-mask compositing,
    // and a function-based (and other inexpressible) shading is not drawn; each is
    // surfaced through the warning channel so the gap is visible, per D-491.
    private bool _warnedBlend;
    private bool _warnedSoftMask;
    private bool _warnedShading;

    private void ReportWpf(string reason) =>
        Chuvadi.Pdf.Primitives.PdfWorkScope.ReportWarning(new Chuvadi.Pdf.Primitives.PdfWarning(
            Chuvadi.Pdf.Primitives.PdfWarningKind.ContentOperatorSkipped, null, "WPF renderer", reason));

    /// <summary>Renders a page to a <see cref="DrawingVisual"/>.</summary>
    public DrawingVisual RenderPage(PdfDocument document, int pageIndex)
    {
        ArgumentNullException.ThrowIfNull(document);

        // Enter a work scope so the renderer's own OnWarning reports (an image
        // or op it cannot draw) reach the document's warning channel, as the
        // SVG renderer does. The display-list builder reports its own warnings
        // (e.g. an inexpressible shading) through the same channel.
        using Chuvadi.Pdf.Primitives.PdfWorkScope scope = Chuvadi.Pdf.Primitives.PdfWorkScope.Enter(
            document.Objects.Limits, onWarning: document.Objects.OnWarning);
        PageDisplayList list = DisplayListBuilder.Build(document, pageIndex);
        return Render(list);
    }

    // The shown page box as (x, y, width, height): the CropBox (already
    // intersected with the MediaBox) unless DisplayBox is MediaBox; a list
    // with no boxes uses MediaWidth and MediaHeight at the origin.
    private (double X, double Y, double W, double H) DisplayRect(PageDisplayList list)
    {
        PdfRectangle box = DisplayBox == PdfDisplayBox.MediaBox ? list.MediaBox : list.CropBox;
        if (!(box.Width > 0) || !(box.Height > 0))
        {
            box = list.MediaBox;
        }

        if (!(box.Width > 0) || !(box.Height > 0))
        {
            return (0, 0, list.MediaWidth, list.MediaHeight);
        }

        return (Math.Min(box.X1, box.X2), Math.Min(box.Y1, box.Y2), box.Width, box.Height);
    }

    /// <summary>Renders a pre-built display list to a <see cref="DrawingVisual"/>.</summary>
    public DrawingVisual Render(PageDisplayList list)
    {
        ArgumentNullException.ThrowIfNull(list);
        DrawingVisual visual = new();
        using DrawingContext dc = visual.RenderOpen();

        // Clip to the shown box, then flip so its lower-left corner is the
        // bottom-left of the visual (3.32.0: P2 and backlog 38; before, the
        // flip ignored the box's corner and the whole MediaBox was shown).
        (double boxX, double boxY, double boxW, double boxH) = DisplayRect(list);
        dc.PushClip(new RectangleGeometry(new System.Windows.Rect(0, 0, boxW, boxH)));
        MatrixTransform pageFlip = new(new Matrix(1, 0, 0, -1, -boxX, boxY + boxH));
        dc.PushTransform(pageFlip);

        // The clip and the page flip are the two base pushes; ops never pop
        // them. 3.34.0 (#40, Q10, D-231): each scope (a q/Q group or an
        // opacity group) counts the clips pushed inside it, and closing the
        // scope pops them with it, as the SVG renderer does. Before, ClipOp
        // was ignored, so content drew outside its clip.
        const int BaseDepth = 2;
        int currentDepth = BaseDepth;
        Stack<int> clipsPerScope = new();
        clipsPerScope.Push(0);

        foreach (RenderOp op in list)
        {
            // D-495: report the per-operator fidelity gaps once rather than
            // ignoring them silently. The content is still drawn (without the
            // blend mode / soft mask), so these are fidelity gaps, not dropped
            // content — but the viewer should know they were not honoured.
            if (op.SoftMask is not null && !_warnedSoftMask)
            {
                _warnedSoftMask = true;
                ReportWpf("a per-operator soft mask (ExtGState /SMask) is not applied in the WPF renderer; the content is drawn without it.");
            }

            if (op.BlendMode != PdfBlendMode.Normal && !_warnedBlend)
            {
                _warnedBlend = true;
                ReportWpf("a blend mode is not applied in the WPF renderer; the content is drawn with Normal blending.");
            }

            switch (op)
            {
                case PathOp p: DrawPath(dc, p); break;
                case TextOp t: DrawText(dc, t); break;
                case ImageOp i: DrawImage(dc, i); break;
                case ShadingOp s:
                    if (!s.IsExpressible && (s.MeshTriangles is null || s.MeshTriangles.Count == 0) && !_warnedShading)
                    {
                        _warnedShading = true;
                        ReportWpf("a function-based (or otherwise inexpressible) shading is not drawn in the WPF renderer.");
                    }

                    DrawShading(dc, s);
                    break;
                case TransformOp xf:
                    if (xf.Push)
                    {
                        dc.PushTransform(Transform.Identity);
                        currentDepth++;
                        clipsPerScope.Push(0);
                    }
                    else
                    {
                        CloseScope(dc, clipsPerScope, ref currentDepth, BaseDepth);
                    }

                    break;
                case OpacityOp op2:
                    if (op2.Push)
                    {
                        dc.PushOpacity(op2.Alpha);
                        currentDepth++;
                        clipsPerScope.Push(0);
                    }
                    else
                    {
                        CloseScope(dc, clipsPerScope, ref currentDepth, BaseDepth);
                    }

                    break;
                case ClipOp c:
                    if (ClipGeometry(c) is Geometry clip)
                    {
                        dc.PushClip(clip);
                        currentDepth++;
                        clipsPerScope.Push(clipsPerScope.Pop() + 1);
                    }

                    break;
                case BlendModeOp:
                    // WPF's DrawingContext has no PDF blend-mode compositing. The
                    // content under the blend is still drawn by its own ops (a
                    // fidelity gap, not a dropped-content gap); D-495 surfaces it
                    // once rather than ignoring it silently.
                    if (!_warnedBlend)
                    {
                        _warnedBlend = true;
                        ReportWpf("a blend mode is not applied in the WPF renderer; the content is drawn with Normal blending.");
                    }

                    break;
                default:
                    // Never drop an op silently (D-491): anything with no case
                    // above (a Type 3 glyph use, a tiling pattern, a future op)
                    // is reported so the caller's OnWarning sees it.
                    Chuvadi.Pdf.Primitives.PdfWorkScope.ReportWarning(new Chuvadi.Pdf.Primitives.PdfWarning(
                        Chuvadi.Pdf.Primitives.PdfWarningKind.ContentOperatorSkipped,
                        null,
                        "WPF renderer",
                        op.GetType().Name + " is not drawn by the WPF renderer."));
                    break;
            }
        }
        while (currentDepth > 0) { dc.Pop(); currentDepth--; }
        return visual;
    }

    // Pops the clips pushed in the innermost scope, then the scope's own push.
    private static void CloseScope(DrawingContext dc, Stack<int> clipsPerScope, ref int currentDepth, int baseDepth)
    {
        if (clipsPerScope.Count <= 1)
        {
            return; // an unmatched pop: the base scope is never closed
        }

        int clips = clipsPerScope.Pop();
        for (int k = 0; k < clips && currentDepth > baseDepth; k++)
        {
            dc.Pop();
            currentDepth--;
        }

        if (currentDepth > baseDepth)
        {
            dc.Pop();
            currentDepth--;
        }
    }

    // The clip region of a ClipOp: its path with its fill rule, or for a
    // stroke-outline clip (a stroke painted with a pattern) the outline of
    // the stroked path. Null when the path is empty.
    private static Geometry? ClipGeometry(ClipOp op)
    {
        StreamGeometry path = BuildGeometry(op.Geometry);
        if (path.IsEmpty())
        {
            return null;
        }

        if (op.Stroke is StrokeStyle stroke)
        {
            Pen pen = new(Brushes.Black, stroke.LineWidth > 0 ? stroke.LineWidth : 1.0);
            return path.GetWidenedPathGeometry(pen);
        }

        path.FillRule = op.FillRule == FillRule.EvenOdd ? System.Windows.Media.FillRule.EvenOdd : System.Windows.Media.FillRule.Nonzero;
        path.Freeze();
        return path;
    }

    private static void DrawPath(DrawingContext dc, PathOp op)
    {
        StreamGeometry sg = BuildGeometry(op.Geometry);
        sg.FillRule = op.FillRule == FillRule.EvenOdd ? System.Windows.Media.FillRule.EvenOdd : System.Windows.Media.FillRule.Nonzero;
        Brush? fill = op.Mode is PaintMode.Fill or PaintMode.FillAndStroke
            ? new SolidColorBrush(WpfColor(op.FillColor)) : null;
        Pen? pen = op.Mode is PaintMode.Stroke or PaintMode.FillAndStroke
            ? new Pen(new SolidColorBrush(WpfColor(op.StrokeColor)), op.Stroke?.LineWidth ?? 1) : null;
        dc.DrawGeometry(fill, pen, sg);
    }

    private static StreamGeometry BuildGeometry(Chuvadi.Pdf.Rendering.DisplayList.PathGeometry geometry)
    {
        // StreamGeometry takes "closed" when a figure begins, so each figure's
        // segments are gathered first and the figure is begun knowing whether
        // it ends with a closepath (3.34.0). Before, closepath was ignored, so
        // a stroked closed path (a rectangle from `re`) lost its closing edge.
        // After a closepath the current point is the figure's start (PDF
        // 32000-1:2008 §8.5.2.1), so a segment that follows starts a new
        // figure there.
        StreamGeometry sg = new();
        using (StreamGeometryContext ctx = sg.Open())
        {
            List<PathSegment> figure = new();
            Point start = default;
            bool open = false;

            void Flush(bool closed)
            {
                if (!open)
                {
                    return;
                }

                ctx.BeginFigure(start, isFilled: true, isClosed: closed);
                foreach (PathSegment s in figure)
                {
                    if (s.Command == PathCommand.LineTo)
                    {
                        ctx.LineTo(new Point(s.X1, s.Y1), isStroked: true, isSmoothJoin: false);
                    }
                    else
                    {
                        ctx.BezierTo(new Point(s.X1, s.Y1), new Point(s.X2, s.Y2), new Point(s.X3, s.Y3),
                            isStroked: true, isSmoothJoin: false);
                    }
                }

                figure.Clear();
                open = false;
            }

            Point last = default;
            bool haveStart = false;
            foreach (PathSegment seg in geometry.Segments)
            {
                switch (seg.Command)
                {
                    case PathCommand.MoveTo:
                        Flush(closed: false);
                        start = new Point(seg.X1, seg.Y1);
                        last = start;
                        open = true;
                        haveStart = true;
                        break;
                    case PathCommand.LineTo:
                    case PathCommand.CubicTo:
                        if (!open && haveStart)
                        {
                            start = last;
                            open = true;
                        }

                        if (open)
                        {
                            figure.Add(seg);
                            last = seg.Command == PathCommand.LineTo ? new Point(seg.X1, seg.Y1) : new Point(seg.X3, seg.Y3);
                        }

                        break;
                    case PathCommand.Close:
                        Point figureStart = start;
                        Flush(closed: true);
                        last = figureStart;
                        break;
                    default: break;
                }
            }

            Flush(closed: false);
        }

        return sg;
    }

    private static void DrawText(DrawingContext dc, TextOp op)
    {
        if (op.Glyphs.Count == 0) { return; }

        // 3.35.0: invisible (mode 3) and clip-only (mode 7) text is not drawn.
        if (op.RenderingMode is Chuvadi.Pdf.Rendering.DisplayList.TextRenderingMode.Invisible or Chuvadi.Pdf.Rendering.DisplayList.TextRenderingMode.Clip) { return; }
        System.Text.StringBuilder sb = new();
        foreach (DisplayListGlyph g in op.Glyphs) { sb.Append(g.Unicode); }
        string text = sb.ToString();

        Typeface tf = new(op.BaseFont);
        SolidColorBrush fillBrush = new(WpfColor(op.FillColor));
        FormattedText ft = new(
            text,
            System.Globalization.CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            tf,
            op.FontSize,
            fillBrush,
            1.0);

        // Compose the outer page-flip + run transform + local counter-flip.
        // 3.35.0 (D-384 T1): horizontal scaling (Tz) widens the glyphs.
        double th = op.HorizontalScaling != 0 && double.IsFinite(op.HorizontalScaling) ? op.HorizontalScaling : 1.0;
        AffineMatrix localFlip = new(1, 0, 0, -1, 0, 0);
        AffineMatrix combined = localFlip.Multiply(new AffineMatrix(th, 0, 0, 1, 0, 0)).Multiply(op.Transform);
        MatrixTransform xf = new(new Matrix(combined.A, combined.B, combined.C, combined.D, combined.E, combined.F));
        dc.PushTransform(xf);
        if (op.Stroke is Chuvadi.Pdf.Rendering.DisplayList.StrokeStyle stroke)
        {
            // 3.35.0 (D-384 T2): the stroking modes outline the glyphs with
            // the op's line width, converted from page space to the run's
            // units; modes 1 and 5 do not fill.
            double unit = Math.Sqrt(Math.Abs(th * ((op.Transform.A * op.Transform.D) - (op.Transform.B * op.Transform.C))));
            double width = unit > 0 && double.IsFinite(unit) ? (stroke.LineWidth > 0 ? stroke.LineWidth : 0.5) / unit : 0.5;
            bool fills = op.RenderingMode is not (Chuvadi.Pdf.Rendering.DisplayList.TextRenderingMode.Stroke or Chuvadi.Pdf.Rendering.DisplayList.TextRenderingMode.StrokeAndClip);
            Pen pen = new(new SolidColorBrush(WpfColor(op.StrokeColor)), width);
            dc.DrawGeometry(fills ? fillBrush : null, pen, ft.BuildGeometry(new Point(0, 0)));
        }
        else
        {
            dc.DrawText(ft, new Point(0, 0));
        }

        dc.Pop();
    }

    private static void DrawImage(DrawingContext dc, ImageOp op)
    {
        BitmapSource? bitmap = TryDecodeBitmap(op);
        if (bitmap is null)
        {
            // Every image the shared raster decoder can decode (1-bpc bilevel
            // JBIG2/CCITT, 2/4/16-bpc, Indexed, /Decode, /SMask, /Mask, stencil
            // masks, JPEG 2000) is drawn through it (D-491) — the same bridge the
            // SVG image fix uses, so WPF draws what the raster PNG draws.
            Chuvadi.Pdf.Rendering.DecodedImage decoded = Chuvadi.Pdf.Rendering.ImageDecoding.Decode(op);
            if (decoded.Pixels is not null)
            {
                bitmap = BitmapFromRgba(decoded.Pixels, decoded.Width, decoded.Height);
            }
            else
            {
                // Never drop an image silently: report why it is not drawn.
                Chuvadi.Pdf.Primitives.PdfWorkScope.ReportWarning(new Chuvadi.Pdf.Primitives.PdfWarning(
                    Chuvadi.Pdf.Primitives.PdfWarningKind.ImageSkipped,
                    null,
                    "WPF renderer",
                    decoded.SkipReason ?? "The image is not drawn."));
                return;
            }
        }

        MatrixTransform xf = new(new Matrix(op.Transform.A, op.Transform.B,
            op.Transform.C, op.Transform.D, op.Transform.E, op.Transform.F));
        dc.PushTransform(xf);
        dc.DrawImage(bitmap, new System.Windows.Rect(0, 0, 1, 1));
        dc.Pop();
    }

    // A straight-alpha RGBA buffer (top row first), as the shared decoder
    // returns it, as a frozen BGRA32 bitmap.
    private static BitmapSource BitmapFromRgba(byte[] rgba, int width, int height)
    {
        byte[] bgra = new byte[rgba.Length];
        for (int i = 0; i + 3 < rgba.Length; i += 4)
        {
            bgra[i] = rgba[i + 2];
            bgra[i + 1] = rgba[i + 1];
            bgra[i + 2] = rgba[i];
            bgra[i + 3] = rgba[i + 3];
        }

        BitmapSource bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, bgra, width * 4);
        bitmap.Freeze();
        return bitmap;
    }

    // Draws a shading (the `sh` operator or a shading-pattern fill). Axial and
    // radial gradients use native WPF gradient brushes; a mesh shading (types
    // 4-7) draws as one flat-filled triangle per tessellated patch — the same
    // page-space tessellation the SVG renderer uses, so it is built once and
    // matches the SVG. A function-based (type 1) shading, or any other shading
    // the display list could not express as stops or triangles, was already
    // reported by DisplayListBuilder.EmitShadingOp, so it is not drawn again
    // here (not a silent drop).
    private static void DrawShading(DrawingContext dc, ShadingOp s)
    {
        if (s.MeshTriangles is { Count: > 0 } triangles)
        {
            byte alpha = ToByte(s.Opacity);
            foreach (MeshTriangle t in triangles)
            {
                StreamGeometry tg = new();
                using (StreamGeometryContext c = tg.Open())
                {
                    c.BeginFigure(new Point(t.Ax, t.Ay), isFilled: true, isClosed: true);
                    c.LineTo(new Point(t.Bx, t.By), isStroked: false, isSmoothJoin: false);
                    c.LineTo(new Point(t.Cx, t.Cy), isStroked: false, isSmoothJoin: false);
                }

                tg.Freeze();
                SolidColorBrush brush = new(Color.FromArgb(alpha, ToByte(t.R), ToByte(t.G), ToByte(t.B)));
                dc.DrawGeometry(brush, null, tg);
            }

            return;
        }

        if (s.IsExpressible && s.Stops.Count > 0)
        {
            Brush brush = s.IsRadial ? RadialBrush(s) : AxialBrush(s);

            // Fill a large page-space square; the active clip (the shown box plus
            // any open clip groups) bounds it, as `sh` fills the current clip.
            System.Windows.Rect area = new(-ShadingReach, -ShadingReach, 2 * ShadingReach, 2 * ShadingReach);
            if (s.Opacity < 1.0) { dc.PushOpacity(s.Opacity); }
            dc.DrawRectangle(brush, null, area);
            if (s.Opacity < 1.0) { dc.Pop(); }
        }
    }

    // An axial (type 2) gradient as a WPF LinearGradientBrush in page space.
    private static LinearGradientBrush AxialBrush(ShadingOp s)
    {
        LinearGradientBrush brush = new()
        {
            StartPoint = new Point(s.X0, s.Y0),
            EndPoint = new Point(s.X1, s.Y1),
            MappingMode = BrushMappingMode.Absolute,
            SpreadMethod = GradientSpreadMethod.Pad,
        };
        foreach (ShadingStop stop in s.Stops)
        {
            brush.GradientStops.Add(new GradientStop(RgbColor(stop.R, stop.G, stop.B), stop.Offset));
        }

        brush.Freeze();
        return brush;
    }

    // A radial (type 3) gradient as a WPF RadialGradientBrush. WPF's brush is
    // concentric with a focal point, so circle 1 (centre X1/Y1, radius R1) is
    // the outer circle and circle 0's centre is the focal point; the inner
    // radius R0 is not expressible and is approximated as a focal point, as the
    // SVG renderer also approximates it.
    private static RadialGradientBrush RadialBrush(ShadingOp s)
    {
        RadialGradientBrush brush = new()
        {
            Center = new Point(s.X1, s.Y1),
            GradientOrigin = new Point(s.X0, s.Y0),
            RadiusX = s.R1,
            RadiusY = s.R1,
            MappingMode = BrushMappingMode.Absolute,
            SpreadMethod = GradientSpreadMethod.Pad,
        };
        foreach (ShadingStop stop in s.Stops)
        {
            brush.GradientStops.Add(new GradientStop(RgbColor(stop.R, stop.G, stop.B), stop.Offset));
        }

        if (s.ShadingToPage is AffineMatrix m)
        {
            brush.Transform = new MatrixTransform(new Matrix(m.A, m.B, m.C, m.D, m.E, m.F));
        }

        brush.Freeze();
        return brush;
    }

    private static BitmapSource? TryDecodeBitmap(ImageOp op)
    {
        // 3.35.0 (backlog 62): an image with a soft mask is drawn with it as
        // an alpha channel (raw or JPEG); before, WPF drew every image opaque.
        if (op.SoftMaskAlpha is not null && op.BitsPerComponent == 8 && MaskedBitmap(op) is BitmapSource masked)
        {
            return masked;
        }

        // JPEG passthrough via WPF's BitmapDecoder.
        if (op.Format == ImageFormat.Jpeg)
        {
            // 3.34.0 (Phase B N3): a CMYK JPEG is decoded from its stored
            // channels through /Decode; WPF's decoder applied the Adobe
            // inverted-channel rule and ignored /Decode.
            byte[]? cmyk = CmykJpegSamples.Read(op);
            if (cmyk is not null)
            {
                return BitmapSource.Create(op.Width, op.Height, 96, 96, PixelFormats.Rgb24, null,
                    CmykToRgb(cmyk, op.Width, op.Height), op.Width * 3);
            }

            using MemoryStream ms = new(op.PixelData);
            BitmapImage img = new();
            img.BeginInit();
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.StreamSource = ms;
            img.EndInit();
            img.Freeze();
            return img;
        }
        // Raw RGB / Gray. N-2 (D-495): only genuine 8-bit device samples may be
        // read as raw pixels. JPEG 2000 (ImageFormat.Jpx), non-device colour
        // spaces, /Decode arrays and sub-8-bit images are not marked safe; they
        // fall through to the shared ImageDecoding decoder in DrawImage, which
        // decodes them correctly instead of painting the codestream or
        // mis-coloured samples.
        if (op.Format == ImageFormat.Raw && op.BitsPerComponent == 8 && op.RawFastPathSafe)
        {
            PixelFormat fmt = op.ColorSpace switch
            {
                PdfColorSpace.DeviceGray => PixelFormats.Gray8,
                PdfColorSpace.DeviceRgb => PixelFormats.Rgb24,
                _ => PixelFormats.Rgb24,
            };
            int channels = op.ColorSpace switch
            {
                PdfColorSpace.DeviceGray => 1,
                PdfColorSpace.DeviceRgb => 3,
                PdfColorSpace.DeviceCmyk => 3, // converted below
                _ => 3,
            };
            byte[] pixels = op.PixelData;
            if (op.ColorSpace == PdfColorSpace.DeviceCmyk)
            {
                pixels = CmykToRgb(op.PixelData, op.Width, op.Height);
            }

            // Guard against a short colour buffer so BitmapSource.Create does not
            // read out of bounds; the shared decoder below then handles it.
            if ((long)pixels.Length < (long)op.Width * op.Height * channels)
            {
                return null;
            }

            int stride = op.Width * channels;
            return BitmapSource.Create(op.Width, op.Height, 96, 96, fmt, null, pixels, stride);
        }
        return null;
    }

    // The op's colour samples with its soft mask as alpha, as a BGRA bitmap,
    // or null when the samples cannot be read.
    private static BitmapSource? MaskedBitmap(ImageOp op)
    {
        byte[]? colour;
        int channels;
        if (op.Format == ImageFormat.Jpeg)
        {
            colour = JpegRgbSamples.Read(op);
            channels = 3;
        }
        else if (op.Format == ImageFormat.Raw && op.RawFastPathSafe)
        {
            // N-2 (D-495): only genuine device samples; anything else falls through
            // to ImageDecoding (which also composites the soft mask).
            colour = op.ColorSpace == PdfColorSpace.DeviceCmyk
                ? ((long)op.PixelData.Length >= (long)op.Width * op.Height * 4 ? CmykToRgb(op.PixelData, op.Width, op.Height) : null)
                : op.PixelData;
            channels = op.ColorSpace == PdfColorSpace.DeviceGray ? 1 : 3;
        }
        else
        {
            return null;
        }

        byte[]? rgba = colour is null
            ? null
            : MaskedPixels.Rgba(colour, channels, op.Width, op.Height, op.SoftMaskAlpha!, op.SoftMaskWidth, op.SoftMaskHeight);
        if (rgba is null)
        {
            return null;
        }

        for (int i = 0; i < rgba.Length; i += 4)
        {
            (rgba[i], rgba[i + 2]) = (rgba[i + 2], rgba[i]);
        }

        BitmapSource bitmap = BitmapSource.Create(op.Width, op.Height, 96, 96, PixelFormats.Bgra32, null, rgba, op.Width * 4);
        bitmap.Freeze();
        return bitmap;
    }

    private static byte[] CmykToRgb(byte[] cmyk, int width, int height)
    {
        byte[] rgb = new byte[width * height * 3];
        int n = width * height;
        for (int i = 0; i < n; i++)
        {
            double c = cmyk[i * 4] / 255.0;
            double m = cmyk[i * 4 + 1] / 255.0;
            double y = cmyk[i * 4 + 2] / 255.0;
            double k = cmyk[i * 4 + 3] / 255.0;
            rgb[i * 3] = (byte)((1 - c) * (1 - k) * 255);
            rgb[i * 3 + 1] = (byte)((1 - m) * (1 - k) * 255);
            rgb[i * 3 + 2] = (byte)((1 - y) * (1 - k) * 255);
        }
        return rgb;
    }

    private static Color WpfColor(PdfColor c)
    {
        (double r, double g, double b) = c.ToSrgb();
        return Color.FromRgb(
            (byte)Math.Clamp(r * 255, 0, 255),
            (byte)Math.Clamp(g * 255, 0, 255),
            (byte)Math.Clamp(b * 255, 0, 255));
    }

    private static Color RgbColor(double r, double g, double b) => Color.FromRgb(ToByte(r), ToByte(g), ToByte(b));

    private static byte ToByte(double v) => (byte)Math.Clamp(v * 255.0, 0, 255);
}
