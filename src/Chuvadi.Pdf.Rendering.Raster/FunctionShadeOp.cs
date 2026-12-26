// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §8.7.4.5.3 — Type 1 (function-based) shadings.
// PHASE: 3.37.0 — shadings cp44 (D-463). A function-based shading evaluates its
//        /Function over a 2-D /Domain mapped into page space by /Matrix × CTM;
//        unlike axial/radial it cannot be reduced to 1-D stops, so it carries the
//        function and colour space and is sampled per device pixel.

using System;
using System.Collections.Generic;
using Chuvadi.Pdf.Content;
using Chuvadi.Pdf.Graphics;

namespace Chuvadi.Pdf.Rendering.Raster;

/// <summary>
/// Paints a Type 1 (function-based) shading (PDF 32000-1:2008 §8.7.4.5.3) across
/// the active clip region. The shading's 2-D <see cref="Domain"/> is mapped into
/// page space by <see cref="DomainToPage"/>; each covered device pixel is mapped
/// back into the domain and its colour evaluated from <see cref="Function"/>.
/// </summary>
public sealed class FunctionShadeOp : RenderOp
{
    /// <summary>Initialises a <see cref="FunctionShadeOp"/>.</summary>
    /// <param name="function">The shading's colour function (2 inputs → N outputs).</param>
    /// <param name="domain">The domain bounds [x0, x1, y0, y1].</param>
    /// <param name="domainToPage">Maps domain (shading) space to page space (/Matrix × CTM).</param>
    /// <param name="colorSpace">The resolved shading colour space, or null to map by component count.</param>
    /// <param name="componentCount">The number of colour components the function outputs.</param>
    /// <param name="clips">Clip paths active when this op was emitted.</param>
    /// <exception cref="ArgumentNullException"><paramref name="function"/> or <paramref name="domain"/> is null.</exception>
    public FunctionShadeOp(
        PdfFunction function,
        double[] domain,
        Transform domainToPage,
        ResolvedColorSpace? colorSpace,
        int componentCount,
        IReadOnlyList<ClipPath>? clips = null)
        : base(clips)
    {
        Function = function ?? throw new ArgumentNullException(nameof(function));
        Domain = domain ?? throw new ArgumentNullException(nameof(domain));
        DomainToPage = domainToPage;
        ColorSpace = colorSpace;
        ComponentCount = componentCount;
    }

    /// <summary>Gets the shading's colour function (2 inputs → N outputs).</summary>
    public PdfFunction Function { get; }

    /// <summary>Gets the domain bounds [x0, x1, y0, y1].</summary>
    public double[] Domain { get; }

    /// <summary>Gets the transform from domain (shading) space to page space.</summary>
    public Transform DomainToPage { get; }

    /// <summary>Gets the resolved shading colour space, or null to map by component count.</summary>
    public ResolvedColorSpace? ColorSpace { get; }

    /// <summary>Gets the number of colour components the function outputs.</summary>
    public int ComponentCount { get; }

    /// <summary>
    /// The constant alpha the shading is painted with, 0 to 1: the fill alpha
    /// (<c>/ca</c>) in effect times that of an enclosing transparency group.
    /// </summary>
    public double Alpha { get; init; } = 1.0;

    /// <summary>
    /// The CMYK→RGB converter for a DeviceCMYK or ICC-CMYK function shading
    /// (3.37.0, #61): the shading's own ICCBased profile, or the document CMYK
    /// output intent for a DeviceCMYK shading. Null uses the naive/alternate path.
    /// </summary>
    public ResolvedColorSpace? CmykConverter { get; init; }
}
