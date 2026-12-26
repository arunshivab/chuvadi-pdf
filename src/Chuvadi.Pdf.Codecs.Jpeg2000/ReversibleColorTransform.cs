// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.800 Annex G.2 — the reversible component transform (RCT), the
//        integer-exact inverse used with the 5/3 wavelet for lossless colour.
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 5

using System;

namespace Chuvadi.Pdf.Codecs.Jpeg2000;

/// <summary>
/// The inverse reversible component transform (ITU-T T.800 Annex G.2): maps the
/// three transformed components (Y, Cb = B − G, Cr = R − G) back to R, G, B
/// exactly, in place. Used when a lossless 3-component image carries the RCT.
/// </summary>
internal static class ReversibleColorTransform
{
    /// <summary>
    /// Inverts the RCT in place over three equal-length component planes:
    /// <paramref name="component0"/> is Y on input and R on output,
    /// <paramref name="component1"/> is Cb then G, <paramref name="component2"/>
    /// is Cr then B.
    /// </summary>
    /// <param name="component0">Y in, R out.</param>
    /// <param name="component1">Cb in, G out.</param>
    /// <param name="component2">Cr in, B out.</param>
    internal static void Inverse(int[] component0, int[] component1, int[] component2)
    {
        ArgumentNullException.ThrowIfNull(component0);
        ArgumentNullException.ThrowIfNull(component1);
        ArgumentNullException.ThrowIfNull(component2);
        if (component1.Length != component0.Length || component2.Length != component0.Length)
        {
            throw new ArgumentException("RCT component planes must be the same length.", nameof(component1));
        }

        for (int i = 0; i < component0.Length; i++)
        {
            int y = component0[i];
            int cb = component1[i];
            int cr = component2[i];
            int g = y - ((cb + cr) >> 2);
            component0[i] = cr + g;
            component1[i] = g;
            component2[i] = cb + g;
        }
    }
}
