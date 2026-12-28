// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §8.10.1, §9.4 (text), §11.6.4.4 (/ca)
// PHASE: Document operations — positioned text stamp (page numbers, footers).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Chuvadi.Pdf.Authoring;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Encryption;
using Chuvadi.Pdf.Graphics;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;

namespace Chuvadi.Pdf.Operations;

/// <summary>
/// Draws a single line of text at one of twelve anchor positions on selected
/// pages, with template-token substitution (page numbers in several styles,
/// file name/path, caller-supplied date/time, literal text). The stamp is an
/// overlay: existing content is not moved. For running headers/footers that
/// reserve space and reflow content, use <see cref="HeaderFooter"/>.
/// PDF 32000-1:2008 §9.4 — text; §8.10.1 — form XObjects.
/// </summary>
public static class TextStamper
{
    // ── 3.36.0 binary-compatibility overloads (D-535, P-1) ──────────────
    /// <summary>Binary-compatibility overload for 3.36.0 callers; forwards to the 3.37.0 signature with its defaults (D-535, P-1).</summary>
    public static void Apply(Stream output, PdfDocument document, IEnumerable<int>? pageIndices, string template, StampAnchor anchor, double marginX, double marginY, double fontSize, ColorF color, string? filePath, DateTimeOffset? timestamp, byte[]? fontData) => Apply(output, document, pageIndices, template, anchor, marginX, marginY, fontSize, color, filePath, timestamp, fontData, null, false);

    /// <summary>Binary-compatibility overload for 3.36.0 callers; forwards to the 3.37.0 signature with its defaults (D-535, P-1).</summary>
    public static void Apply(Stream output, PdfDocument document, IEnumerable<int>? pageIndices, string template, StampAnchor anchor, double marginX, double marginY, double fontSize, ColorF color, StampNumbering numbering, string? filePath, DateTimeOffset? timestamp, byte[]? fontData) => Apply(output, document, pageIndices, template, anchor, marginX, marginY, fontSize, color, numbering, filePath, timestamp, fontData, null, false);

    /// <summary>
    /// Stamps <paramref name="template"/> onto the requested pages.
    /// </summary>
    /// <param name="output">The stream to write the updated PDF to.</param>
    /// <param name="document">The source document.</param>
    /// <param name="pageIndices">
    /// Zero-based page indices to stamp. Null stamps every page.
    /// </param>
    /// <param name="template">The text template (may contain tokens).</param>
    /// <param name="anchor">Where on the page to place the text.</param>
    /// <param name="marginX">Horizontal inset from the page edge, in points.</param>
    /// <param name="marginY">Vertical inset from the page edge, in points.</param>
    /// <param name="fontSize">Font size in points.</param>
    /// <param name="color">Text colour.</param>
    /// <param name="filePath">
    /// Source file path for the <c>{filename}</c>/<c>{filepath}</c> tokens, or null.
    /// </param>
    /// <param name="timestamp">
    /// Caller-supplied timestamp for date/time tokens, or null.
    /// </param>
    /// <param name="fontData">
    /// Bytes of a TrueType/OpenType font to use as the primary face (shaped and
    /// subset-embedded), or null to use the LiPi Sans face for each script.
    /// </param>
    /// <param name="preserveEncryption">
    /// A lock captured from an encrypted source
    /// (<see cref="PdfDocument.CaptureEncryptionLock"/>) to keep its encryption on
    /// the output (3.37.0, D-421); null writes the output unencrypted, as before.
    /// </param>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="output"/>, <paramref name="document"/>, or
    /// <paramref name="template"/> is null.
    /// </exception>
    /// <remarks>
    /// (Since 3.36.0, D-412) The text is shaped and subset-embedded through the
    /// shared mark-text composer — Latin and Indic scripts via the LiPi Sans
    /// faces with a Noto Emoji fallback — so it is no longer restricted to the
    /// Helvetica WinAnsi repertoire and is always embedded.
    /// </remarks>
    /// <param name="allowSignatureInvalidation">When <see langword="false"/> (the default) and the source carries a digital signature, the write is refused with a <c>SignedDocumentModificationException</c>, because rewriting the file invalidates the signature; pass <see langword="true"/> to rewrite anyway, reporting the voided signature through <c>OnWarning</c> (3.37.0, D-530).</param>
    public static void Apply(
        Stream output,
        PdfDocument document,
        IEnumerable<int>? pageIndices,
        string template,
        StampAnchor anchor,
        double marginX,
        double marginY,
        double fontSize,
        ColorF color,
        string? filePath = null,
        DateTimeOffset? timestamp = null,
        byte[]? fontData = null,
        SourceEncryptionLock? preserveEncryption = null,
        bool allowSignatureInvalidation = false)
    {
        PdfWriteGuard.Run(document, "stamped", () =>
        {
            ArgumentNullException.ThrowIfNull(output);
            ArgumentNullException.ThrowIfNull(document);
            ArgumentNullException.ThrowIfNull(template);

            StampPages(output, document, template, new TextStampOptions
            {
                Anchor = anchor,
                MarginX = marginX,
                MarginY = marginY,
                FontSize = fontSize,
                Color = color,
                PageIndices = pageIndices is null ? null : new HashSet<int>(pageIndices),
                Numbering = null,
                FilePath = filePath,
                Timestamp = timestamp,
                FontData = fontData,
            }, preserveEncryption);
        }, allowSignatureInvalidation: allowSignatureInvalidation);
    }

    /// <summary>
    /// Stamps <paramref name="template"/> onto the requested pages, resolving the
    /// <c>{number}</c> token from a running <see cref="StampNumbering"/> sequence
    /// (Bates / styled page numbering) in a single pass.
    /// </summary>
    /// <param name="output">The stream to write the updated PDF to.</param>
    /// <param name="document">The source document.</param>
    /// <param name="pageIndices">
    /// Zero-based page indices to stamp. Null stamps every page. Pages skipped by
    /// <see cref="StampNumbering.FirstPage"/> are never stamped even when selected.
    /// </param>
    /// <param name="template">The text template (may contain tokens, e.g. <c>{number}</c>).</param>
    /// <param name="anchor">Where on the page to place the text.</param>
    /// <param name="marginX">Horizontal inset from the page edge, in points.</param>
    /// <param name="marginY">Vertical inset from the page edge, in points.</param>
    /// <param name="fontSize">Font size in points.</param>
    /// <param name="color">Text colour.</param>
    /// <param name="numbering">The running numbering sequence used for <c>{number}</c>.</param>
    /// <param name="filePath">
    /// Source file path for the <c>{filename}</c>/<c>{filepath}</c> tokens, or null.
    /// </param>
    /// <param name="timestamp">
    /// Caller-supplied timestamp for date/time tokens, or null.
    /// </param>
    /// <param name="fontData">
    /// Bytes of a TrueType/OpenType font to use as the primary face (shaped and
    /// subset-embedded), or null to use the LiPi Sans face for each script.
    /// </param>
    /// <param name="preserveEncryption">
    /// A lock captured from an encrypted source
    /// (<see cref="PdfDocument.CaptureEncryptionLock"/>) to keep its encryption on
    /// the output (3.37.0, D-421); null writes the output unencrypted, as before.
    /// </param>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="output"/>, <paramref name="document"/>,
    /// <paramref name="template"/>, or <paramref name="numbering"/> is null.
    /// </exception>
    /// <remarks>
    /// (Since 3.36.0, D-412) The text is shaped and subset-embedded through the
    /// shared mark-text composer — Latin and Indic scripts via the LiPi Sans
    /// faces with a Noto Emoji fallback — so it is no longer restricted to the
    /// Helvetica WinAnsi repertoire and is always embedded.
    /// </remarks>
    /// <param name="allowSignatureInvalidation">When <see langword="false"/> (the default) and the source carries a digital signature, the write is refused with a <c>SignedDocumentModificationException</c>, because rewriting the file invalidates the signature; pass <see langword="true"/> to rewrite anyway, reporting the voided signature through <c>OnWarning</c> (3.37.0, D-530).</param>
    public static void Apply(Stream output, PdfDocument document, IEnumerable<int>? pageIndices, string template, StampAnchor anchor, double marginX, double marginY, double fontSize, ColorF color, StampNumbering numbering, string? filePath = null, DateTimeOffset? timestamp = null, byte[]? fontData = null, SourceEncryptionLock? preserveEncryption = null, bool allowSignatureInvalidation = false)
    {
        PdfWriteGuard.Run(document, "stamped", () =>
        {
            ArgumentNullException.ThrowIfNull(output);
            ArgumentNullException.ThrowIfNull(document);
            ArgumentNullException.ThrowIfNull(template);
            ArgumentNullException.ThrowIfNull(numbering);

            StampPages(output, document, template, new TextStampOptions
            {
                Anchor = anchor,
                MarginX = marginX,
                MarginY = marginY,
                FontSize = fontSize,
                Color = color,
                PageIndices = pageIndices is null ? null : new HashSet<int>(pageIndices),
                Numbering = numbering,
                FilePath = filePath,
                Timestamp = timestamp,
                FontData = fontData,
            }, preserveEncryption);
        }, allowSignatureInvalidation: allowSignatureInvalidation);
    }

    /// <summary>
    /// Stamps <paramref name="template"/> as <paramref name="options"/> describes:
    /// one line of text or page numbers from any start value, optionally placed on
    /// the page as a viewer shows it (<see cref="TextStampOptions.PlaceInDisplaySpace"/>)
    /// (3.38.0, D-1029).
    /// </summary>
    /// <param name="output">The stream to write the updated PDF to.</param>
    /// <param name="document">The source document.</param>
    /// <param name="template">The text template (may contain tokens, e.g. <c>{number}</c>).</param>
    /// <param name="options">Placement, appearance, numbering and token values.</param>
    /// <param name="preserveEncryption">
    /// A lock captured from an encrypted source
    /// (<see cref="PdfDocument.CaptureEncryptionLock"/>) to keep its encryption on
    /// the output; null (the default) writes the output unencrypted.
    /// </param>
    /// <param name="allowSignatureInvalidation">When <see langword="false"/> (the default) and the source carries a digital signature, the write is refused with a <c>SignedDocumentModificationException</c>, because rewriting the file invalidates the signature; pass <see langword="true"/> to rewrite anyway, reporting the voided signature through <c>OnWarning</c>.</param>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="output"/>, <paramref name="document"/>,
    /// <paramref name="template"/>, or <paramref name="options"/> is null.
    /// </exception>
    public static void Apply(
        Stream output,
        PdfDocument document,
        string template,
        TextStampOptions options,
        SourceEncryptionLock? preserveEncryption = null,
        bool allowSignatureInvalidation = false)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(options);

        PdfWriteGuard.Run(
            document,
            "stamped",
            () => StampPages(output, document, template, options, preserveEncryption),
            allowSignatureInvalidation: allowSignatureInvalidation);
    }

    private static void StampPages(
        Stream output,
        PdfDocument document,
        string template,
        TextStampOptions options,
        SourceEncryptionLock? preserveEncryption)
    {
        HashSet<int>? targets = options.PageIndices is null ? null : new HashSet<int>(options.PageIndices);
        int total = document.PageCount;

        StampWriter writer = new StampWriter(document);
        MarkTextComposer composer = new MarkTextComposer(options.FontData);

        for (int pageIndex = 0; pageIndex < total; pageIndex++)
        {
            if (targets is not null && !targets.Contains(pageIndex))
            {
                continue;
            }

            string? number = null;
            if (options.Numbering is StampNumbering numbering)
            {
                if (numbering.ResolveValue(pageIndex) is not int value)
                {
                    continue;
                }

                number = numbering.Format(value);
            }

            StampContext ctx = new StampContext(pageIndex + 1, total, options.FilePath, options.Timestamp, number);
            string text = StampTokens.Resolve(template, ctx);

            if (text.Length > 0)
            {
                EmitStamp(writer, composer, pageIndex, document.Pages[pageIndex], text, options);
            }
        }

        writer.Write(output, null, preserveEncryption);
    }

    // 3.36.0 (D-412): draws one line of stamp text on a page through the shared
    // composer — shaped, with the LiPi + emoji faces subset-embedded — placed by
    // the anchor transform used as a CTM, replacing the Helvetica show-text path.
    private static void EmitStamp(
        StampWriter writer,
        MarkTextComposer composer,
        int pageIndex,
        PdfPage page,
        string text,
        TextStampOptions options)
    {
        double width = composer.Measure(text, options.FontSize);
        Transform placement = AnchorPlacement.ComputePlacement(
            options.Anchor, page, options.PlaceInDisplaySpace, width, options.FontSize, options.MarginX, options.MarginY);

        string prefix = string.Create(CultureInfo.InvariantCulture, $"CvTs{pageIndex}F");
        ComposedMarkText composed = composer.Compose(
            text, options.FontSize, options.Color, writer.AllocateId, prefix);

        foreach (PdfIndirectObject obj in composed.FontObjects)
        {
            writer.AddIndirectObject(obj.Id, obj.Value);
        }

        foreach (KeyValuePair<string, PdfObjectId> font in composed.FontResources)
        {
            writer.AddOverlayFont(pageIndex, font.Key, font.Value);
        }

        StringBuilder sb = new StringBuilder();
        sb.Append(string.Create(
            CultureInfo.InvariantCulture,
            $"q\n{placement.A:0.######} {placement.B:0.######} {placement.C:0.######} {placement.D:0.######} {placement.E:0.######} {placement.F:0.######} cm\n"));
        sb.Append(composed.ContentFragment);
        sb.Append("Q\n");
        writer.AddOverlay(pageIndex, Encoding.Latin1.GetBytes(sb.ToString()));
    }
}
