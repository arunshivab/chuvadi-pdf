// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.800 §B.10 — per-code-block Tier-2 state across packets.
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 4

using System.Collections.Generic;

namespace Chuvadi.Pdf.Codecs.Jpeg2000;

/// <summary>
/// The Tier-2 state of one code-block, carried across the packets (layers) that
/// contribute to it: whether it has ever been included, its length-signalling
/// <c>Lblock</c> (which only grows), the zero-bit-plane count read at first
/// inclusion, and the list of per-packet contributions.
/// </summary>
internal sealed class Tier2CodeBlock
{
    /// <summary>Whether this code-block has been included in any packet so far.</summary>
    internal bool IncludedEver { get; set; }

    /// <summary>The length-signalling state; starts at 3 and only increases (T.800 §B.10.7).</summary>
    internal int Lblock { get; set; } = 3;

    /// <summary>The number of all-zero most-significant bit-planes, read at first inclusion.</summary>
    internal int ZeroBitPlanes { get; set; }

    /// <summary>The total coding passes accumulated across all packets.</summary>
    internal int TotalPasses { get; set; }

    /// <summary>The per-packet contributions, in packet order.</summary>
    internal List<Tier2Segment> Contributions { get; } = new List<Tier2Segment>();
}
