// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §8.7.4.5.5–.6 — Gouraud-shaded triangle meshes (4, 5).
// PHASE: 3.37.0 — shadings cp45 (D-463/D-464). Paints a Type 4/5 mesh shading as
//        Gouraud-interpolated triangles, baked to page space.

using System;
using System.Collections.Generic;
using Chuvadi.Pdf.Graphics;

namespace Chuvadi.Pdf.Rendering.Raster;

/// <summary>
/// Paints a Gouraud-shaded triangle mesh shading (PDF 32000-1:2008 §8.7.4.5.5–.6,
/// Types 4 and 5) across the active clip region. Each triangle's three vertices
/// carry a page-space position (the CTM already applied) and a colour; the
/// interior is filled by barycentric interpolation of the vertex colours.
/// </summary>
public sealed class MeshShadeOp : RenderOp
{
    /// <summary>A mesh vertex: page-space position and colour.</summary>
    public readonly struct Vertex
    {
        /// <summary>Initialises a <see cref="Vertex"/>.</summary>
        /// <param name="x">Page-space x.</param>
        /// <param name="y">Page-space y.</param>
        /// <param name="color">The vertex colour.</param>
        public Vertex(double x, double y, ColorF color)
        {
            X = x;
            Y = y;
            Color = color;
        }

        /// <summary>Gets the page-space x coordinate.</summary>
        public double X { get; }

        /// <summary>Gets the page-space y coordinate.</summary>
        public double Y { get; }

        /// <summary>Gets the vertex colour.</summary>
        public ColorF Color { get; }
    }

    /// <summary>A mesh triangle: three coloured vertices.</summary>
    public readonly struct MeshTriangle
    {
        /// <summary>Initialises a <see cref="MeshTriangle"/>.</summary>
        /// <param name="a">First vertex.</param>
        /// <param name="b">Second vertex.</param>
        /// <param name="c">Third vertex.</param>
        public MeshTriangle(Vertex a, Vertex b, Vertex c)
        {
            A = a;
            B = b;
            C = c;
        }

        /// <summary>Gets the first vertex.</summary>
        public Vertex A { get; }

        /// <summary>Gets the second vertex.</summary>
        public Vertex B { get; }

        /// <summary>Gets the third vertex.</summary>
        public Vertex C { get; }
    }

    /// <summary>Initialises a <see cref="MeshShadeOp"/>.</summary>
    /// <param name="triangles">The mesh triangles, vertices in page space.</param>
    /// <param name="clips">Clip paths active when this op was emitted.</param>
    /// <exception cref="ArgumentNullException"><paramref name="triangles"/> is null.</exception>
    public MeshShadeOp(IReadOnlyList<MeshTriangle> triangles, IReadOnlyList<ClipPath>? clips = null)
        : base(clips)
    {
        Triangles = triangles ?? throw new ArgumentNullException(nameof(triangles));
    }

    /// <summary>Gets the mesh triangles, vertices in page space.</summary>
    public IReadOnlyList<MeshTriangle> Triangles { get; }

    /// <summary>
    /// The constant alpha the shading is painted with, 0 to 1: the fill alpha
    /// (<c>/ca</c>) in effect times that of an enclosing transparency group.
    /// </summary>
    public double Alpha { get; init; } = 1.0;
}
