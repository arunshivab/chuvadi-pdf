// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.800 Annex D.6 — selective arithmetic-coding bypass (lazy
//        coding). The significance and magnitude-refinement passes beyond the
//        fourth bit-plane read raw bits instead of MQ decisions.
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 18

namespace Chuvadi.Pdf.Codecs.Jpeg2000;

/// <summary>
/// A source of Tier-1 binary decisions. The MQ arithmetic decoder and the raw
/// (bypass) bit reader both implement it, so the coding passes can drive either
/// without knowing which is active.
/// </summary>
internal interface ITier1BitSource
{
    /// <summary>
    /// <see langword="true"/> for the raw (bypass) reader. In a raw pass the sign
    /// bit is taken directly from the stream, with no sign-context prediction, so
    /// the significance pass must not exclusive-OR it with the prediction bit.
    /// </summary>
    bool Raw { get; }

    /// <summary>
    /// Decodes one binary decision. The MQ implementation adapts the context at
    /// <paramref name="index"/>; the raw implementation returns the next stream
    /// bit and ignores the contexts.
    /// </summary>
    /// <param name="contexts">The context-state array (used only by the MQ decoder).</param>
    /// <param name="index">The context index (used only by the MQ decoder).</param>
    /// <returns>The decoded bit (0 or 1).</returns>
    int Decode(MqContext[] contexts, int index);
}
