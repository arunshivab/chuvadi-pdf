// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §8.7.4.5.5 (free-form triangle meshes, type 4),
//        §8.7.4.5.6 (lattice-form triangle meshes, type 5),
//        §8.7.4.5.7 (Coons patch meshes, type 6),
//        §8.7.4.5.8 (tensor-product patch meshes, type 7).
// PHASE: 3.37.0 — shadings cp45/cp45b (D-463/D-464). The one shared mesh-shading
//        parser: the renderer decodes types 4/5 to coloured triangles; the
//        redaction trimmer uses the raw element parser (ParseRaw) for all of 4–7.

using System;
using System.Collections.Generic;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;

namespace Chuvadi.Pdf.Content;

/// <summary>
/// A parsed mesh shading (PDF 32000-1:2008 §8.7.4.5.5–.8, Types 4–7) decoded to
/// triangles for rendering: <see cref="Triangles"/> carry decoded shading-space
/// coordinates and colour components, and <see cref="VertexRgb"/> resolves a vertex
/// to sRGB through the shading's <c>/Function</c> and colour space. Gouraud meshes
/// (Types 4/5) give one triangle per record; Coons and tensor-product patch meshes
/// (Types 6/7) are tessellated into a triangle grid over each patch, with the four
/// corner colours blended bilinearly. The raw element parser <see cref="ParseRaw"/>
/// (shared with the redaction trimmer) handles all of Types 4–7 at the bit level.
/// </summary>
public sealed class PdfMeshShading
{
    // Tessellation density for Coons/tensor patches (types 6/7): each patch is
    // split into a PatchSubdivisions x PatchSubdivisions grid of quads (two
    // triangles each). A whole-mesh triangle budget (SH-B, Rule 6) bounds a
    // pathological patch count; past it, further patches are dropped rather than
    // exhausting memory.
    private const int PatchSubdivisions = 10;
    private const int MaxMeshTriangles = 1_000_000;

    private readonly PdfFunction? _function;
    private readonly ResolvedColorSpace? _colorSpace;
    private readonly ResolvedColorSpace? _cmykConverter;
    private readonly int _componentCount;

    private PdfMeshShading(
        int shadingType,
        IReadOnlyList<Triangle> triangles,
        PdfFunction? function,
        ResolvedColorSpace? colorSpace,
        ResolvedColorSpace? cmykConverter,
        int componentCount)
    {
        ShadingType = shadingType;
        Triangles = triangles;
        _function = function;
        _colorSpace = colorSpace;
        _cmykConverter = cmykConverter;
        _componentCount = componentCount;
    }

    /// <summary>
    /// The shading type: 4 (free-form), 5 (lattice-form), 6 (Coons patch) or
    /// 7 (tensor-product patch).
    /// </summary>
    public int ShadingType { get; }

    /// <summary>
    /// The decoded triangles, each with three coloured vertices. For patch meshes
    /// (Types 6/7) these are the triangles tessellated across each patch.
    /// </summary>
    public IReadOnlyList<Triangle> Triangles { get; }

    /// <summary>A decoded mesh vertex: shading-space position and colour components.</summary>
    public readonly struct Vertex
    {
        /// <summary>Initialises a <see cref="Vertex"/>.</summary>
        /// <param name="x">Shading-space x.</param>
        /// <param name="y">Shading-space y.</param>
        /// <param name="components">Decoded colour components (the /Function input when present).</param>
        public Vertex(double x, double y, double[] components)
        {
            X = x;
            Y = y;
            Components = components;
        }

        /// <summary>Gets the shading-space x coordinate.</summary>
        public double X { get; }

        /// <summary>Gets the shading-space y coordinate.</summary>
        public double Y { get; }

        /// <summary>Gets the decoded colour components.</summary>
        public double[] Components { get; }
    }

    /// <summary>A decoded mesh triangle: three coloured vertices.</summary>
    public readonly struct Triangle
    {
        /// <summary>Initialises a <see cref="Triangle"/>.</summary>
        /// <param name="a">First vertex.</param>
        /// <param name="b">Second vertex.</param>
        /// <param name="c">Third vertex.</param>
        public Triangle(Vertex a, Vertex b, Vertex c)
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

    /// <summary>
    /// The bit-layout of a mesh data stream, read from the shading dictionary by
    /// each consumer (the renderer and the redaction trimmer) with its own object
    /// resolver, then passed to <see cref="ParseRaw"/>.
    /// </summary>
    public readonly struct MeshLayout
    {
        /// <summary>Initialises a <see cref="MeshLayout"/>.</summary>
        /// <param name="type">The shading type, 4–7.</param>
        /// <param name="bitsPerCoordinate">Bits per coordinate value.</param>
        /// <param name="bitsPerComponent">Bits per colour component.</param>
        /// <param name="bitsPerFlag">Bits per vertex/patch flag (types 4, 6, 7).</param>
        /// <param name="verticesPerRow">Vertices per row (type 5).</param>
        /// <param name="components">Colour component count (1 when a /Function is present).</param>
        /// <param name="decode">The /Decode ranges.</param>
        public MeshLayout(int type, int bitsPerCoordinate, int bitsPerComponent, int bitsPerFlag, int verticesPerRow, int components, double[] decode)
        {
            Type = type;
            BitsPerCoordinate = bitsPerCoordinate;
            BitsPerComponent = bitsPerComponent;
            BitsPerFlag = bitsPerFlag;
            VerticesPerRow = verticesPerRow;
            Components = components;
            Decode = decode;
        }

        /// <summary>Gets the shading type, 4–7.</summary>
        public int Type { get; }

        /// <summary>Gets the bits per coordinate value.</summary>
        public int BitsPerCoordinate { get; }

        /// <summary>Gets the bits per colour component.</summary>
        public int BitsPerComponent { get; }

        /// <summary>Gets the bits per vertex/patch flag (types 4, 6, 7).</summary>
        public int BitsPerFlag { get; }

        /// <summary>Gets the vertices per row (type 5).</summary>
        public int VerticesPerRow { get; }

        /// <summary>Gets the colour component count (1 when a /Function is present).</summary>
        public int Components { get; }

        /// <summary>Gets the /Decode ranges.</summary>
        public double[] Decode { get; }

        /// <summary>True when the coordinate and component bit widths are valid.</summary>
        public bool IsValid =>
            BitsPerCoordinate is 1 or 2 or 4 or 8 or 12 or 16 or 24 or 32
            && BitsPerComponent is 1 or 2 or 4 or 8 or 12 or 16
            && Components > 0
            && Decode.Length >= 4 + (2 * Components)
            && (Type == 5 ? VerticesPerRow >= 2 : BitsPerFlag is 2 or 4 or 8);
    }

    /// <summary>
    /// One raw mesh element: control points as raw coordinate pairs and corner
    /// colours as raw component tuples, in the record order of its shading type
    /// (a triangle for 4/5, a 12- or 16-point patch for 6/7).
    /// </summary>
    public readonly struct MeshElement
    {
        /// <summary>Initialises a <see cref="MeshElement"/>.</summary>
        /// <param name="points">Control points as raw coordinate pairs.</param>
        /// <param name="colors">Corner colours as raw component tuples.</param>
        public MeshElement(IReadOnlyList<(ulong X, ulong Y)> points, IReadOnlyList<ulong[]> colors)
        {
            Points = points;
            Colors = colors;
        }

        /// <summary>Gets the control points as raw coordinate pairs.</summary>
        public IReadOnlyList<(ulong X, ulong Y)> Points { get; }

        /// <summary>Gets the corner colours as raw component tuples.</summary>
        public IReadOnlyList<ulong[]> Colors { get; }
    }

    /// <summary>
    /// Parses the raw elements of a Type 4–7 mesh data stream under
    /// <paramref name="layout"/>. Parses under both the byte-aligned and packed
    /// record conventions and requires them to agree when both parse; returns null
    /// when the data cannot be parsed unambiguously. Shared by the renderer and the
    /// redaction trimmer (the single mesh parser, D-464 / SH-C).
    /// </summary>
    /// <param name="data">The decoded mesh data (filters already applied).</param>
    /// <param name="layout">The bit layout read from the shading dictionary.</param>
    /// <returns>The raw elements, or null when unparseable.</returns>
    public static IReadOnlyList<MeshElement>? ParseRaw(byte[] data, MeshLayout layout)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (!layout.IsValid || layout.Type is < 4 or > 7)
        {
            return null;
        }

        List<MeshElement>? aligned = ParseWith(data, layout, align: true);
        List<MeshElement>? packed = ParseWith(data, layout, align: false);
        if (aligned is null)
        {
            return packed;
        }

        if (packed is null)
        {
            return aligned;
        }

        return SameElements(aligned, packed) ? aligned : null;
    }

    /// <summary>
    /// Parses a Type 4 or 5 mesh shading from its already-decoded data stream and
    /// decodes it to coloured triangles for rendering. Returns null when the
    /// shading is not a Type 4/5 mesh, or the dictionary or data cannot be parsed.
    /// </summary>
    /// <param name="dict">The shading stream's dictionary.</param>
    /// <param name="data">The decoded mesh data (filters already applied).</param>
    /// <param name="objects">The object store for resolving references.</param>
    /// <param name="cmykOutputIntent">
    /// The document's CMYK output-intent space, used to convert a DeviceCMYK mesh's
    /// colours through a profile (3.37.0, #61); null keeps the naive path. An
    /// ICCBased mesh always converts through its own profile.
    /// </param>
    /// <returns>The parsed, decoded mesh, or null.</returns>
    public static PdfMeshShading? Parse(PdfDictionary dict, byte[] data, PdfObjectStore objects, ResolvedColorSpace? cmykOutputIntent = null)
    {
        ArgumentNullException.ThrowIfNull(dict);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(objects);

        int type = (int)dict.GetNumber(PdfName.Intern("ShadingType"), -1);
        if (type is not (4 or 5 or 6 or 7))
        {
            return null;
        }

        bool hasFunction = dict.ContainsKey(PdfName.Intern("Function"));
        PdfFunction? function = null;
        if (hasFunction && dict.TryGetValue(PdfName.Intern("Function"), out PdfPrimitive? functionObj))
        {
            try
            {
                function = PdfFunction.Parse(functionObj, objects);
            }
            catch (ContentException)
            {
                return null;
            }
        }

        ResolvedColorSpace? colorSpace = null;
        if (dict.TryGetValue(PdfName.Intern("ColorSpace"), out PdfPrimitive? csObj))
        {
            colorSpace = ResolvedColorSpace.Parse(csObj, objects);
        }

        int componentCount = hasFunction ? 1 : (colorSpace?.ComponentCount ?? 0);
        double[] decode = ReadDecode(dict, objects, componentCount);
        MeshLayout layout = new MeshLayout(
            type,
            (int)dict.GetNumber(PdfName.Intern("BitsPerCoordinate"), 0),
            (int)dict.GetNumber(PdfName.Intern("BitsPerComponent"), 0),
            (int)dict.GetNumber(PdfName.Intern("BitsPerFlag"), 0),
            (int)dict.GetNumber(PdfName.Intern("VerticesPerRow"), 0),
            componentCount,
            decode);

        IReadOnlyList<MeshElement>? elements = ParseRaw(data, layout);
        if (elements is null)
        {
            return null;
        }

        double coordMax = Math.Pow(2, layout.BitsPerCoordinate) - 1;
        double componentMax = Math.Pow(2, layout.BitsPerComponent) - 1;
        List<Triangle> triangles = new List<Triangle>();
        foreach (MeshElement element in elements)
        {
            if (type is 4 or 5)
            {
                if (element.Points.Count < 3 || element.Colors.Count < 3)
                {
                    continue;
                }

                triangles.Add(new Triangle(
                    DecodeVertex(element.Points[0], element.Colors[0], layout, coordMax, componentMax),
                    DecodeVertex(element.Points[1], element.Colors[1], layout, coordMax, componentMax),
                    DecodeVertex(element.Points[2], element.Colors[2], layout, coordMax, componentMax)));
            }
            else
            {
                int minPoints = type == 6 ? 12 : 16;
                if (element.Points.Count < minPoints || element.Colors.Count < 4 || triangles.Count >= MaxMeshTriangles)
                {
                    continue;
                }

                TessellatePatch(type, element, layout, coordMax, componentMax, triangles);
            }
        }

        ResolvedColorSpace? cmykConverter = ResolvedColorSpace.CmykConverter(colorSpace, cmykOutputIntent);
        return new PdfMeshShading(type, triangles, function, colorSpace, cmykConverter, componentCount);
    }

    /// <summary>
    /// Resolves a vertex's decoded components to sRGB: through the shading's
    /// <c>/Function</c> when present, then its colour space (or by component count
    /// when no colour space is set — 1 gray, 4 CMYK, otherwise the first three).
    /// </summary>
    /// <param name="components">The vertex's decoded components.</param>
    /// <returns>Red, green and blue each in [0, 1].</returns>
    public (double R, double G, double B) VertexRgb(double[] components)
    {
        ArgumentNullException.ThrowIfNull(components);
        double[] colour = _function is not null ? _function.Evaluate(components) : components;

        // #61: a DeviceCMYK mesh converts through the document output intent when
        // present; an ICCBased mesh converts through its own profile (the converter
        // is that same space). Non-CMYK meshes fall through to the paths below.
        if (_cmykConverter is not null)
        {
            double[] converted = _cmykConverter.ToRgb(colour);
            return (
                converted.Length > 0 ? converted[0] : 0.0,
                converted.Length > 1 ? converted[1] : 0.0,
                converted.Length > 2 ? converted[2] : 0.0);
        }

        if (_colorSpace is not null)
        {
            double[] rgb = _colorSpace.ToRgb(colour);
            return (
                rgb.Length > 0 ? rgb[0] : 0.0,
                rgb.Length > 1 ? rgb[1] : 0.0,
                rgb.Length > 2 ? rgb[2] : 0.0);
        }

        if (_componentCount == 1 && colour.Length >= 1)
        {
            return (colour[0], colour[0], colour[0]);
        }

        if (_componentCount == 4 && colour.Length >= 4)
        {
            double k = colour[3];
            return ((1 - colour[0]) * (1 - k), (1 - colour[1]) * (1 - k), (1 - colour[2]) * (1 - k));
        }

        return (
            colour.Length > 0 ? colour[0] : 0.0,
            colour.Length > 1 ? colour[1] : 0.0,
            colour.Length > 2 ? colour[2] : 0.0);
    }

    private static double[] ReadDecode(PdfDictionary dict, PdfObjectStore objects, int componentCount)
    {
        if (componentCount > 0
            && dict.TryGetValue(PdfName.Intern("Decode"), out PdfPrimitive? decodeObj)
            && objects.Resolve(decodeObj ?? PdfNull.Value) is PdfArray decodeArray
            && decodeArray.Count >= 4 + (2 * componentCount))
        {
            double[] decode = new double[decodeArray.Count];
            for (int i = 0; i < decodeArray.Count; i++)
            {
                decode[i] = decodeArray.GetNumber(i);
            }

            return decode;
        }

        return Array.Empty<double>();
    }

    private static Vertex DecodeVertex((ulong X, ulong Y) point, ulong[] rawColor, MeshLayout layout, double coordMax, double componentMax)
    {
        double x = layout.Decode[0] + (point.X * (layout.Decode[1] - layout.Decode[0]) / coordMax);
        double y = layout.Decode[2] + (point.Y * (layout.Decode[3] - layout.Decode[2]) / coordMax);
        double[] components = new double[layout.Components];
        for (int i = 0; i < layout.Components && i < rawColor.Length; i++)
        {
            double lo = layout.Decode[4 + (2 * i)];
            double hi = layout.Decode[5 + (2 * i)];
            components[i] = lo + (rawColor[i] * (hi - lo) / componentMax);
        }

        return new Vertex(x, y, components);
    }

    // Tessellates one Coons (type 6) or tensor-product (type 7) patch into a
    // PatchSubdivisions x PatchSubdivisions grid of quads (two triangles each).
    // The surface point at (s,t) is the Coons bilinear blend of the four
    // boundary cubics (type 6) or the bicubic Bézier over the 4x4 control net
    // (type 7); the colour components are the bilinear blend of the four corner
    // colours over the same (s,t). Corner-to-colour (§8.7.4.5.7): c1 at p1, c2
    // at p4, c3 at p7, c4 at p10 — i.e. (s,t) (0,0)->p1, (1,0)->p4, (1,1)->p7,
    // (0,1)->p10.
    private static void TessellatePatch(
        int type, MeshElement element, MeshLayout layout, double coordMax, double componentMax, List<Triangle> triangles)
    {
        (double X, double Y)[] p = new (double X, double Y)[element.Points.Count];
        for (int i = 0; i < p.Length; i++)
        {
            p[i] = DecodePoint(element.Points[i], layout, coordMax);
        }

        double[][] corner = new double[4][];
        for (int i = 0; i < 4; i++)
        {
            corner[i] = DecodeComponents(element.Colors[i], layout, componentMax);
        }

        Vertex[,] grid = new Vertex[PatchSubdivisions + 1, PatchSubdivisions + 1];
        for (int iu = 0; iu <= PatchSubdivisions; iu++)
        {
            double s = (double)iu / PatchSubdivisions;
            for (int iv = 0; iv <= PatchSubdivisions; iv++)
            {
                double t = (double)iv / PatchSubdivisions;
                (double x, double y) = type == 6 ? CoonsPoint(p, s, t) : TensorPoint(p, s, t);
                grid[iu, iv] = new Vertex(x, y, BilinearColor(corner, s, t));
            }
        }

        for (int iu = 0; iu < PatchSubdivisions; iu++)
        {
            for (int iv = 0; iv < PatchSubdivisions; iv++)
            {
                if (triangles.Count >= MaxMeshTriangles)
                {
                    return;
                }

                Vertex a = grid[iu, iv];
                Vertex b = grid[iu + 1, iv];
                Vertex c = grid[iu + 1, iv + 1];
                Vertex d = grid[iu, iv + 1];
                triangles.Add(new Triangle(a, b, c));
                triangles.Add(new Triangle(a, c, d));
            }
        }
    }

    private static (double X, double Y) DecodePoint((ulong X, ulong Y) point, MeshLayout layout, double coordMax)
    {
        return (
            layout.Decode[0] + (point.X * (layout.Decode[1] - layout.Decode[0]) / coordMax),
            layout.Decode[2] + (point.Y * (layout.Decode[3] - layout.Decode[2]) / coordMax));
    }

    private static double[] DecodeComponents(ulong[] rawColor, MeshLayout layout, double componentMax)
    {
        double[] components = new double[layout.Components];
        for (int i = 0; i < layout.Components && i < rawColor.Length; i++)
        {
            double lo = layout.Decode[4 + (2 * i)];
            double hi = layout.Decode[5 + (2 * i)];
            components[i] = lo + (rawColor[i] * (hi - lo) / componentMax);
        }

        return components;
    }

    private static double[] BilinearColor(double[][] corner, double s, double t)
    {
        double w0 = (1 - s) * (1 - t);
        double w1 = s * (1 - t);
        double w2 = s * t;
        double w3 = (1 - s) * t;
        int n = corner[0].Length;
        double[] c = new double[n];
        for (int k = 0; k < n; k++)
        {
            c[k] = (w0 * corner[0][k]) + (w1 * corner[1][k]) + (w2 * corner[2][k]) + (w3 * corner[3][k]);
        }

        return c;
    }

    // Coons surface: the four boundary cubics are p1..p4 (t=0), p4..p7 (s=1),
    // p10..p7 (t=1), p1..p10 (s=0). S = (1-t)C_t0 + t C_t1 + (1-s)C_s0 + s C_s1
    // minus the bilinear blend of the four corners (§8.7.4.5.7).
    private static (double X, double Y) CoonsPoint((double X, double Y)[] p, double s, double t)
    {
        (double X, double Y) ct0 = Cubic(p[0], p[1], p[2], p[3], s);
        (double X, double Y) ct1 = Cubic(p[9], p[8], p[7], p[6], s);
        (double X, double Y) cs0 = Cubic(p[0], p[11], p[10], p[9], t);
        (double X, double Y) cs1 = Cubic(p[3], p[4], p[5], p[6], t);
        double bx = ((1 - s) * (1 - t) * p[0].X) + (s * (1 - t) * p[3].X) + (s * t * p[6].X) + ((1 - s) * t * p[9].X);
        double by = ((1 - s) * (1 - t) * p[0].Y) + (s * (1 - t) * p[3].Y) + (s * t * p[6].Y) + ((1 - s) * t * p[9].Y);
        double x = (((1 - t) * ct0.X) + (t * ct1.X) + ((1 - s) * cs0.X) + (s * cs1.X)) - bx;
        double y = (((1 - t) * ct0.Y) + (t * ct1.Y) + ((1 - s) * cs0.Y) + (s * cs1.Y)) - by;
        return (x, y);
    }

    // Tensor-product patch: the 16 control points map to a 4x4 Bézier net
    // (§8.7.4.5.8, Figure 46); grid[i,j] runs t along i, s along j.
    private static (double X, double Y) TensorPoint((double X, double Y)[] p, double s, double t)
    {
        (double X, double Y)[,] grid =
        {
            { p[0], p[1], p[2], p[3] },
            { p[11], p[12], p[13], p[4] },
            { p[10], p[15], p[14], p[5] },
            { p[9], p[8], p[7], p[6] },
        };
        double x = 0, y = 0;
        for (int i = 0; i < 4; i++)
        {
            double bt = Bernstein3(i, t);
            for (int j = 0; j < 4; j++)
            {
                double w = bt * Bernstein3(j, s);
                x += w * grid[i, j].X;
                y += w * grid[i, j].Y;
            }
        }

        return (x, y);
    }

    private static (double X, double Y) Cubic((double X, double Y) p0, (double X, double Y) p1, (double X, double Y) p2, (double X, double Y) p3, double u)
    {
        double mu = 1 - u;
        double b0 = mu * mu * mu;
        double b1 = 3 * u * mu * mu;
        double b2 = 3 * u * u * mu;
        double b3 = u * u * u;
        return (
            (b0 * p0.X) + (b1 * p1.X) + (b2 * p2.X) + (b3 * p3.X),
            (b0 * p0.Y) + (b1 * p1.Y) + (b2 * p2.Y) + (b3 * p3.Y));
    }

    private static double Bernstein3(int i, double u)
    {
        double mu = 1 - u;
        return i switch
        {
            0 => mu * mu * mu,
            1 => 3 * u * mu * mu,
            2 => 3 * u * u * mu,
            _ => u * u * u,
        };
    }

    private static List<MeshElement>? ParseWith(byte[] data, MeshLayout layout, bool align)
    {
        BitReader reader = new BitReader(data);
        return layout.Type switch
        {
            4 => ParseFreeForm(reader, layout, align),
            5 => ParseLattice(reader, layout, align),
            _ => ParsePatches(reader, layout, align),
        };
    }

    private static List<MeshElement>? ParseFreeForm(BitReader reader, MeshLayout layout, bool align)
    {
        List<MeshElement> triangles = new List<MeshElement>();
        List<((ulong X, ulong Y) P, ulong[] C)> pending = new List<((ulong X, ulong Y) P, ulong[] C)>();
        ((ulong X, ulong Y) P, ulong[] C) va = default, vb = default, vc = default;
        bool haveTriangle = false;
        int vertexBits = layout.BitsPerFlag + (2 * layout.BitsPerCoordinate) + (layout.Components * layout.BitsPerComponent);
        while (reader.Remaining(vertexBits, align))
        {
            ulong flag = reader.Read(layout.BitsPerFlag);
            ((ulong X, ulong Y) P, ulong[] C) vertex = ReadVertex(reader, layout);
            if (align)
            {
                reader.Align();
            }

            if (pending.Count == 0)
            {
                if (flag == 0)
                {
                    pending.Add(vertex);
                    continue;
                }

                if (flag > 2 || !haveTriangle)
                {
                    return null;
                }

                ((ulong X, ulong Y) P, ulong[] C) first = flag == 1 ? vb : va;
                va = first;
                vb = vc;
                vc = vertex;
                triangles.Add(Triangle3(va, vb, vc));
                continue;
            }

            pending.Add(vertex);
            if (pending.Count == 3)
            {
                va = pending[0];
                vb = pending[1];
                vc = pending[2];
                haveTriangle = true;
                pending.Clear();
                triangles.Add(Triangle3(va, vb, vc));
            }
        }

        return pending.Count == 0 && reader.AtEnd(align) ? triangles : null;
    }

    private static List<MeshElement>? ParseLattice(BitReader reader, MeshLayout layout, bool align)
    {
        int vertexBits = (2 * layout.BitsPerCoordinate) + (layout.Components * layout.BitsPerComponent);
        List<((ulong X, ulong Y) P, ulong[] C)> vertices = new List<((ulong X, ulong Y) P, ulong[] C)>();
        while (reader.Remaining(vertexBits, align))
        {
            vertices.Add(ReadVertex(reader, layout));
            if (align)
            {
                reader.Align();
            }
        }

        int perRow = layout.VerticesPerRow;
        if (!reader.AtEnd(align) || vertices.Count % perRow != 0 || vertices.Count < 2 * perRow)
        {
            return null;
        }

        int rows = vertices.Count / perRow;
        List<MeshElement> triangles = new List<MeshElement>();
        for (int r = 0; r + 1 < rows; r++)
        {
            for (int c = 0; c + 1 < perRow; c++)
            {
                ((ulong X, ulong Y) P, ulong[] C) a = vertices[(r * perRow) + c];
                ((ulong X, ulong Y) P, ulong[] C) b = vertices[(r * perRow) + c + 1];
                ((ulong X, ulong Y) P, ulong[] C) d = vertices[((r + 1) * perRow) + c];
                ((ulong X, ulong Y) P, ulong[] C) e = vertices[((r + 1) * perRow) + c + 1];
                triangles.Add(Triangle3(a, b, d));
                triangles.Add(Triangle3(b, e, d));
            }
        }

        return triangles;
    }

    // Coons (12 control points) and tensor-product (16) patches. A patch with
    // flag 1, 2 or 3 shares an edge (four points, two colours) with the previous
    // patch, in boundary record order (§8.7.4.5.7, Table 86).
    private static List<MeshElement>? ParsePatches(BitReader reader, MeshLayout layout, bool align)
    {
        int pointCount = layout.Type == 6 ? 12 : 16;
        List<MeshElement> patches = new List<MeshElement>();
        MeshElement? previous = null;
        int minBits = layout.BitsPerFlag + (8 * 2 * layout.BitsPerCoordinate) + (2 * layout.Components * layout.BitsPerComponent);
        while (reader.Remaining(minBits, align))
        {
            ulong flag = reader.Read(layout.BitsPerFlag);
            if (flag > 3 || (flag != 0 && previous is null))
            {
                return null;
            }

            List<(ulong X, ulong Y)> points = new List<(ulong X, ulong Y)>();
            List<ulong[]> colors = new List<ulong[]>();
            int explicitPoints = flag == 0 ? pointCount : pointCount - 4;
            int explicitColors = flag == 0 ? 4 : 2;
            if (flag != 0)
            {
                int[] shared = flag switch
                {
                    1 => new[] { 3, 4, 5, 6 },
                    2 => new[] { 6, 7, 8, 9 },
                    _ => new[] { 9, 10, 11, 0 },
                };
                int[] sharedColors = flag switch
                {
                    1 => new[] { 1, 2 },
                    2 => new[] { 2, 3 },
                    _ => new[] { 3, 0 },
                };
                MeshElement prev = previous!.Value;
                foreach (int i in shared)
                {
                    points.Add(prev.Points[i]);
                }

                foreach (int i in sharedColors)
                {
                    colors.Add(prev.Colors[i]);
                }
            }

            int needed = (explicitPoints * 2 * layout.BitsPerCoordinate) + (explicitColors * layout.Components * layout.BitsPerComponent);
            if (!reader.Has(needed))
            {
                return null;
            }

            for (int i = 0; i < explicitPoints; i++)
            {
                ulong x = reader.Read(layout.BitsPerCoordinate);
                ulong y = reader.Read(layout.BitsPerCoordinate);
                points.Add((x, y));
            }

            for (int i = 0; i < explicitColors; i++)
            {
                colors.Add(ReadColor(reader, layout));
            }

            if (align)
            {
                reader.Align();
            }

            MeshElement patch = new MeshElement(points, colors);
            patches.Add(patch);
            previous = patch;
        }

        return reader.AtEnd(align) ? patches : null;
    }

    private static ((ulong X, ulong Y) P, ulong[] C) ReadVertex(BitReader reader, MeshLayout layout)
    {
        ulong x = reader.Read(layout.BitsPerCoordinate);
        ulong y = reader.Read(layout.BitsPerCoordinate);
        return ((x, y), ReadColor(reader, layout));
    }

    private static ulong[] ReadColor(BitReader reader, MeshLayout layout)
    {
        ulong[] color = new ulong[layout.Components];
        for (int i = 0; i < color.Length; i++)
        {
            color[i] = reader.Read(layout.BitsPerComponent);
        }

        return color;
    }

    private static MeshElement Triangle3(
        ((ulong X, ulong Y) P, ulong[] C) a, ((ulong X, ulong Y) P, ulong[] C) b, ((ulong X, ulong Y) P, ulong[] C) c)
    {
        return new MeshElement(
            new List<(ulong X, ulong Y)> { a.P, b.P, c.P },
            new List<ulong[]> { a.C, b.C, c.C });
    }

    private static bool SameElements(List<MeshElement> a, List<MeshElement> b)
    {
        if (a.Count != b.Count)
        {
            return false;
        }

        for (int i = 0; i < a.Count; i++)
        {
            if (a[i].Points.Count != b[i].Points.Count || a[i].Colors.Count != b[i].Colors.Count)
            {
                return false;
            }

            for (int p = 0; p < a[i].Points.Count; p++)
            {
                if (a[i].Points[p] != b[i].Points[p])
                {
                    return false;
                }
            }

            for (int c = 0; c < a[i].Colors.Count; c++)
            {
                if (!a[i].Colors[c].AsSpan().SequenceEqual(b[i].Colors[c]))
                {
                    return false;
                }
            }
        }

        return true;
    }

    // Reads big-endian bit fields, optionally re-aligning to a byte boundary after
    // each record (PDF allows either; the two readings must agree, see ParseRaw).
    private sealed class BitReader
    {
        private readonly byte[] _data;
        private long _bit;

        internal BitReader(byte[] data)
        {
            _data = data;
        }

        private long TotalBits => (long)_data.Length * 8;

        internal bool Remaining(int recordBits, bool align)
        {
            long left = TotalBits - _bit;
            return align ? left >= recordBits : left >= recordBits && left >= 8;
        }

        internal bool Has(int bits) => TotalBits - _bit >= bits;

        internal bool AtEnd(bool align)
        {
            long left = TotalBits - _bit;
            return align ? left == 0 : left < 8;
        }

        internal ulong Read(int bits)
        {
            if (TotalBits - _bit < bits)
            {
                throw new ContentException("Mesh data ends inside a record.");
            }

            ulong value = 0;
            for (int i = 0; i < bits; i++)
            {
                int bit = (_data[_bit >> 3] >> (7 - (int)(_bit & 7))) & 1;
                value = (value << 1) | (uint)bit;
                _bit++;
            }

            return value;
        }

        internal void Align()
        {
            _bit = (_bit + 7) & ~7L;
        }
    }
}
