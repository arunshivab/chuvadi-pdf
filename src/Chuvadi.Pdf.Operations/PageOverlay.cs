// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §8.10.1 (form XObjects), §11.6.4.4 (/ca opacity)
// PHASE: Document operations — recolour/fade existing pages.

using System;
using System.Collections.Generic;
using System.IO;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Encryption;
using Chuvadi.Pdf.Graphics;

namespace Chuvadi.Pdf.Operations;

/// <summary>
/// Recolours existing pages by drawing a solid background fill behind the page
/// content and/or rendering the existing content at reduced opacity. The page's
/// content is wrapped in a form XObject and painted under an ExtGState
/// constant-alpha (<c>/ca</c>), so 0 opacity yields a blank (optionally
/// coloured) page and 1 leaves content fully opaque.
/// PDF 32000-1:2008 §8.10.1 (form XObjects), §11.6.4.4 (constant alpha).
/// </summary>
public static class PageOverlay
{
    // ── 3.36.0 binary-compatibility overloads (D-535, P-1) ──────────────
    /// <summary>Binary-compatibility overload for 3.36.0 callers; forwards to the 3.37.0 signature with its defaults (D-535, P-1).</summary>
    public static void Apply(Stream output, PdfDocument document, IEnumerable<int>? pageIndices, ColorF? background, float contentOpacity) => Apply(output, document, pageIndices, background, contentOpacity, null, false);

    /// <summary>
    /// Writes <paramref name="document"/> to <paramref name="output"/> with the
    /// requested pages recoloured.
    /// </summary>
    /// <param name="output">The stream to write the updated PDF to.</param>
    /// <param name="document">The source document.</param>
    /// <param name="pageIndices">
    /// Zero-based indices of pages to recolour. Null recolours every page.
    /// </param>
    /// <param name="background">
    /// Fill colour drawn behind the page content, or null for no fill.
    /// </param>
    /// <param name="contentOpacity">
    /// Opacity of the existing content, 0 (fully transparent) to 1 (unchanged).
    /// </param>
    /// <param name="preserveEncryption">
    /// A lock captured from an encrypted source
    /// (<see cref="PdfDocument.CaptureEncryptionLock"/>) to keep its encryption on
    /// the output (3.37.0, D-421); null writes the output unencrypted, as before.
    /// </param>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="output"/> or <paramref name="document"/> is null.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <paramref name="contentOpacity"/> is outside [0, 1].
    /// </exception>
    /// <param name="allowSignatureInvalidation">When <see langword="false"/> (the default) and the source carries a digital signature, the write is refused with a <c>SignedDocumentModificationException</c>, because rewriting the file invalidates the signature; pass <see langword="true"/> to rewrite anyway, reporting the voided signature through <c>OnWarning</c> (3.37.0, D-530).</param>
    public static void Apply(
        Stream output,
        PdfDocument document,
        IEnumerable<int>? pageIndices,
        ColorF? background,
        float contentOpacity,
        SourceEncryptionLock? preserveEncryption = null,
        bool allowSignatureInvalidation = false)
    {
        PdfWriteGuard.Run(document, "stamped", () =>
        {
            ArgumentNullException.ThrowIfNull(output);
            ArgumentNullException.ThrowIfNull(document);

            if (contentOpacity < 0f || contentOpacity > 1f)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(contentOpacity), contentOpacity, "Opacity must be in [0, 1].");
            }

            HashSet<int> targets = ResolveTargets(pageIndices, document.PageCount);

            PageContentEditor editor = new PageContentEditor(document);

            foreach (int pageIndex in targets)
            {
                if (pageIndex < 0 || pageIndex >= document.PageCount)
                {
                    continue;
                }

                editor.Recolor(pageIndex, background, contentOpacity);
            }

            editor.Write(output, preserveEncryption);
        }, allowSignatureInvalidation: allowSignatureInvalidation);
    }

    private static HashSet<int> ResolveTargets(IEnumerable<int>? pageIndices, int pageCount)
    {
        if (pageIndices is null)
        {
            HashSet<int> all = new HashSet<int>();
            for (int i = 0; i < pageCount; i++)
            {
                all.Add(i);
            }

            return all;
        }

        return new HashSet<int>(pageIndices);
    }
}
