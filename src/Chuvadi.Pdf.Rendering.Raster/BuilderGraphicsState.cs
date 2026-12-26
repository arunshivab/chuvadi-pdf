// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §8.4 — Graphics state
// PHASE: v2.0.0 R1 D3c-2 — DisplayList builder

using System;
using System.Collections.Generic;
using Chuvadi.Pdf.Content;
using Chuvadi.Pdf.Graphics;
using Chuvadi.Pdf.Primitives;
using PdfBlendMode = Chuvadi.Pdf.Rendering.DisplayList.PdfBlendMode;
using Type3Font = Chuvadi.Pdf.Rendering.DisplayList.Type3Font;

namespace Chuvadi.Pdf.Rendering.Raster;

/// <summary>
/// Mutable graphics state used by <see cref="DisplayListBuilder"/> while
/// interpreting a content stream.
/// </summary>
/// <remarks>
/// <para>
/// This is distinct from <c>Chuvadi.Pdf.Content.GraphicsState</c> which is
/// scoped to text extraction. The builder needs the full graphics state
/// (CTM, fill and stroke colour, stroke parameters, text state, active
/// clipping paths) and its own stack semantics for q/Q.
/// </para>
/// <para>
/// The text matrix and text line matrix are NOT stored here. Per PDF
/// 32000-1:2008 §9.4.1, text matrices are not part of the graphics state
/// and are not saved or restored by q/Q. They live directly on the
/// builder's worker.
/// </para>
/// </remarks>
internal sealed class BuilderGraphicsState
{
    /// <summary>Current transformation matrix.</summary>
    public Transform Ctm { get; set; } = Transform.Identity;

    /// <summary>Non-stroking (fill) colour.</summary>
    public ColorF FillColor { get; set; } = ColorF.Black;

    /// <summary>Stroking colour.</summary>
    public ColorF StrokeColor { get; set; } = ColorF.Black;

    /// <summary>
    /// True when <see cref="FillColor"/> reflects a representable device
    /// colour (gray, RGB, or CMYK). False when the fill source is a
    /// pattern or shading we cannot represent today, in which case the
    /// builder suppresses fill emission.
    /// </summary>
    public bool FillValid { get; set; } = true;

    /// <summary>
    /// True when <see cref="StrokeColor"/> reflects a representable device
    /// colour. False when the stroke source is a pattern or shading.
    /// </summary>
    public bool StrokeValid { get; set; } = true;

    /// <summary>
    /// The active fill colour space set by <c>cs</c>, used to interpret
    /// subsequent <c>sc</c> / <c>scn</c> components. Null for the default
    /// DeviceGray or when the space is resolved purely by operand count.
    /// </summary>
    public ResolvedColorSpace? FillColorSpace { get; set; }

    /// <summary>
    /// The active stroke colour space set by <c>CS</c>, used to interpret
    /// subsequent <c>SC</c> / <c>SCN</c> components.
    /// </summary>
    public ResolvedColorSpace? StrokeColorSpace { get; set; }

    /// <summary>Line width in user-space units.</summary>
    public double LineWidth { get; set; } = 1.0;

    /// <summary>Line cap style.</summary>
    public LineCap LineCap { get; set; } = LineCap.Butt;

    /// <summary>Line join style.</summary>
    public LineJoin LineJoin { get; set; } = LineJoin.Miter;

    /// <summary>Miter join cutoff ratio.</summary>
    public double MiterLimit { get; set; } = 10.0;

    /// <summary>Dash pattern (empty for a solid line).</summary>
    public double[] DashPattern { get; set; } = Array.Empty<double>();

    /// <summary>Dash phase offset.</summary>
    public double DashOffset { get; set; } = 0.0;

    // ── Text state ────────────────────────────────────────────────────────
    // Text state IS saved/restored by q/Q (per §8.4.1 Table 52).

    /// <summary>Name of the currently selected font (the /F key in resources).</summary>
    public string FontName { get; set; } = string.Empty;

    /// <summary>
    /// Resource dictionary that contains the font reference for
    /// <see cref="FontName"/>. Captured at the time of Tf because Form
    /// XObjects may switch the active resources.
    /// </summary>
    public PdfDictionary? FontResources { get; set; }

    /// <summary>Font size in user-space units (set by Tf).</summary>
    public double FontSize { get; set; } = 0.0;

    /// <summary>Whether the current font is a Type0 (composite) font using multi-byte codes.</summary>
    public bool FontIsComposite { get; set; }

    /// <summary>Character spacing in unscaled text-space units (Tc).</summary>
    public double CharacterSpacing { get; set; } = 0.0;

    /// <summary>Word spacing in unscaled text-space units (Tw).</summary>
    public double WordSpacing { get; set; } = 0.0;

    /// <summary>Horizontal scaling as a percentage (Tz). Default 100.</summary>
    public double HorizontalScaling { get; set; } = 100.0;

    /// <summary>Leading in unscaled text-space units (TL).</summary>
    public double TextLeading { get; set; } = 0.0;

    /// <summary>Text rise in unscaled text-space units (Ts).</summary>
    public double TextRise { get; set; } = 0.0;

    /// <summary>Text rendering mode (Tr); 0 = fill (default).</summary>
    public int TextRenderingMode { get; set; } = 0;

    // ── Clipping ──────────────────────────────────────────────────────────

    /// <summary>
    /// Clipping paths active at this point in the content stream. Each
    /// path is intersected with the previous to form the effective clip
    /// region. Saved and restored by q/Q.
    /// </summary>
    public List<ClipPath> ActiveClips { get; set; } = new List<ClipPath>();

    /// <summary>Constant non-stroking (fill) alpha from ExtGState /ca. 1 = opaque.</summary>
    public double FillAlpha { get; set; } = 1.0;

    /// <summary>Constant stroking alpha from ExtGState /CA. 1 = opaque.</summary>
    public double StrokeAlpha { get; set; } = 1.0;

    /// <summary>Active separable blend mode (ExtGState /BM, PDF §11.3.5).</summary>
    public PdfBlendMode BlendMode { get; set; } = PdfBlendMode.Normal;

    /// <summary>Active soft mask (ExtGState /SMask), or null when none.</summary>
    public RasterSoftMaskInfo? SoftMask { get; set; }

    /// <summary>
    /// ExtGState <c>/AIS</c> (alpha-is-shape, PDF §11.3.7.3): when true the
    /// constant alpha and soft mask are interpreted as shape rather than
    /// opacity. Carried for #68 cp39 shape-channel compositing (D-460). Since 3.37.0.
    /// </summary>
    public bool AlphaIsShape { get; set; }

    /// <summary>
    /// ExtGState <c>/op</c> — fill (non-stroking) overprint on (PDF §8.6.3). When
    /// true, a CMYK-composited fill leaves the colorants it does not paint at the
    /// backdrop value. Since 3.37.0.
    /// </summary>
    public bool FillOverprint { get; set; }

    /// <summary>
    /// ExtGState <c>/OP</c> — stroke overprint on (PDF §8.6.3). Since 3.37.0.
    /// </summary>
    public bool StrokeOverprint { get; set; }

    /// <summary>
    /// ExtGState <c>/OPM</c> — overprint mode, 0 or 1 (PDF §8.6.3.2). Since 3.37.0.
    /// </summary>
    public int OverprintMode { get; set; }

    /// <summary>Parsed Type 3 font for the current font resource, or null.</summary>
    public Type3Font? Type3 { get; set; }

    /// <summary>
    /// The resolved /Pattern resource selected as the fill colour by
    /// <c>scn /Name</c>, or null when the fill colour is an ordinary colour.
    /// Cleared by every non-pattern fill-colour operator.
    /// </summary>
    public PdfPrimitive? FillPattern { get; set; }

    /// <summary>
    /// The resolved /Pattern resource selected as the stroke colour by
    /// <c>SCN /Name</c>, or null when the stroke colour is an ordinary colour.
    /// Cleared by every non-pattern stroke-colour operator.
    /// </summary>
    public PdfPrimitive? StrokePattern { get; set; }

    /// <summary>
    /// The underlying colour supplied with an uncoloured (PaintType 2) stroke
    /// pattern; the pattern cell paints in it.
    /// </summary>
    public ColorF StrokePatternColor { get; set; }

    /// <summary>
    /// Returns a deep copy of this state suitable for pushing onto the
    /// q/Q stack. The clip list is defensively copied; primitive fields
    /// are value-copied; the dash pattern array reference is shared
    /// (treated as immutable by the builder).
    /// </summary>
    public BuilderGraphicsState Clone()
    {
        return new BuilderGraphicsState
        {
            Ctm = Ctm,
            FillColor = FillColor,
            StrokeColor = StrokeColor,
            FillValid = FillValid,
            StrokeValid = StrokeValid,
            FillColorSpace = FillColorSpace,
            StrokeColorSpace = StrokeColorSpace,
            LineWidth = LineWidth,
            LineCap = LineCap,
            LineJoin = LineJoin,
            MiterLimit = MiterLimit,
            DashPattern = DashPattern,
            DashOffset = DashOffset,
            FontName = FontName,
            FontIsComposite = FontIsComposite,
            FontResources = FontResources,
            FontSize = FontSize,
            CharacterSpacing = CharacterSpacing,
            WordSpacing = WordSpacing,
            HorizontalScaling = HorizontalScaling,
            TextLeading = TextLeading,
            TextRise = TextRise,
            TextRenderingMode = TextRenderingMode,
            FillAlpha = FillAlpha,
            StrokeAlpha = StrokeAlpha,
            BlendMode = BlendMode,
            SoftMask = SoftMask,
            AlphaIsShape = AlphaIsShape,
            FillOverprint = FillOverprint,
            StrokeOverprint = StrokeOverprint,
            OverprintMode = OverprintMode,
            Type3 = Type3,
            FillPattern = FillPattern,
            StrokePattern = StrokePattern,
            StrokePatternColor = StrokePatternColor,
            ActiveClips = new List<ClipPath>(ActiveClips),
        };
    }
}
