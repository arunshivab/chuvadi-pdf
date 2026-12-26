// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: v2.0.0 R1 D3c-1 — DisplayList types

using System;
using System.Collections.Generic;
using Chuvadi.Pdf.Graphics;
using PdfBlendMode = Chuvadi.Pdf.Rendering.DisplayList.PdfBlendMode;

namespace Chuvadi.Pdf.Rendering.Raster;

/// <summary>
/// Abstract base for all operations in a <see cref="PageDisplayList"/>.
/// </summary>
/// <remarks>
/// <para>
/// Each <see cref="RenderOp"/> describes one painting action in PDF user
/// space (Y up, origin at the bottom-left of the MediaBox). The CTM in
/// effect at the moment the op was emitted has already been applied to the
/// op's geometry — consumers do not need to track a CTM stack.
/// </para>
/// <para>
/// Clipping is also pre-baked: <see cref="Clips"/> contains the list of
/// clip paths active when this op was emitted. Empty when no clip is in
/// effect (shares a single empty-array sentinel).
/// </para>
/// <para>
/// Subclasses are sealed; the hierarchy is closed.
/// </para>
/// </remarks>
public abstract class RenderOp
{
    private static readonly ClipPath[] NoClips = Array.Empty<ClipPath>();

    /// <summary>
    /// Initialises a <see cref="RenderOp"/> with an optional clip list.
    /// </summary>
    /// <param name="clips">
    /// Clip paths active when this op was emitted. May be null or empty,
    /// in which case the op is unclipped. When non-empty the list is
    /// copied defensively so subsequent mutation by the caller does not
    /// leak into the op.
    /// </param>
    protected RenderOp(IReadOnlyList<ClipPath>? clips)
    {
        if (clips is null || clips.Count == 0)
        {
            Clips = NoClips;
            return;
        }

        ClipPath[] copy = new ClipPath[clips.Count];

        for (int i = 0; i < clips.Count; i++)
        {
            copy[i] = clips[i];
        }

        Clips = copy;
    }

    /// <summary>
    /// Gets the clip paths active when this op was emitted. Empty when
    /// no clip is in effect.
    /// </summary>
    public IReadOnlyList<ClipPath> Clips { get; }

    /// <summary>
    /// Gets the separable blend mode for compositing this op against the
    /// backdrop (PDF §11.3.5). Normal is source-over.
    /// </summary>
    public PdfBlendMode BlendMode { get; init; } = PdfBlendMode.Normal;

    /// <summary>
    /// Gets the active soft mask (ExtGState <c>/SMask</c>) gating this op, or
    /// null when no soft mask is in effect.
    /// </summary>
    public RasterSoftMaskInfo? SoftMask { get; init; }

    /// <summary>
    /// Gets whether this op was painted under <c>/AIS true</c> (alpha-is-shape,
    /// PDF §11.3.7.3): its constant alpha and soft mask count as shape, not
    /// opacity. Consumed only by shape-engaged group compositing (#68 cp39);
    /// ignored on the ordinary paint path. Since 3.37.0. Default false.
    /// </summary>
    public bool AlphaIsShape { get; init; }

    /// <summary>
    /// Gets this op's constant opacity (<c>ca</c>/<c>CA</c> × group alpha),
    /// carried separately from the colour for shape-engaged group compositing
    /// (#68 cp39) so native colour (e.g. CMYK) and opacity are not conflated.
    /// On the ordinary paint path opacity is folded into the colour and this
    /// stays 1. Since 3.37.0. Default 1.
    /// </summary>
    public double Opacity { get; init; } = 1.0;

    /// <summary>
    /// Gets whether this op is painted with overprint on (ExtGState <c>/OP</c> for
    /// strokes, <c>/op</c> for fills, PDF §8.6.3). When true, in a CMYK-composited
    /// path the colorants this op does not paint are left at the backdrop value
    /// rather than knocked out. Consumed only by CMYK compositing; ignored on the
    /// ordinary RGB paint path. Since 3.37.0. Default false.
    /// </summary>
    public bool Overprint { get; init; }

    /// <summary>
    /// Gets the overprint mode (ExtGState <c>/OPM</c>, PDF §8.6.3.2): 0 (a colorant
    /// is painted when the source colour space specifies it) or 1 ("nonzero
    /// overprint" — a colorant whose source value is 0 is also left at the
    /// backdrop). Only meaningful when <see cref="Overprint"/> is true. Default 0.
    /// </summary>
    public int OverprintMode { get; init; }

    /// <summary>
    /// Gets the colour to use for the RGB page deposit when it was resolved through
    /// an ICC profile (3.37.0, #61): for a CMYK fill, stroke or glyph whose colour
    /// space is ICC-based, the profiled sRGB, pre-computed once at emit. Null when
    /// no ICC conversion applies, in which case the deposit uses the op's own
    /// (device) colour. The native CMYK colour stays on the op regardless, so the
    /// CMYK-group compositing path is unaffected.
    /// </summary>
    public ColorF? DisplayRgb { get; init; }
}
