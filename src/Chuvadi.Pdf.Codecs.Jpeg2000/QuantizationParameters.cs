// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.800 §A.6.4 — QCD / §A.6.5 — QCC marker segments
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 1

using System.Collections.Generic;

namespace Chuvadi.Pdf.Codecs.Jpeg2000;

/// <summary>The quantization style (ITU-T T.800 Table A.28, Sqcd low 5 bits).</summary>
public enum QuantizationStyle
{
    /// <summary>No quantization (reversible 5/3): one exponent per subband.</summary>
    None = 0,

    /// <summary>Scalar derived: a single step size, derived for every subband.</summary>
    ScalarDerived = 1,

    /// <summary>Scalar expounded: an explicit step size per subband.</summary>
    ScalarExpounded = 2,
}

/// <summary>
/// The quantization from a QCD (default) or QCC (per-component) marker segment
/// (ITU-T T.800 §A.6.4–A.6.5): the style, guard bits, and the raw per-subband
/// step-size words (interpreted at the dequantisation stage in a later
/// checkpoint).
/// </summary>
public sealed class QuantizationParameters
{
    /// <summary>The quantization style.</summary>
    public QuantizationStyle Style { get; init; }

    /// <summary>Number of guard bits (0–7).</summary>
    public int GuardBits { get; init; }

    /// <summary>
    /// The raw step-size words: one byte each for <see cref="QuantizationStyle.None"/>
    /// (exponent in the high 5 bits), otherwise one 16-bit word each (5-bit
    /// exponent + 11-bit mantissa). Decoded at dequantisation.
    /// </summary>
    public IReadOnlyList<int> StepSizes { get; init; } = new List<int>();
}
