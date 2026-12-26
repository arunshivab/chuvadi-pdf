// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §8.7.4.5.5 (free-form triangle meshes, type 4),
//        §8.7.4.5.6 (lattice-form triangle meshes, type 5),
//        §8.7.4.5.7 (Coons patch meshes, type 6),
//        §8.7.4.5.8 (tensor-product patch meshes, type 7)
// PHASE: 3.22 — Scrub crop: mesh shadings keep only their in-box elements.
//        3.37 cp45b (D-464 / SH-C): the element parser is now the one shared
//        mesh parser, Chuvadi.Pdf.Content.PdfMeshShading.ParseRaw — the renderer
//        and this trimmer no longer carry separate copies. This trimmer still
//        owns the box test and the lossless byte-scrub re-encode.

using System;
using System.Collections.Generic;
using System.IO;
using Chuvadi.Pdf.Content;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;

namespace Chuvadi.Pdf.Operations;

/// <summary>
/// Trims a mesh shading (types 4 to 7) to the elements — triangles or
/// patches — that can paint inside the crop box. A mesh can carry a picture
/// in its vertex colours, so the elements wholly outside the box are removed
/// at the byte level, not merely clipped from view.
/// </summary>
/// <remarks>
/// <para>
/// Each kept element is re-encoded as a stand-alone record (flag 0), so
/// edge sharing with a removed neighbour is resolved. A lattice mesh (type 5)
/// is rewritten as a free-form triangle mesh (type 4) holding the kept cells'
/// triangles. Every field is written in whole bytes (flags 8 bits;
/// coordinates and colour components widened to 8, 16, 24 or 32 bits, with
/// the same <c>/Decode</c> ranges), so the result reads the same whether a
/// reader aligns records to byte boundaries or not.
/// </para>
/// <para>
/// An element is kept when the bounding box of its control points, mapped
/// to page space through any of the shading's uses, overlaps the crop box.
/// A mesh whose data cannot be parsed unambiguously is removed whole
/// (over-redaction in doubt, B15).
/// </para>
/// <para>
/// The element parse is <see cref="PdfMeshShading.ParseRaw"/>, the single mesh
/// parser shared with the renderer (D-464). This type reads the mesh's
/// <see cref="PdfMeshShading.MeshLayout"/> from the shading dictionary with its
/// own object resolver, then keeps and re-encodes the raw
/// <see cref="PdfMeshShading.MeshElement"/> values it returns.
/// </para>
/// </remarks>
internal static class MeshShadingTrimmer
{
    /// <summary>What trimming a shading produced.</summary>
    internal enum Outcome
    {
        /// <summary>Not a mesh shading, or every element can paint in the box.</summary>
        Unchanged,

        /// <summary>Some elements were removed; <c>trimmed</c> holds the result.</summary>
        Trimmed,
    }

    /// <summary>
    /// Trims <paramref name="shading"/> to the elements that can paint inside
    /// [x0,x1]x[y0,y1] (page space) under any of <paramref name="toPage"/>
    /// (shading space to page space).
    /// </summary>
    internal static Outcome Trim(
        PdfPrimitive shading, IReadOnlyList<Matrix3x3> toPage,
        double x0, double y0, double x1, double y1,
        IPdfObjectResolver resolver, out PdfStream? trimmed)
    {
        trimmed = null;
        if (resolver.Resolve(shading) is not PdfStream stream)
        {
            return Outcome.Unchanged;
        }

        PdfDictionary dict = stream.Dictionary;
        int type = IntOf(resolver, dict, "ShadingType");
        if (type is < 4 or > 7)
        {
            return Outcome.Unchanged;
        }

        if (toPage.Count == 0)
        {
            trimmed = Rebuild(dict, null, new List<PdfMeshShading.MeshElement>());
            return Outcome.Trimmed;
        }

        PdfMeshShading.MeshLayout? layout = ReadLayout(dict, type, resolver);
        IReadOnlyList<PdfMeshShading.MeshElement>? elements = null;
        if (layout is not null)
        {
            try
            {
                elements = PdfMeshShading.ParseRaw(ObjectImporter.DecodeStreamContent(stream), layout.Value);
            }
            catch (Exception)
            {
                elements = null;
            }
        }

        if (layout is null || elements is null)
        {
            // Unreadable: the whole mesh is removed (B15).
            trimmed = Rebuild(dict, null, new List<PdfMeshShading.MeshElement>());
            return Outcome.Trimmed;
        }

        List<PdfMeshShading.MeshElement> kept = new List<PdfMeshShading.MeshElement>(elements.Count);
        foreach (PdfMeshShading.MeshElement element in elements)
        {
            if (CanPaintInBox(element, layout.Value, toPage, x0, y0, x1, y1))
            {
                kept.Add(element);
            }
        }

        if (kept.Count == elements.Count)
        {
            return Outcome.Unchanged;
        }

        trimmed = Rebuild(dict, layout, kept);
        return Outcome.Trimmed;
    }

    private static PdfMeshShading.MeshLayout? ReadLayout(PdfDictionary dict, int type, IPdfObjectResolver resolver)
    {
        int components = dict.ContainsKey(PdfName.Intern("Function"))
            ? 1
            : ImageSampleCropper.ComponentsOf(
                resolver.Resolve(dict.GetAs<PdfPrimitive>(PdfName.Intern("ColorSpace")) ?? PdfNull.Value), resolver);

        double[] decode = Array.Empty<double>();
        if (components > 0
            && resolver.Resolve(dict.GetAs<PdfPrimitive>(PdfName.Intern("Decode")) ?? PdfNull.Value) is PdfArray decodeArray
            && decodeArray.Count >= 4 + (2 * components))
        {
            decode = new double[decodeArray.Count];
            for (int i = 0; i < decodeArray.Count; i++)
            {
                decode[i] = resolver.Resolve(decodeArray[i]) switch
                {
                    PdfInteger n => n.Value,
                    PdfReal r => r.Value,
                    _ => 0.0,
                };
            }
        }

        PdfMeshShading.MeshLayout layout = new PdfMeshShading.MeshLayout(
            type,
            IntOf(resolver, dict, "BitsPerCoordinate"),
            IntOf(resolver, dict, "BitsPerComponent"),
            IntOf(resolver, dict, "BitsPerFlag"),
            IntOf(resolver, dict, "VerticesPerRow"),
            components,
            decode);

        return layout.IsValid ? layout : null;
    }

    private static bool CanPaintInBox(
        PdfMeshShading.MeshElement element, PdfMeshShading.MeshLayout layout, IReadOnlyList<Matrix3x3> toPage,
        double x0, double y0, double x1, double y1)
    {
        double max = Math.Pow(2, layout.BitsPerCoordinate) - 1;
        foreach (Matrix3x3 m in toPage)
        {
            double minX = double.PositiveInfinity, minY = double.PositiveInfinity;
            double maxX = double.NegativeInfinity, maxY = double.NegativeInfinity;
            foreach ((ulong rx, ulong ry) in element.Points)
            {
                double sx = layout.Decode[0] + (rx * (layout.Decode[1] - layout.Decode[0]) / max);
                double sy = layout.Decode[2] + (ry * (layout.Decode[3] - layout.Decode[2]) / max);
                (double px, double py) = ScrubGeometry.Transform(m, sx, sy);
                minX = Math.Min(minX, px);
                minY = Math.Min(minY, py);
                maxX = Math.Max(maxX, px);
                maxY = Math.Max(maxY, py);
            }

            if (maxX > x0 && minX < x1 && maxY > y0 && minY < y1)
            {
                return true;
            }
        }

        return false;
    }

    // Writes the kept elements as stand-alone records (flag 0) in whole-byte
    // fields; a lattice becomes a free-form triangle mesh. A null layout
    // (unreadable data) or no kept element gives an empty mesh.
    private static PdfStream Rebuild(PdfDictionary dict, PdfMeshShading.MeshLayout? layout, IReadOnlyList<PdfMeshShading.MeshElement> kept)
    {
        PdfDictionary copy = new PdfDictionary();
        foreach (PdfName key in dict.Keys)
        {
            if (key.Value is "Filter" or "DecodeParms" or "Length" or "DL")
            {
                continue;
            }

            copy.Set(key, dict[key]);
        }

        byte[] data = Array.Empty<byte>();
        if (layout is not null && kept.Count > 0)
        {
            PdfMeshShading.MeshLayout l = layout.Value;
            int coordBits = WholeBytes(l.BitsPerCoordinate);
            int compBits = WholeBytes(l.BitsPerComponent);
            BitWriter writer = new BitWriter();
            foreach (PdfMeshShading.MeshElement element in kept)
            {
                if (l.Type is 4 or 5)
                {
                    for (int v = 0; v < 3; v++)
                    {
                        writer.Write(0, 8);
                        WritePoint(writer, element.Points[v], l.BitsPerCoordinate, coordBits);
                        WriteColor(writer, element.Colors[v], l.BitsPerComponent, compBits);
                    }
                }
                else
                {
                    writer.Write(0, 8);
                    foreach ((ulong X, ulong Y) point in element.Points)
                    {
                        WritePoint(writer, point, l.BitsPerCoordinate, coordBits);
                    }

                    foreach (ulong[] color in element.Colors)
                    {
                        WriteColor(writer, color, l.BitsPerComponent, compBits);
                    }
                }
            }

            data = writer.ToArray();
            copy.Set(PdfName.Intern("BitsPerCoordinate"), coordBits);
            copy.Set(PdfName.Intern("BitsPerComponent"), compBits);
            copy.Set(PdfName.Intern("BitsPerFlag"), 8);
            if (l.Type == 5)
            {
                copy.Set(PdfName.Intern("ShadingType"), 4);
                copy.Remove(PdfName.Intern("VerticesPerRow"));
            }
        }

        byte[] encoded = FlateEncode(data);
        copy.Set(PdfName.Filter, PdfName.Intern("FlateDecode"));
        copy.Set(PdfName.Length, encoded.Length);
        return new PdfStream(copy, encoded);
    }

    private static int WholeBytes(int bits) => bits <= 8 ? 8 : bits <= 16 ? 16 : bits <= 24 ? 24 : 32;

    private static void WritePoint(BitWriter writer, (ulong X, ulong Y) point, int fromBits, int toBits)
    {
        writer.Write(Widen(point.X, fromBits, toBits), toBits);
        writer.Write(Widen(point.Y, fromBits, toBits), toBits);
    }

    private static void WriteColor(BitWriter writer, ulong[] color, int fromBits, int toBits)
    {
        foreach (ulong c in color)
        {
            writer.Write(Widen(c, fromBits, toBits), toBits);
        }
    }

    // Rescales a raw value to a wider field with the same decoded value
    // (exact when the old maximum divides the new, as for 1, 2 and 4 bits
    // widened to 8; nearest otherwise).
    private static ulong Widen(ulong value, int fromBits, int toBits)
    {
        if (fromBits == toBits)
        {
            return value;
        }

        ulong fromMax = (1UL << fromBits) - 1;
        ulong toMax = (1UL << toBits) - 1;
        return (ulong)Math.Round((double)value * toMax / fromMax);
    }

    private static byte[] FlateEncode(byte[] data)
    {
        using MemoryStream ms = new MemoryStream();
        using (System.IO.Compression.ZLibStream zs =
            new System.IO.Compression.ZLibStream(ms, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true))
        {
            zs.Write(data, 0, data.Length);
        }

        return ms.ToArray();
    }

    private static int IntOf(IPdfObjectResolver resolver, PdfDictionary d, string key)
    {
        if (d.TryGetValue(PdfName.Intern(key), out PdfPrimitive? v))
        {
            PdfPrimitive r = resolver.Resolve(v);
            if (r is PdfInteger i)
            {
                return (int)i.Value;
            }
        }

        return 0;
    }

    private sealed class BitWriter
    {
        private readonly MemoryStream _out = new MemoryStream();

        // Every field written is a whole number of bytes.
        internal void Write(ulong value, int bits)
        {
            for (int shift = bits - 8; shift >= 0; shift -= 8)
            {
                _out.WriteByte((byte)(value >> shift));
            }
        }

        internal byte[] ToArray() => _out.ToArray();
    }
}
