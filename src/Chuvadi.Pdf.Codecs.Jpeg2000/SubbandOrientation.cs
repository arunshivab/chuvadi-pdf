// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.800 Annex D — EBCOT Tier-1 context formation
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 3

namespace Chuvadi.Pdf.Codecs.Jpeg2000;

/// <summary>
/// The wavelet subband a code-block belongs to. The orientation selects the
/// zero-coding context assignment (ITU-T T.800 Table D.1): LL and LH use the
/// same assignment, HL swaps the roles of horizontal and vertical neighbours,
/// and HH keys off the diagonal.
/// </summary>
public enum SubbandOrientation
{
    /// <summary>The LL (approximation) band — only at the lowest resolution.</summary>
    LL = 0,

    /// <summary>The HL (horizontally high-pass) band.</summary>
    HL = 1,

    /// <summary>The LH (vertically high-pass) band.</summary>
    LH = 2,

    /// <summary>The HH (diagonally high-pass) band.</summary>
    HH = 3,
}
