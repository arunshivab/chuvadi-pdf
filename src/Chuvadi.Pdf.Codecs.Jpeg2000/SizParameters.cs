// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.800 §A.5.1 — SIZ marker segment
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 1

using System.Collections.Generic;

namespace Chuvadi.Pdf.Codecs.Jpeg2000;

/// <summary>One component's sample descriptor from the SIZ segment.</summary>
public sealed class ComponentSize
{
    /// <summary>Bit depth of the component's samples (1–38).</summary>
    public int BitDepth { get; init; }

    /// <summary>Whether the component's samples are signed.</summary>
    public bool Signed { get; init; }

    /// <summary>Horizontal sub-sampling factor (XRsiz, ≥ 1).</summary>
    public int SubsampleX { get; init; }

    /// <summary>Vertical sub-sampling factor (YRsiz, ≥ 1).</summary>
    public int SubsampleY { get; init; }
}

/// <summary>
/// The image and tile geometry from the SIZ marker segment (ITU-T T.800 §A.5.1):
/// the reference-grid size and offset, the tile size and offset, and the
/// per-component bit depth, sign and sub-sampling.
/// </summary>
public sealed class SizParameters
{
    /// <summary>Capabilities (Rsiz). 0 = Part-1 full; profile bits select restricted profiles.</summary>
    public int Capabilities { get; init; }

    /// <summary>Reference grid width (Xsiz).</summary>
    public long GridWidth { get; init; }

    /// <summary>Reference grid height (Ysiz).</summary>
    public long GridHeight { get; init; }

    /// <summary>Horizontal image offset on the reference grid (XOsiz).</summary>
    public long ImageOffsetX { get; init; }

    /// <summary>Vertical image offset on the reference grid (YOsiz).</summary>
    public long ImageOffsetY { get; init; }

    /// <summary>Nominal tile width (XTsiz).</summary>
    public long TileWidth { get; init; }

    /// <summary>Nominal tile height (YTsiz).</summary>
    public long TileHeight { get; init; }

    /// <summary>Horizontal tile offset (XTOsiz).</summary>
    public long TileOffsetX { get; init; }

    /// <summary>Vertical tile offset (YTOsiz).</summary>
    public long TileOffsetY { get; init; }

    /// <summary>The components (Csiz entries), in order.</summary>
    public IReadOnlyList<ComponentSize> Components { get; init; } = new List<ComponentSize>();

    /// <summary>The image width in pixels (Xsiz − XOsiz).</summary>
    public long ImageWidth => GridWidth - ImageOffsetX;

    /// <summary>The image height in pixels (Ysiz − YOsiz).</summary>
    public long ImageHeight => GridHeight - ImageOffsetY;

    /// <summary>Number of tile columns (T.800 eq. B-5).</summary>
    public long TileColumns => (GridWidth - TileOffsetX + TileWidth - 1) / TileWidth;

    /// <summary>Number of tile rows (T.800 eq. B-6).</summary>
    public long TileRows => (GridHeight - TileOffsetY + TileHeight - 1) / TileHeight;
}
