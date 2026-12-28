// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: Document operations — header/footer options.

using System.Collections.Generic;
using Chuvadi.Pdf.Encryption;
using Chuvadi.Pdf.Graphics;

namespace Chuvadi.Pdf.Operations;

/// <summary>
/// The left, centre, and right text segments of a header or footer band. Each
/// segment is an independent template (may contain tokens); a null segment is
/// omitted.
/// </summary>
public sealed class BandText
{
    /// <summary>Initialises a band with optional left/centre/right segments.</summary>
    /// <param name="left">Left-aligned segment template, or null.</param>
    /// <param name="center">Centre-aligned segment template, or null.</param>
    /// <param name="right">Right-aligned segment template, or null.</param>
    public BandText(string? left = null, string? center = null, string? right = null)
    {
        Left = left;
        Center = center;
        Right = right;
    }

    /// <summary>Gets the left-aligned segment template, or null.</summary>
    public string? Left { get; }

    /// <summary>Gets the centre-aligned segment template, or null.</summary>
    public string? Center { get; }

    /// <summary>Gets the right-aligned segment template, or null.</summary>
    public string? Right { get; }
}

/// <summary>
/// Options controlling header/footer content, geometry, and the content-fit
/// strategy. Header and footer are independent; either may be null.
/// </summary>
public sealed class HeaderFooterOptions
{
    /// <summary>Gets or initialises the header band, or null for no header.</summary>
    public BandText? Header { get; init; }

    /// <summary>Gets or initialises the footer band, or null for no footer.</summary>
    public BandText? Footer { get; init; }

    /// <summary>
    /// Gets or initialises the reserved header band height in points
    /// (used when <see cref="Fit"/> scales content). Default: 36.
    /// </summary>
    public double HeaderHeight { get; init; } = 36.0;

    /// <summary>
    /// Gets or initialises the reserved footer band height in points
    /// (used when <see cref="Fit"/> scales content). Default: 36.
    /// </summary>
    public double FooterHeight { get; init; } = 36.0;

    /// <summary>
    /// Gets or initialises the header baseline offset measured downward from the
    /// top of the reserved band, in points. Default: -24 (24 pt below the top).
    /// </summary>
    public double HeaderBaselineOffset { get; init; } = -24.0;

    /// <summary>
    /// Gets or initialises the footer baseline offset measured upward from the
    /// bottom of the page, in points. Default: 18.
    /// </summary>
    public double FooterBaselineOffset { get; init; } = 18.0;

    /// <summary>
    /// Gets or initialises the horizontal margin for left/right segments, in
    /// points. Default: 36.
    /// </summary>
    public double MarginX { get; init; } = 36.0;

    /// <summary>Gets or initialises the font size in points. Default: 9.</summary>
    public double FontSize { get; init; } = 9.0;

    /// <summary>Gets or initialises the text colour. Default: black.</summary>
    public ColorF Color { get; init; } = ColorF.Black;

    /// <summary>
    /// Gets or initialises the bytes of a TrueType/OpenType font to use as the
    /// primary face for the header/footer text, or null (the default) to use the
    /// LiPi Sans face for each script.
    /// </summary>
    /// <remarks>
    /// (Since 3.36.0, D-412) The text is shaped and subset-embedded through the
    /// shared mark-text composer. When supplied, this is the primary face for
    /// every code point it covers; the LiPi face covers the rest, with a Noto
    /// Emoji fallback. The header/footer text is always embedded.
    /// </remarks>
    public byte[]? FontData { get; init; }

    /// <summary>
    /// Gets or initialises a background fill drawn behind page content when a
    /// reflow strategy is used, or null for none.
    /// </summary>
    public ColorF? Background { get; init; }

    /// <summary>
    /// Gets or initialises how header/footer bands interact with existing
    /// content. Default: <see cref="PageContentFit.ReserveAndScale"/>.
    /// </summary>
    public PageContentFit Fit { get; init; } = PageContentFit.ReserveAndScale;

    /// <summary>
    /// Gets or initialises which pages receive the header/footer. Null means all
    /// pages; otherwise a zero-based page index set.
    /// </summary>
    public IReadOnlyList<int>? PageIndices { get; init; }

    /// <summary>
    /// Gets or initialises the source file path for the <c>{filename}</c> and
    /// <c>{filepath}</c> tokens, or null.
    /// </summary>
    public string? FilePath { get; init; }

    /// <summary>
    /// Gets or initialises the caller-supplied timestamp for the date/time
    /// tokens, or null.
    /// </summary>
    public System.DateTimeOffset? Timestamp { get; init; }

    /// <summary>
    /// Gets or initialises the running number for the <c>{number}</c> token, or
    /// null (the default) for none (3.38.0, D-1029). It sets the start value,
    /// zero padding, prefix, suffix, style (arabic, roman, letters) and whether
    /// the first page is numbered. <c>{page}</c> and <c>{total}</c> are not
    /// affected.
    /// </summary>
    /// <remarks>
    /// On a page the numbering skips (<see cref="StampNumbering.FirstPage"/>), the
    /// segments that use <c>{number}</c> are left out; the others are still
    /// drawn. The sequence counts every page of the document, including pages
    /// not in <see cref="PageIndices"/>. Without a numbering, <c>{number}</c>
    /// is replaced by nothing.
    /// </remarks>
    public StampNumbering? Numbering { get; init; }

    /// <summary>
    /// Gets or initialises whether the bands are placed on the page as a viewer
    /// shows it (3.34.0, D-335): inside the shown box (the CropBox intersected
    /// with the MediaBox) and upright after the page's <c>/Rotate</c>, so the
    /// header is at the top of what the reader sees. Default: false, the
    /// historical placement on the unrotated MediaBox. With this set,
    /// <see cref="HeaderFooter.ResolveSegments"/> gives positions in display
    /// space (see <see cref="Chuvadi.Pdf.Documents.PdfPage.GetDisplayTransform"/>).
    /// Since 3.38.0 <see cref="StampPipeline.AddHeaderFooter"/> honours it too.
    /// </summary>
    public bool PlaceInDisplaySpace { get; init; }

    /// <summary>
    /// Gets or initialises a lock captured from an encrypted source
    /// (<see cref="Chuvadi.Pdf.Documents.PdfDocument.CaptureEncryptionLock"/>) to
    /// keep its encryption on the output (3.37.0, D-421). Null (the default)
    /// writes the output unencrypted, as before.
    /// </summary>
    public SourceEncryptionLock? PreserveEncryption { get; init; }
}
