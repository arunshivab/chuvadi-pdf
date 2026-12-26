// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §8.7.4.5 — Shading dictionaries
//        Type 2 (axial / linear), Type 3 (radial)
// PHASE: Phase 2 — rendering conformance (shadings)
// Parses an axial or radial shading dictionary and evaluates its colour along
// the parametric axis via its /Function. Geometry (/Coords, /Domain, /Extend)
// is exposed for the renderers to place the gradient; colour resolution is
// shared so both the SVG and raster sinks agree on stop colours.

using System;
using System.Globalization;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;

namespace Chuvadi.Pdf.Content;

/// <summary>
/// An axial (Type 2) or radial (Type 3) shading (PDF 32000-1:2008 §8.7.4.5).
/// Use <see cref="Parse(Chuvadi.Pdf.Primitives.PdfPrimitive, Chuvadi.Pdf.Objects.PdfObjectStore)"/> to build one from a shading dictionary, then read
/// <see cref="Coords"/> for geometry and <see cref="EvaluateRgb"/> for the
/// colour at a normalised position along the axis.
/// </summary>
public sealed class PdfShading
{
    // ── 3.36.0 binary-compatibility overloads (D-535, P-1) ──────────────
    /// <summary>Binary-compatibility overload for 3.36.0 callers; forwards to the 3.37.0 signature with its defaults (D-535, P-1).</summary>
    public static PdfShading Parse(PdfPrimitive shading, PdfObjectStore objects) => Parse(shading, objects, null);

    private readonly PdfFunction _function;
    private readonly int _componentCount;

    // 3.37.0 (#61): the colour space through which a 4-component (CMYK) stop
    // colour is converted — the shading's own ICCBased /N 4 profile, or the
    // document CMYK output intent for a DeviceCMYK shading. Null for the naive
    // path (non-CMYK shadings, or CMYK with no profile).
    private readonly ResolvedColorSpace? _cmykConverter;

    // H-6 (D-490): the shading's resolved colour space, so Separation, DeviceN,
    // Lab, CalGray and CalRGB stops convert through it rather than by component
    // count.
    private readonly ResolvedColorSpace? _resolvedColorSpace;

    private PdfShading(
        int shadingType,
        double[] coords,
        double domainStart,
        double domainEnd,
        bool extendStart,
        bool extendEnd,
        PdfFunction function,
        PdfPrimitive? colorSpace,
        ResolvedColorSpace? cmykConverter,
        ResolvedColorSpace? resolvedColorSpace)
    {
        ShadingType = shadingType;
        Coords = coords;
        DomainStart = domainStart;
        DomainEnd = domainEnd;
        ExtendStart = extendStart;
        ExtendEnd = extendEnd;
        _function = function;
        _componentCount = function.OutputCount;
        ColorSpace = colorSpace;
        _cmykConverter = cmykConverter;
        _resolvedColorSpace = resolvedColorSpace;
    }

    /// <summary>The shading type: 2 (axial) or 3 (radial).</summary>
    public int ShadingType { get; }

    /// <summary>
    /// Axis geometry. Axial: [x0, y0, x1, y1]. Radial: [x0, y0, r0, x1, y1, r1].
    /// </summary>
    public double[] Coords { get; }

    /// <summary>Lower bound of the parametric domain (default 0).</summary>
    public double DomainStart { get; }

    /// <summary>Upper bound of the parametric domain (default 1).</summary>
    public double DomainEnd { get; }

    /// <summary>Whether the shading extends beyond the start of the axis.</summary>
    public bool ExtendStart { get; }

    /// <summary>Whether the shading extends beyond the end of the axis.</summary>
    public bool ExtendEnd { get; }

    /// <summary>The raw /ColorSpace entry, or null when absent.</summary>
    public PdfPrimitive? ColorSpace { get; }

    /// <summary>True for an axial (linear) shading.</summary>
    public bool IsAxial => ShadingType == 2;

    /// <summary>True for a radial shading.</summary>
    public bool IsRadial => ShadingType == 3;

    // A number entry; anything else makes the shading unusable (skipped by
    // the renderers) rather than an invalid-cast failure of the whole page.
    private static double Number(PdfPrimitive value) =>
        value is PdfInteger or PdfReal
            ? PdfReal.ToDouble(value)
            : throw new ContentException("Shading entry is not a number.");

    /// <summary>
    /// Parses an axial or radial shading dictionary (or shading stream, whose
    /// dictionary is used).
    /// </summary>
    /// <param name="shading">The shading object or reference.</param>
    /// <param name="objects">The object store for resolving references.</param>
    /// <param name="cmykOutputIntent">
    /// The document's CMYK output-intent space, used to convert a DeviceCMYK
    /// shading's stop colours through a profile (3.37.0, #61); null keeps the naive
    /// path. An ICCBased /N 4 shading always converts through its own profile.
    /// </param>
    /// <returns>The parsed shading.</returns>
    /// <exception cref="ContentException">
    /// Thrown for an unsupported shading type or a malformed dictionary.
    /// </exception>
    public static PdfShading Parse(PdfPrimitive shading, PdfObjectStore objects, ResolvedColorSpace? cmykOutputIntent = null)
    {
        ArgumentNullException.ThrowIfNull(shading);
        ArgumentNullException.ThrowIfNull(objects);

        PdfPrimitive resolved = objects.Resolve(shading);
        PdfDictionary dict = (resolved as PdfStream)?.Dictionary
            ?? resolved as PdfDictionary
            ?? throw new ContentException("Shading object is not a dictionary or stream.");

        int shadingType = (int)dict.GetNumber(PdfName.Intern("ShadingType"), -1);
        if (shadingType != 2 && shadingType != 3)
        {
            throw new ContentException(
                "Unsupported /ShadingType " +
                shadingType.ToString(CultureInfo.InvariantCulture) +
                " (only axial 2 and radial 3 are supported).");
        }

        if (!dict.TryGetValue(PdfName.Intern("Coords"), out PdfPrimitive? coordsValue) ||
            objects.Resolve(coordsValue) is not PdfArray coordsArray)
        {
            throw new ContentException("Shading is missing the required /Coords array.");
        }

        int expected = shadingType == 2 ? 4 : 6;
        if (coordsArray.Count < expected)
        {
            throw new ContentException("Shading /Coords has too few entries for its type.");
        }

        double[] coords = new double[expected];
        for (int i = 0; i < expected; i++)
        {
            coords[i] = Number(objects.Resolve(coordsArray[i]));
        }

        double domainStart = 0.0;
        double domainEnd = 1.0;
        if (dict.TryGetValue(PdfName.Intern("Domain"), out PdfPrimitive? domainValue) &&
            objects.Resolve(domainValue) is PdfArray domain && domain.Count >= 2)
        {
            domainStart = Number(objects.Resolve(domain[0]));
            domainEnd = Number(objects.Resolve(domain[1]));
        }

        bool extendStart = false;
        bool extendEnd = false;
        if (dict.TryGetValue(PdfName.Intern("Extend"), out PdfPrimitive? extendValue) &&
            objects.Resolve(extendValue) is PdfArray extend && extend.Count >= 2)
        {
            extendStart = extend.GetAs<PdfBoolean>(0)?.Value ?? false;
            extendEnd = extend.GetAs<PdfBoolean>(1)?.Value ?? false;
        }

        if (!dict.TryGetValue(PdfName.Intern("Function"), out PdfPrimitive? functionObject))
        {
            throw new ContentException("Axial/radial shading is missing the required /Function.");
        }
        PdfFunction function = PdfFunction.Parse(functionObject, objects);

        PdfPrimitive? colorSpace = dict.TryGetValue(PdfName.Intern("ColorSpace"), out PdfPrimitive? cs)
            ? objects.Resolve(cs)
            : null;

        // #61: pick the CMYK→RGB converter for 4-component stop colours — the
        // shading's own ICCBased /N 4 profile, or the document output intent for a
        // DeviceCMYK shading; null (naive) otherwise.
        ResolvedColorSpace? resolvedColorSpace = colorSpace is not null ? ResolvedColorSpace.Parse(colorSpace, objects) : null;
        ResolvedColorSpace? cmykConverter = ResolvedColorSpace.CmykConverter(resolvedColorSpace, cmykOutputIntent);

        return new PdfShading(
            shadingType, coords, domainStart, domainEnd, extendStart, extendEnd, function, colorSpace, cmykConverter, resolvedColorSpace);
    }

    /// <summary>
    /// Evaluates the shading colour at a normalised axis position
    /// <paramref name="s"/> in [0, 1], which is mapped onto the parametric
    /// domain before the /Function is applied.
    /// </summary>
    /// <param name="s">Normalised position along the axis, clamped to [0, 1].</param>
    /// <returns>The colour components in the shading's colour space.</returns>
    public double[] EvaluateColor(double s)
    {
        if (s < 0.0)
        {
            s = 0.0;
        }
        else if (s > 1.0)
        {
            s = 1.0;
        }

        double t = DomainStart + (s * (DomainEnd - DomainStart));
        return _function.Evaluate(new double[] { t });
    }

    /// <summary>
    /// Evaluates the shading colour at a normalised axis position and converts
    /// it to sRGB. Device gray (1), RGB (3), and CMYK (4) component counts are
    /// converted directly; other counts are mapped to gray or truncated to RGB.
    /// </summary>
    /// <param name="s">Normalised position along the axis, clamped to [0, 1].</param>
    /// <returns>Red, green, and blue each in [0, 1].</returns>
    public (double R, double G, double B) EvaluateRgb(double s)
    {
        double[] c = EvaluateColor(s);
        return ToRgb(c);
    }

    /// <summary>
    /// Converts colour components in the shading's colour space to sRGB by
    /// component count: 1 = gray, 3 = RGB, 4 = CMYK.
    /// </summary>
    /// <param name="components">The colour components, each in [0, 1].</param>
    /// <returns>Red, green, and blue each in [0, 1].</returns>
    public (double R, double G, double B) ToRgb(double[] components)
    {
        ArgumentNullException.ThrowIfNull(components);

        int n = _componentCount;

        // H-6 (D-490): Separation, DeviceN, Lab, CalGray and CalRGB stops convert
        // through the shading's actual colour space (its tint transform or CIE
        // conversion), not by component count — a red spot-colour gradient was
        // rendered as an inverted gray ramp. Device and ICC spaces keep the
        // fast/output-intent-aware paths below.
        if (_resolvedColorSpace is ResolvedColorSpace space
            && space.Kind is ResolvedColorSpace.Family.Separation
                or ResolvedColorSpace.Family.DeviceN
                or ResolvedColorSpace.Family.Lab
                or ResolvedColorSpace.Family.CalGray
                or ResolvedColorSpace.Family.CalRgb)
        {
            double[] rgb = space.ToRgb(components);
            if (rgb.Length >= 3)
            {
                return (Clamp01(rgb[0]), Clamp01(rgb[1]), Clamp01(rgb[2]));
            }
        }

        if (n == 1 && components.Length >= 1)
        {
            double g = Clamp01(components[0]);
            return (g, g, g);
        }

        if (n == 3 && components.Length >= 3)
        {
            return (Clamp01(components[0]), Clamp01(components[1]), Clamp01(components[2]));
        }

        if (n == 4 && components.Length >= 4)
        {
            // #61: convert through the ICC CMYK converter (the shading's own
            // ICCBased profile, or the document CMYK output intent) when present,
            // so CMYK stop colours match CMYK images and fills. Both render sinks
            // call this same path, so they stay consistent.
            if (_cmykConverter is not null)
            {
                double[] rgb = _cmykConverter.ToRgb(components);
                if (rgb.Length >= 3)
                {
                    return (rgb[0], rgb[1], rgb[2]);
                }
            }

            // Standard naive CMYK -> RGB (components in [0,1]).
            double c = Clamp01(components[0]);
            double m = Clamp01(components[1]);
            double y = Clamp01(components[2]);
            double k = Clamp01(components[3]);
            return ((1.0 - c) * (1.0 - k), (1.0 - m) * (1.0 - k), (1.0 - y) * (1.0 - k));
        }

        // Fallback: gray from the first component, or black.
        double v = components.Length > 0 ? Clamp01(components[0]) : 0.0;
        return (v, v, v);
    }

    private static double Clamp01(double value)
    {
        if (value < 0.0)
        {
            return 0.0;
        }
        if (value > 1.0)
        {
            return 1.0;
        }
        return value;
    }
}
