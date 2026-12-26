// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.800 §A.6.6 — POC (progression order change) marker segment.
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 13

namespace Chuvadi.Pdf.Codecs.Jpeg2000;

/// <summary>
/// One progression-order change from a POC marker segment (ITU-T T.800 §A.6.6):
/// the resolution / component / layer sub-range and the progression order that
/// governs the packets inside it. The packet stream is the concatenation of each
/// change's packets, in marker order.
/// </summary>
public sealed class ProgressionChange
{
    /// <summary>Resolution level index at which the change starts (inclusive, RSpoc).</summary>
    public int ResolutionStart { get; init; }

    /// <summary>Component index at which the change starts (inclusive, CSpoc).</summary>
    public int ComponentStart { get; init; }

    /// <summary>Layer index (exclusive) at which the change ends (LYEpoc).</summary>
    public int LayerEnd { get; init; }

    /// <summary>Resolution level index (exclusive) at which the change ends (REpoc).</summary>
    public int ResolutionEnd { get; init; }

    /// <summary>Component index (exclusive) at which the change ends (CEpoc; 0 is read as "all components").</summary>
    public int ComponentEnd { get; init; }

    /// <summary>The progression order for packets inside this change (Ppoc).</summary>
    public ProgressionOrder Progression { get; init; }
}
