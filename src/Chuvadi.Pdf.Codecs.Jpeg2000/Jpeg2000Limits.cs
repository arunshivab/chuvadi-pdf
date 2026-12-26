// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 1
// Memory/work bounds for untrusted codestreams — ON BY DEFAULT (Rule 6).

namespace Chuvadi.Pdf.Codecs.Jpeg2000;

/// <summary>
/// Bounds applied while parsing an untrusted JPEG 2000 codestream, so a tiny
/// header cannot force a huge allocation (a decompression bomb). All bounds are
/// enforced <em>before</em> any per-sample allocation; exceeding one throws
/// <see cref="Jpeg2000Exception"/> and the image is skipped (fail closed). The
/// defaults are generous for real documents and far below anything that would
/// exhaust memory.
/// </summary>
public sealed class Jpeg2000Limits
{
    /// <summary>The default bounds.</summary>
    public static Jpeg2000Limits Default { get; } = new Jpeg2000Limits();

    /// <summary>
    /// Maximum number of image samples (width × height × components) the decoder
    /// will accept. Default 268,435,456 (e.g. a 4-component ~8192×8192 image).
    /// </summary>
    public long MaxImageSamples { get; init; } = 256L * 1024 * 1024;

    /// <summary>Maximum image width or height in pixels. Default 65,536.</summary>
    public int MaxDimension { get; init; } = 65_536;

    /// <summary>Maximum number of components. Default 16,384 (the ITU-T T.800 ceiling); the total sample count is still bounded by <see cref="MaxImageSamples"/>.</summary>
    public int MaxComponents { get; init; } = 16_384;

    /// <summary>Maximum number of tiles (numXtiles × numYtiles). Default 1,048,576.</summary>
    public long MaxTiles { get; init; } = 1024L * 1024;

    /// <summary>Maximum tile-parts across the codestream. Default 65,536.</summary>
    public int MaxTileParts { get; init; } = 65_536;

    /// <summary>Maximum wavelet decomposition levels (T.800 allows 0–32). Default 32.</summary>
    public int MaxDecompositionLevels { get; init; } = 32;

    /// <summary>Maximum number of quality layers. Default 65,536.</summary>
    public int MaxLayers { get; init; } = 65_536;

    /// <summary>Maximum bit depth per component. Default 38 (T.800 permits up to 38).</summary>
    public int MaxBitDepth { get; init; } = 38;
}
