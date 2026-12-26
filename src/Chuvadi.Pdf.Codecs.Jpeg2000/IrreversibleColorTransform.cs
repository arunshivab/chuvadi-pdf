// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.800 Annex G.3 — the irreversible component transform (ICT), the
//        floating-point YCbCr → RGB inverse used with the 9/7 wavelet (the BT.601
//        coefficients).
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 6

using System;

namespace Chuvadi.Pdf.Codecs.Jpeg2000;

/// <summary>
/// The inverse irreversible component transform (ITU-T T.800 Annex G.3): maps the
/// three transformed components (Y, Cb, Cr) back to R, G, B in place, in floating
/// point. Used when a lossy 3-component image carries the ICT.
/// </summary>
internal static class IrreversibleColorTransform
{
    private const double RcrFactor = 1.402;
    private const double GcbFactor = 0.344136;
    private const double GcrFactor = 0.714136;
    private const double BcbFactor = 1.772;

    /// <summary>
    /// Inverts the ICT in place over three equal-length component planes:
    /// <paramref name="component0"/> is Y on input and R on output,
    /// <paramref name="component1"/> is Cb then G, <paramref name="component2"/>
    /// is Cr then B.
    /// </summary>
    /// <param name="component0">Y in, R out.</param>
    /// <param name="component1">Cb in, G out.</param>
    /// <param name="component2">Cr in, B out.</param>
    internal static void Inverse(double[] component0, double[] component1, double[] component2)
    {
        ArgumentNullException.ThrowIfNull(component0);
        ArgumentNullException.ThrowIfNull(component1);
        ArgumentNullException.ThrowIfNull(component2);
        if (component1.Length != component0.Length || component2.Length != component0.Length)
        {
            throw new ArgumentException("ICT component planes must be the same length.", nameof(component1));
        }

        for (int i = 0; i < component0.Length; i++)
        {
            double y = component0[i];
            double cb = component1[i];
            double cr = component2[i];
            component0[i] = y + (RcrFactor * cr);
            component1[i] = y - (GcbFactor * cb) - (GcrFactor * cr);
            component2[i] = y + (BcbFactor * cb);
        }
    }
}
