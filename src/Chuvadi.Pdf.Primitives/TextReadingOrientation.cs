// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §9.4.2 (text space, glyph advance). D-453 / #70.

using System;
using System.Collections.Generic;

namespace Chuvadi.Pdf.Primitives;

/// <summary>
/// The dominant reading orientation of a page's text, derived from the
/// direction its glyphs advance in page space. Text laid out with a rotated or
/// reversed writing direction — for example a page whose content is pre-flipped
/// to cancel its <c>/Rotate</c> — advances along something other than page +x,
/// so ordering runs by raw page X/Y reverses or scrambles the reading order.
/// This value supplies oriented sort keys so the same line-group / along-line
/// ordering reads correctly whatever the writing direction, while collapsing to
/// the raw page coordinates (and therefore leaving ordinary +x text unchanged)
/// for the standard orientation.
/// </summary>
public readonly struct TextReadingOrientation : IEquatable<TextReadingOrientation>
{
    private readonly double _ux;
    private readonly double _uy;

    private TextReadingOrientation(double ux, double uy)
    {
        _ux = ux;
        _uy = uy;
    }

    /// <summary>
    /// The standard orientation: glyphs advance along page +x and lines stack
    /// down the page. Its oriented keys equal the raw page coordinates, so
    /// ordering with it is identical to ordering by raw X / Y.
    /// </summary>
    public static TextReadingOrientation Standard { get; } = new(1.0, 0.0);

    /// <summary>
    /// True for the standard +x orientation, where <see cref="AlongKey"/> is the
    /// page X and <see cref="LineKey"/> is the negated page Y — i.e. reading
    /// order is unchanged from raw page coordinates.
    /// </summary>
    public bool IsStandard => _ux == 1.0 && _uy == 0.0;

    /// <summary>The unit writing direction in page space, snapped to a cardinal axis.</summary>
    public (double X, double Y) WritingDirection => (_ux, _uy);

    /// <summary>
    /// The coordinate of a page-space point measured along the writing direction.
    /// Within one line, a smaller value reads earlier.
    /// </summary>
    /// <param name="x">Page-space X.</param>
    /// <param name="y">Page-space Y.</param>
    /// <returns>The along-line coordinate.</returns>
    public double AlongKey(double x, double y) => (x * _ux) + (y * _uy);

    /// <summary>
    /// The coordinate of a page-space point measured across lines, perpendicular
    /// to the writing direction. An earlier line in reading order has a smaller
    /// value. For the standard orientation this is the negated page Y, so a
    /// higher point on the page (larger Y) reads earlier, as before.
    /// </summary>
    /// <param name="x">Page-space X.</param>
    /// <param name="y">Page-space Y.</param>
    /// <returns>The cross-line coordinate.</returns>
    public double LineKey(double x, double y) => (x * _uy) - (y * _ux);

    /// <summary>
    /// Detects the dominant orientation from weighted glyph-advance samples. Each
    /// sample is the page-space advance vector of a text run (its last glyph's
    /// end minus its first glyph's origin) with a weight (typically the glyph
    /// count). The weighted sum of the unit advance directions is snapped to the
    /// nearest cardinal axis (+x, +y, −x, −y). With no usable sample — every
    /// advance is degenerate — the result is <see cref="Standard"/>.
    /// </summary>
    /// <param name="samples">The advance-vector samples (dx, dy, weight).</param>
    /// <returns>The dominant reading orientation.</returns>
    public static TextReadingOrientation FromAdvances(IEnumerable<(double Dx, double Dy, double Weight)> samples)
    {
        ArgumentNullException.ThrowIfNull(samples);

        double sumX = 0.0;
        double sumY = 0.0;
        foreach ((double dx, double dy, double weight) in samples)
        {
            double length = Math.Sqrt((dx * dx) + (dy * dy));
            if (length < 1e-6 || weight <= 0.0)
            {
                continue;
            }

            double w = weight / length;
            sumX += dx * w;
            sumY += dy * w;
        }

        return Snap(sumX, sumY);
    }

    // Snaps an arbitrary direction to the nearest of the four cardinal axes by
    // largest dot product. A near-zero vector yields the standard orientation,
    // so a page with no measurable writing direction orders exactly as before.
    private static TextReadingOrientation Snap(double x, double y)
    {
        double length = Math.Sqrt((x * x) + (y * y));
        if (length < 1e-9)
        {
            return Standard;
        }

        double nx = x / length;
        double ny = y / length;
        (double X, double Y)[] cardinals = { (1.0, 0.0), (0.0, 1.0), (-1.0, 0.0), (0.0, -1.0) };
        double best = double.NegativeInfinity;
        (double X, double Y) chosen = (1.0, 0.0);
        foreach ((double cx, double cy) in cardinals)
        {
            double dot = (nx * cx) + (ny * cy);
            if (dot > best)
            {
                best = dot;
                chosen = (cx, cy);
            }
        }

        return new TextReadingOrientation(chosen.X, chosen.Y);
    }

    /// <summary>Indicates whether this orientation equals another.</summary>
    /// <param name="other">The orientation to compare with.</param>
    /// <returns>True when the writing directions match.</returns>
    public bool Equals(TextReadingOrientation other) => _ux == other._ux && _uy == other._uy;

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is TextReadingOrientation other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(_ux, _uy);

    /// <summary>Indicates whether two orientations are equal.</summary>
    /// <param name="left">The first orientation.</param>
    /// <param name="right">The second orientation.</param>
    /// <returns>True when they match.</returns>
    public static bool operator ==(TextReadingOrientation left, TextReadingOrientation right) => left.Equals(right);

    /// <summary>Indicates whether two orientations differ.</summary>
    /// <param name="left">The first orientation.</param>
    /// <param name="right">The second orientation.</param>
    /// <returns>True when they differ.</returns>
    public static bool operator !=(TextReadingOrientation left, TextReadingOrientation right) => !left.Equals(right);
}
