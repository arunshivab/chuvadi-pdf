// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.800 §B.9 — a precinct: the subbands whose code-blocks a single
//        packet carries at one resolution level.
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 4

using System;
using System.Collections.Generic;

namespace Chuvadi.Pdf.Codecs.Jpeg2000;

/// <summary>
/// A precinct at one resolution level: the ordered subbands whose code-blocks a
/// packet header walks (one band — LL — at resolution 0, otherwise HL, LH, HH).
/// </summary>
internal sealed class Tier2Precinct
{
    /// <summary>Creates a precinct over the given subbands, in packet-header order.</summary>
    /// <param name="subbands">The subbands this precinct's packets carry.</param>
    internal Tier2Precinct(IReadOnlyList<Tier2Subband> subbands)
    {
        Subbands = subbands ?? throw new ArgumentNullException(nameof(subbands));
    }

    /// <summary>The subbands, in the order a packet header visits them.</summary>
    internal IReadOnlyList<Tier2Subband> Subbands { get; }
}
