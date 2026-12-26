// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.800 §B.10 — one code-block's contribution to a single packet.
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 4

namespace Chuvadi.Pdf.Codecs.Jpeg2000;

/// <summary>
/// One code-block's contribution to a single packet (quality layer): how many
/// new coding passes it adds and how many bytes of coded data those passes
/// occupy in the packet body.
/// </summary>
internal readonly struct Tier2Segment
{
    /// <summary>Creates a contribution record.</summary>
    /// <param name="layer">The quality layer (packet) this contribution belongs to.</param>
    /// <param name="newPasses">The number of new coding passes added in this packet.</param>
    /// <param name="dataLength">The byte length of this contribution in the packet body.</param>
    internal Tier2Segment(int layer, int newPasses, int dataLength)
    {
        Layer = layer;
        NewPasses = newPasses;
        DataLength = dataLength;
    }

    /// <summary>The quality layer (packet) this contribution belongs to.</summary>
    internal int Layer { get; }

    /// <summary>The number of new coding passes added in this packet.</summary>
    internal int NewPasses { get; }

    /// <summary>The byte length of this contribution in the packet body.</summary>
    internal int DataLength { get; }
}
