// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.38.0 (D-1029) — text stamp options.

using System;
using System.Collections.Generic;
using Chuvadi.Pdf.Graphics;

namespace Chuvadi.Pdf.Operations;

/// <summary>
/// Options for a single-line text stamp or page number: where it goes, how it
/// looks, how it is numbered, and whether it follows the page's rotation. Used by
/// <see cref="TextStamper"/> and <see cref="StampPipeline"/>.
/// </summary>
public sealed class TextStampOptions
{
    /// <summary>
    /// Gets or initialises where on the page the text sits. Default:
    /// <see cref="StampAnchor.BottomCenter"/>.
    /// </summary>
    public StampAnchor Anchor { get; init; } = StampAnchor.BottomCenter;

    /// <summary>Gets or initialises the horizontal inset from the page edge, in points. Default: 24.</summary>
    public double MarginX { get; init; } = 24.0;

    /// <summary>Gets or initialises the vertical inset from the page edge, in points. Default: 24.</summary>
    public double MarginY { get; init; } = 24.0;

    /// <summary>Gets or initialises the font size in points. Default: 9.</summary>
    public double FontSize { get; init; } = 9.0;

    /// <summary>Gets or initialises the text colour. Default: black.</summary>
    public ColorF Color { get; init; } = ColorF.Black;

    /// <summary>
    /// Gets or initialises the zero-based page indices to stamp, or null (the
    /// default) for every page.
    /// </summary>
    public IReadOnlyCollection<int>? PageIndices { get; init; }

    /// <summary>
    /// Gets or initialises the running number for the <c>{number}</c> token, or
    /// null (the default) for none. Pages it skips
    /// (<see cref="StampNumbering.FirstPage"/>) are not stamped, even when they
    /// are in <see cref="PageIndices"/>. The sequence counts every page of the
    /// document. Without a numbering, <c>{number}</c> is replaced by nothing.
    /// </summary>
    public StampNumbering? Numbering { get; init; }

    /// <summary>
    /// Gets or initialises whether the text is placed on the page as a viewer
    /// shows it: inside the shown box (the CropBox intersected with the MediaBox)
    /// and upright after the page's <c>/Rotate</c>, whether that is set on the page
    /// or inherited. Default: false, the placement on the unrotated MediaBox that
    /// the other overloads use.
    /// </summary>
    public bool PlaceInDisplaySpace { get; init; }

    /// <summary>
    /// Gets or initialises the source file path for the <c>{filename}</c> and
    /// <c>{filepath}</c> tokens, or null.
    /// </summary>
    public string? FilePath { get; init; }

    /// <summary>Gets or initialises the timestamp for the date/time tokens, or null.</summary>
    public DateTimeOffset? Timestamp { get; init; }

    /// <summary>
    /// Gets or initialises the bytes of a TrueType/OpenType font to use as the
    /// primary face (shaped and subset-embedded), or null (the default) to use the
    /// built-in face for each script. In a <see cref="StampPipeline"/>, null uses
    /// the pipeline's own font.
    /// </summary>
    public byte[]? FontData { get; init; }
}
