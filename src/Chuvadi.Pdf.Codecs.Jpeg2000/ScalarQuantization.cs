// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.800 §E.1 — scalar dequantisation. The subband step size is
//        derived from the QCD/QCC exponent and mantissa and the subband's
//        nominal dynamic range; the quantised index is reconstructed with a
//        mid-point bias.
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 6

using System;

namespace Chuvadi.Pdf.Codecs.Jpeg2000;

/// <summary>
/// Scalar dequantisation for the irreversible (9/7) path (ITU-T T.800 §E.1).
/// <see cref="StepSize"/> derives a subband's quantisation step from its
/// exponent/mantissa and dynamic range; <see cref="Dequantize"/> reconstructs a
/// quantised index. The reversible (5/3) path uses no scaling and does not go
/// through here.
/// </summary>
internal static class ScalarQuantization
{
    /// <summary>
    /// Computes a subband step size Δ = 2^(dynamicRange − exponent) · (1 +
    /// mantissa / 2^11) (T.800 Equation E-3).
    /// </summary>
    /// <param name="exponent">The QCD/QCC exponent εb (0-31).</param>
    /// <param name="mantissa">The QCD/QCC mantissa μb (0-2047).</param>
    /// <param name="dynamicRange">The subband nominal dynamic range Rb (component depth + subband gain).</param>
    /// <returns>The quantisation step size Δb.</returns>
    internal static double StepSize(int exponent, int mantissa, int dynamicRange)
    {
        return Math.Pow(2.0, dynamicRange - exponent) * (1.0 + (mantissa / 2048.0));
    }

    /// <summary>
    /// Reconstructs a quantised coefficient index with a mid-point bias:
    /// 0 maps to 0, otherwise (index + sign·bias) · step.
    /// </summary>
    /// <param name="quantizedValue">The signed quantised index from Tier-1.</param>
    /// <param name="stepSize">The subband step size from <see cref="StepSize"/>.</param>
    /// <param name="reconstructionBias">The reconstruction bias in [0, 1) (0.5 is mid-point).</param>
    /// <returns>The dequantised coefficient.</returns>
    internal static double Dequantize(int quantizedValue, double stepSize, double reconstructionBias)
    {
        if (quantizedValue == 0)
        {
            return 0.0;
        }

        double bias = quantizedValue > 0 ? reconstructionBias : -reconstructionBias;
        return (quantizedValue + bias) * stepSize;
    }
}
