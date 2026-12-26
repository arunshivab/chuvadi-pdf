// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.800 Annex C (= T.88 Annex E) — MQ arithmetic coder
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 2

namespace Chuvadi.Pdf.Codecs.Jpeg2000;

/// <summary>
/// One adaptive context state of the MQ arithmetic coder: the current index into
/// the probability-estimation state machine and the sense of the more-probable
/// symbol. EBCOT Tier-1 keeps an array of these, one per coding context.
/// </summary>
public struct MqContext
{
    /// <summary>The state-machine index (0–46) into the Qe table.</summary>
    public byte Index;

    /// <summary>The more-probable symbol (0 or 1).</summary>
    public byte Mps;

    /// <summary>Initialises a context to a starting index and MPS.</summary>
    /// <param name="index">The initial Qe-table index.</param>
    /// <param name="mps">The initial more-probable symbol.</param>
    public MqContext(byte index, byte mps)
    {
        Index = index;
        Mps = mps;
    }
}
