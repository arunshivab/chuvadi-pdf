// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.800 §F — assembling decoded subband coefficients into the
//        Mallat resolution pyramid the inverse DWT consumes. Each subband is
//        written at its quadrant origin within the pyramid: LL at the origin,
//        and for resolution r the HL/LH/HH bands offset by the low-pass sizes.
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 8

using System;

namespace Chuvadi.Pdf.Codecs.Jpeg2000;

/// <summary>
/// Writes decoded subband coefficient blocks into the tile-component resolution
/// pyramid at their Mallat-layout positions, ready for the multi-level inverse
/// DWT. The pyramid rows are <c>fullWidth</c> wide; a band of size
/// <c>srcWidth × srcHeight</c> is written at (<c>destX</c>, <c>destY</c>).
/// </summary>
internal static class SubbandAssembler
{
    /// <summary>
    /// Copies a <paramref name="srcWidth"/> × <paramref name="srcHeight"/> band
    /// (row-major) into <paramref name="pyramid"/> (row stride
    /// <paramref name="fullWidth"/>) at (<paramref name="destX"/>,
    /// <paramref name="destY"/>).
    /// </summary>
    /// <param name="pyramid">The destination pyramid array.</param>
    /// <param name="fullWidth">The pyramid row width.</param>
    /// <param name="band">The source band coefficients, row-major.</param>
    /// <param name="srcWidth">The band width.</param>
    /// <param name="srcHeight">The band height.</param>
    /// <param name="destX">The destination column of the band's top-left.</param>
    /// <param name="destY">The destination row of the band's top-left.</param>
    internal static void WriteBlock(int[] pyramid, int fullWidth, int[] band, int srcWidth, int srcHeight, int destX, int destY)
    {
        ArgumentNullException.ThrowIfNull(pyramid);
        ArgumentNullException.ThrowIfNull(band);
        for (int y = 0; y < srcHeight; y++)
        {
            int destRow = (destY + y) * fullWidth;
            int srcRow = y * srcWidth;
            for (int x = 0; x < srcWidth; x++)
            {
                pyramid[destRow + destX + x] = band[srcRow + x];
            }
        }
    }

    /// <summary>
    /// Copies a <paramref name="srcWidth"/> × <paramref name="srcHeight"/>
    /// floating-point band (the irreversible path) into <paramref name="pyramid"/>
    /// at (<paramref name="destX"/>, <paramref name="destY"/>).
    /// </summary>
    /// <param name="pyramid">The destination pyramid array.</param>
    /// <param name="fullWidth">The pyramid row width.</param>
    /// <param name="band">The source band coefficients, row-major.</param>
    /// <param name="srcWidth">The band width.</param>
    /// <param name="srcHeight">The band height.</param>
    /// <param name="destX">The destination column of the band's top-left.</param>
    /// <param name="destY">The destination row of the band's top-left.</param>
    internal static void WriteBlock(double[] pyramid, int fullWidth, double[] band, int srcWidth, int srcHeight, int destX, int destY)
    {
        ArgumentNullException.ThrowIfNull(pyramid);
        ArgumentNullException.ThrowIfNull(band);
        for (int y = 0; y < srcHeight; y++)
        {
            int destRow = (destY + y) * fullWidth;
            int srcRow = y * srcWidth;
            for (int x = 0; x < srcWidth; x++)
            {
                pyramid[destRow + destX + x] = band[srcRow + x];
            }
        }
    }
}
