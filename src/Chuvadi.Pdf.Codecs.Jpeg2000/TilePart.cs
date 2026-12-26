// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.800 §A.4.2 — SOT marker segment
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 1

using System.Collections.Generic;

namespace Chuvadi.Pdf.Codecs.Jpeg2000;

/// <summary>
/// One tile-part from an SOT marker segment (ITU-T T.800 §A.4.2): which tile it
/// belongs to, its position in that tile's sequence, and the byte range of its
/// packet data (between SOD and the next SOT/EOC). The data is not decoded in
/// this checkpoint.
/// </summary>
public sealed class TilePart
{
    /// <summary>Tile index (Isot), zero-based, in raster order over the tile grid.</summary>
    public int TileIndex { get; init; }

    /// <summary>Tile-part length in bytes (Psot) as declared by SOT, or 0 when "to EOC".</summary>
    public long DeclaredLength { get; init; }

    /// <summary>This tile-part's index within its tile (TPsot).</summary>
    public int TilePartIndex { get; init; }

    /// <summary>Number of tile-parts for this tile (TNsot), or 0 when not yet known.</summary>
    public int TilePartCount { get; init; }

    /// <summary>Offset of the tile-part's packet data (just after SOD) in the codestream.</summary>
    public int DataOffset { get; init; }

    /// <summary>Length of the tile-part's packet data in bytes.</summary>
    public int DataLength { get; init; }

    /// <summary>Per-tile coding-style override (COD in the tile-part header), or null.</summary>
    public CodingStyleParameters? CodingStyle { get; init; }

    /// <summary>Per-tile quantization override (QCD in the tile-part header), or null.</summary>
    public QuantizationParameters? Quantization { get; init; }

    /// <summary>Per-tile progression-order changes (POC in the tile-part header); empty when none.</summary>
    public IReadOnlyList<ProgressionChange> ProgressionChanges { get; init; } = new List<ProgressionChange>();

    /// <summary>Per-component ROI max-shift from RGN markers in the tile-part header (0 = none); empty when no tile RGN.</summary>
    public IReadOnlyList<int> ComponentRoiShifts { get; init; } = new List<int>();

    /// <summary>
    /// Packed packet-header bytes from this tile-part's PPT marker segments (Ippt,
    /// concatenated in Zppt order); empty when the packet headers are in-line in
    /// the bit-stream. When present, packet headers are read from here and only the
    /// packet bodies remain in the tile-part data (ITU-T T.800 §A.7.5).
    /// </summary>
    public IReadOnlyList<byte> PackedPacketHeaders { get; init; } = new List<byte>();
}
