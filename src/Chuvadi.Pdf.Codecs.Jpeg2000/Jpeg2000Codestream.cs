// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 1

using System.Collections.Generic;

namespace Chuvadi.Pdf.Codecs.Jpeg2000;

/// <summary>
/// The parsed structure of a JPEG 2000 codestream main header plus its tile-part
/// index — everything needed to drive the decode, without the pixel stages
/// (entropy, wavelet, colour) which follow in later checkpoints.
/// </summary>
public sealed class Jpeg2000Codestream
{
    /// <summary>The image and tile geometry (SIZ).</summary>
    public required SizParameters Size { get; init; }

    /// <summary>The default coding style (COD).</summary>
    public required CodingStyleParameters DefaultCodingStyle { get; init; }

    /// <summary>The default quantization (QCD).</summary>
    public required QuantizationParameters DefaultQuantization { get; init; }

    /// <summary>
    /// Per-component coding-style overrides from main-header COC segments, indexed
    /// by component. An entry is null where no COC applies and the default COD
    /// governs that component. The list length equals the component count (it may
    /// be empty only when no SIZ component count was available).
    /// </summary>
    public IReadOnlyList<CodingStyleParameters?> ComponentCodingStyles { get; init; } = new List<CodingStyleParameters?>();

    /// <summary>
    /// Per-component quantization overrides from main-header QCC segments, indexed
    /// by component. An entry is null where no QCC applies and the default QCD
    /// governs that component. The list length equals the component count.
    /// </summary>
    public IReadOnlyList<QuantizationParameters?> ComponentQuantizations { get; init; } = new List<QuantizationParameters?>();

    /// <summary>Main-header progression-order changes (POC); empty when none. A tile-part's own POC overrides these for that tile.</summary>
    public IReadOnlyList<ProgressionChange> ProgressionChanges { get; init; } = new List<ProgressionChange>();

    /// <summary>Per-component ROI max-shift value from main-header RGN markers (0 = no ROI); indexed by component, empty when no RGN.</summary>
    public IReadOnlyList<int> ComponentRoiShifts { get; init; } = new List<int>();

    /// <summary>The tile-parts, in codestream order.</summary>
    public IReadOnlyList<TilePart> TileParts { get; init; } = new List<TilePart>();

    /// <summary>True when the codestream came wrapped in a JP2 file (box format).</summary>
    public bool FromJp2 { get; init; }
}
