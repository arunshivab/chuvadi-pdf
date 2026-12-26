// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.800 §G.1 / §5.? — inverse DC level shifting. Unsigned
//        components are shifted back up by 2^(bitDepth-1) after the inverse
//        transform; signed components are not shifted. Both are clamped to the
//        component's representable range.
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 5

using System;

namespace Chuvadi.Pdf.Codecs.Jpeg2000;

/// <summary>
/// Inverse DC level shifting and range clamping (ITU-T T.800 §G.1). Applied to
/// reconstructed samples before they become image pixels.
/// </summary>
internal static class LevelShift
{
    /// <summary>
    /// Reverses the level shift for an unsigned component: adds 2^(bitDepth-1)
    /// and clamps to [0, 2^bitDepth − 1].
    /// </summary>
    /// <param name="sample">The reconstructed sample.</param>
    /// <param name="bitDepth">The component bit depth (1-31).</param>
    /// <returns>The clamped, shifted sample.</returns>
    internal static int InverseUnsigned(int sample, int bitDepth)
    {
        if (bitDepth < 1 || bitDepth > 31)
        {
            throw new ArgumentOutOfRangeException(nameof(bitDepth), "Bit depth must be 1-31.");
        }

        int shifted = sample + (1 << (bitDepth - 1));
        int max = (1 << bitDepth) - 1;
        if (shifted < 0)
        {
            return 0;
        }

        return shifted > max ? max : shifted;
    }

    /// <summary>
    /// Clamps a signed component sample to [−2^(bitDepth-1), 2^(bitDepth-1) − 1]
    /// (signed components are not level shifted).
    /// </summary>
    /// <param name="sample">The reconstructed sample.</param>
    /// <param name="bitDepth">The component bit depth (1-31).</param>
    /// <returns>The clamped sample.</returns>
    internal static int ClampSigned(int sample, int bitDepth)
    {
        if (bitDepth < 1 || bitDepth > 31)
        {
            throw new ArgumentOutOfRangeException(nameof(bitDepth), "Bit depth must be 1-31.");
        }

        int limit = 1 << (bitDepth - 1);
        if (sample < -limit)
        {
            return -limit;
        }

        return sample > limit - 1 ? limit - 1 : sample;
    }
}
