// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §7.7.3 — Page tree
//        PDF 32000-1:2008 §7.7.3.3 — Page objects
// PHASE: Phase 1 — Chuvadi.Pdf.Operations
// Merge, split, delete, rotate and reorder PDF pages.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Encryption;
using Chuvadi.Pdf.Forms;
using Chuvadi.Pdf.IO;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;

namespace Chuvadi.Pdf.Operations;

/// <summary>
/// Provides static methods for high-level PDF page operations:
/// merge, split, delete, rotate, and reorder.
/// </summary>
/// <remarks>
/// All operations work at the PDF object-graph level — they copy and
/// reassemble page dictionaries without modifying content streams.
///
/// Each method writes a new PDF to the supplied output stream using
/// <see cref="PdfWriter"/>. The input documents are not modified.
///
/// PDF 32000-1:2008 §7.7.3 — Page tree nodes and page objects.
/// </remarks>
public static class PageOperations
{
    // ── 3.36.0 binary-compatibility overloads (D-535, P-1) ──────────────
    /// <summary>Binary-compatibility overload for 3.36.0 callers; forwards to the 3.37.0 signature with its defaults (D-535, P-1).</summary>
    public static void Assemble(Stream output, IReadOnlyList<PageSelector> pages) => Assemble(output, pages, null, false);

    /// <summary>Binary-compatibility overload for 3.36.0 callers; forwards to the 3.37.0 signature with its defaults (D-535, P-1).</summary>
    public static void DeletePages(Stream output, PdfDocument document, IEnumerable<int> pageIndices) => DeletePages(output, document, pageIndices, null, false);

    /// <summary>Binary-compatibility overload for 3.36.0 callers; forwards to the 3.37.0 signature with its defaults (D-535, P-1).</summary>
    public static void ExtractPages(Stream output, PdfDocument document, int startIndex, int count) => ExtractPages(output, document, startIndex, count, null, false);

    /// <summary>Binary-compatibility overload for 3.36.0 callers; forwards to the 3.37.0 signature with its defaults (D-535, P-1).</summary>
    public static void Merge(Stream output, IReadOnlyList<PdfDocument> documents, MergeOptions options) => Merge(output, documents, options, false);

    /// <summary>Binary-compatibility overload for 3.36.0 callers; forwards to the 3.37.0 signature with its defaults (D-535, P-1).</summary>
    public static void ReorderPages(Stream output, PdfDocument document, IReadOnlyList<int> newOrder) => ReorderPages(output, document, newOrder, null, false);

    /// <summary>Binary-compatibility overload for 3.36.0 callers; forwards to the 3.37.0 signature with its defaults (D-535, P-1).</summary>
    public static void RotatePages(Stream output, PdfDocument document, int degrees, IEnumerable<int>? pageIndices) => RotatePages(output, document, degrees, pageIndices, null, false);

    /// <summary>Binary-compatibility overload for 3.36.0 callers; forwards to the 3.37.0 signature with its defaults (D-535, P-1).</summary>
    public static List<MemoryStream> SplitPages(PdfDocument document) => SplitPages(document, null, false);

    // ── Merge ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Merges two or more PDF documents into a single output stream.
    /// Pages appear in the order of the input documents.
    /// </summary>
    /// <param name="output">The stream to write the merged PDF to.</param>
    /// <param name="documents">The documents to merge, in order.</param>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="output"/> or <paramref name="documents"/> is null.
    /// </exception>
    /// <exception cref="OperationsException">
    /// Thrown when any document has no pages or an invalid structure.
    /// </exception>
    public static void Merge(Stream output, params PdfDocument[] documents)
    {
        if (output is null)
        {
            throw new ArgumentNullException(nameof(output));
        }

        if (documents is null)
        {
            throw new ArgumentNullException(nameof(documents));
        }

        Merge(output, documents, new MergeOptions());
    }

    /// <summary>
    /// Merges two or more PDF documents into a single output stream, optionally
    /// carrying each input's outline (bookmarks) into the result with page
    /// indices re-based to the merged offsets. Pages appear in the order of the
    /// input documents.
    /// </summary>
    /// <param name="output">The stream to write the merged PDF to.</param>
    /// <param name="documents">The documents to merge, in order.</param>
    /// <param name="options">Options controlling outline preservation.</param>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="output"/>, <paramref name="documents"/>, or
    /// <paramref name="options"/> is null.
    /// </exception>
    /// <exception cref="OperationsException">
    /// Thrown when the document list is empty or contains a null document.
    /// </exception>
    /// <param name="allowSignatureInvalidation">When <see langword="false"/> (the default) and the source carries a digital signature, the write is refused with a <c>SignedDocumentModificationException</c>, because rewriting the file invalidates the signature; pass <see langword="true"/> to rewrite anyway, reporting the voided signature through <c>OnWarning</c> (3.37.0, D-530).</param>
    public static void Merge(Stream output, IReadOnlyList<PdfDocument> documents, MergeOptions options, bool allowSignatureInvalidation = false)
    {
        PdfWriteGuard.Run(documents, "merged", () =>
        {
            ArgumentNullException.ThrowIfNull(output);
            ArgumentNullException.ThrowIfNull(documents);
            ArgumentNullException.ThrowIfNull(options);

            if (documents.Count == 0)
            {
                throw new OperationsException("At least one document is required for merge.");
            }

            PageBuilder builder = new PageBuilder();
            int[] pageOffsets = new int[documents.Count];
            int runningOffset = 0;

            for (int d = 0; d < documents.Count; d++)
            {
                PdfDocument doc = documents[d]
                    ?? throw new OperationsException("Null document in merge list.");

                pageOffsets[d] = runningOffset;
                builder.RegisterOptionalContent(d, doc);

                for (int i = 0; i < doc.PageCount; i++)
                {
                    builder.AddPage(doc.Pages[i], doc.Objects, d);
                }

                runningOffset += doc.PageCount;

                if (options.FormFields != MergeFormFields.Drop && MergedAcroForm.Collect(doc, d) is FormSource form)
                {
                    builder.AddFormSource(form);
                }
            }

            builder.FormFields = options.FormFields;
            builder.Encryption = options.Encryption;
            builder.PreserveEncryption = ResolveJoinLock(documents, options.Encryption, options.PreserveEncryption);

            if (options.PreserveOutlines)
            {
                List<OutlineNode> roots = BuildMergedOutline(documents, pageOffsets, options);

                if (roots.Count > 0)
                {
                    builder.SetOutline(roots);
                }
            }

            CarryMergedStructures(builder, documents, pageOffsets);

            WarnIfStructureTreeDropped(documents);
            builder.Write(output);
        }, allowSignatureInvalidation: allowSignatureInvalidation);
    }

    // 3.37.0 (D-421, §B): decides the lock a join writes its output with, and
    // refuses a join whose sources carry different protection. A caller-named
    // lock (the override) wins; fresh encryption suppresses preservation; and
    // with neither, sources that disagree on encryption throw rather than being
    // silently decrypted into one file.
    private static SourceEncryptionLock? ResolveJoinLock(
        IReadOnlyList<PdfDocument> documents,
        EncryptionOptions? encryption,
        SourceEncryptionLock? requestedPreserve)
    {
        if (encryption is not null && requestedPreserve is not null)
        {
            throw new OperationsException(
                "A join cannot both apply new encryption and preserve a source lock; set only one.");
        }

        if (requestedPreserve is not null)
        {
            return requestedPreserve;
        }

        if (encryption is not null)
        {
            return null;
        }

        SourceEncryptionLock? firstLock = null;
        foreach (PdfDocument document in documents)
        {
            if (document is null)
            {
                continue;
            }

            SourceEncryptionLock? sourceLock = document.CaptureEncryptionLock();
            if (sourceLock is null)
            {
                continue;
            }

            if (firstLock is null)
            {
                firstLock = sourceLock;
                continue;
            }

            if (!firstLock.HasSameProtectionAs(sourceLock))
            {
                throw new EncryptionLockMismatchException();
            }
        }

        return null;
    }

    // 3.37.0 (D-421, IO-04 / 0.10c): a rewrite keeps the high-value structure
    // (bookmarks, named destinations, form, page labels, language, title) but not
    // the tag tree (/StructTreeRoot), so warn — through the source's own warning
    // receiver — when a tagged document is rewritten.
    private static void WarnIfStructureTreeDropped(PdfDocument document)
    {
        if (document is null || document.StructTreeRoot is null)
        {
            return;
        }

        if (document.OnWarning is Action<PdfWarning> receiver)
        {
            receiver(new PdfWarning(
                PdfWarningKind.StructureTreeDropped,
                null,
                "StructTreeRoot",
                "the document's tag tree (PDF/UA structure) is not carried into the rewritten output."));
        }
    }

    private static void WarnIfStructureTreeDropped(IEnumerable<PdfDocument> documents)
    {
        foreach (PdfDocument document in documents)
        {
            WarnIfStructureTreeDropped(document);
        }
    }

    // ── Assemble ──────────────────────────────────────────────────────────

    /// <summary>
    /// Assembles a new PDF from an ordered list of source pages, each identified
    /// by a <see cref="PageSelector"/>. Unlike <see cref="ReorderPages(System.IO.Stream, Chuvadi.Pdf.Documents.PdfDocument, System.Collections.Generic.IReadOnlyList{int})"/> (a
    /// single-document permutation), the same page may appear any number of times
    /// and selectors may interleave pages from different source documents, all in
    /// one write. Output page order is exactly the order of
    /// <paramref name="pages"/>.
    /// </summary>
    /// <param name="output">The stream to write the assembled PDF to.</param>
    /// <param name="pages">The ordered source pages; duplicates are allowed.</param>
    /// <param name="preserveEncryption">
    /// A lock captured from one of the sources
    /// (<see cref="Chuvadi.Pdf.Documents.PdfDocument.CaptureEncryptionLock"/>) to
    /// encrypt the output with that source's protection (3.37.0, D-421). Null (the
    /// default) writes the output unencrypted; when null and the sources carry
    /// different encryption, <see cref="EncryptionLockMismatchException"/> is
    /// thrown rather than silently writing a decrypted join.
    /// </param>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="output"/> or <paramref name="pages"/> is null.
    /// </exception>
    /// <exception cref="OperationsException">
    /// Thrown when the list is empty, a selector has a null document, or a page
    /// index is out of range for its source document.
    /// </exception>
    /// <exception cref="EncryptionLockMismatchException">
    /// Thrown when <paramref name="preserveEncryption"/> is null and the sources
    /// carry different source encryption.
    /// </exception>
    /// <param name="allowSignatureInvalidation">When <see langword="false"/> (the default) and the source carries a digital signature, the write is refused with a <c>SignedDocumentModificationException</c>, because rewriting the file invalidates the signature; pass <see langword="true"/> to rewrite anyway, reporting the voided signature through <c>OnWarning</c> (3.37.0, D-530).</param>
    public static void Assemble(Stream output, IReadOnlyList<PageSelector> pages, SourceEncryptionLock? preserveEncryption = null, bool allowSignatureInvalidation = false)
    {
        PdfWriteGuard.Run(SourcesOf(pages), "assembled", () =>
        {
            ArgumentNullException.ThrowIfNull(output);
            ArgumentNullException.ThrowIfNull(pages);

            if (pages.Count == 0)
            {
                throw new OperationsException("At least one page is required for assembly.");
            }

            PageBuilder builder = new PageBuilder();

            // Distinct source documents get a stable per-document index (by reference
            // identity), so the object-number remap keeps each source's objects
            // separate and a repeated document's shared objects are copied once.
            Dictionary<PdfDocument, int> docIndices = new Dictionary<PdfDocument, int>();

            for (int i = 0; i < pages.Count; i++)
            {
                PageSelector selector = pages[i];

                if (selector.Document is null)
                {
                    throw new OperationsException("Null document in assembly list.");
                }

                PdfDocument doc = selector.Document;

                if (selector.PageIndex < 0 || selector.PageIndex >= doc.PageCount)
                {
                    throw new OperationsException(
                        $"Page index {selector.PageIndex} is out of range " +
                        $"[0, {doc.PageCount}) for an assembly source.");
                }

                if (!docIndices.TryGetValue(doc, out int docIndex))
                {
                    docIndex = docIndices.Count;
                    docIndices[doc] = docIndex;
                    builder.RegisterOptionalContent(docIndex, doc);
                }

                builder.AddPage(doc.Pages[selector.PageIndex], doc.Objects, docIndex);
            }

            builder.PreserveEncryption = ResolveJoinLock(
                new List<PdfDocument>(docIndices.Keys), null, preserveEncryption);
            WarnIfStructureTreeDropped(docIndices.Keys);
            builder.Write(output);
        }, allowSignatureInvalidation: allowSignatureInvalidation);
    }

    // ── Merged outline construction ───────────────────────────────────────

    // Reads each input's outline (titles + resolved destination page indices),
    // re-bases the destinations to the merged page offsets, and — when
    // WrapPerDocument is set — nests each input's items under a synthetic parent
    // pointing at that document's first merged page. Inputs with no bookmarks
    // contribute nothing (no empty parent node).
    private static List<OutlineNode> BuildMergedOutline(
        IReadOnlyList<PdfDocument> documents,
        int[] pageOffsets,
        MergeOptions options)
    {
        List<OutlineNode> roots = new List<OutlineNode>();

        for (int d = 0; d < documents.Count; d++)
        {
            PdfDocument doc = documents[d];
            IReadOnlyList<OutlineItem> items = OutlineReader.GetOutlines(doc);
            List<OutlineNode> rebased = RebaseOutlineItems(items, pageOffsets[d]);

            if (rebased.Count == 0)
            {
                continue;
            }

            if (options.WrapPerDocument)
            {
                string title = ResolveDocumentTitle(options.DocumentTitles, d, doc);
                roots.Add(new OutlineNode(title, pageOffsets[d], rebased));
            }
            else
            {
                roots.AddRange(rebased);
            }
        }

        return roots;
    }

    // Recursively re-bases a read-side outline subtree: each resolved page index
    // is shifted by the document's merged offset; an unresolved index (-1) stays
    // -1 and is written as a title-only bookmark.
    private static List<OutlineNode> RebaseOutlineItems(IReadOnlyList<OutlineItem> items, int offset)
    {
        List<OutlineNode> result = new List<OutlineNode>(items.Count);

        for (int i = 0; i < items.Count; i++)
        {
            OutlineItem item = items[i];
            int mergedIndex = item.DestinationPageIndex >= 0
                ? item.DestinationPageIndex + offset
                : -1;
            List<OutlineNode> children = RebaseOutlineItems(item.Children, offset);
            result.Add(new OutlineNode(item.Title, mergedIndex, children));
        }

        return result;
    }

    // Per-document parent node title: caller-supplied, else the document /Title,
    // else "Document N" (one-based).
    private static string ResolveDocumentTitle(
        IReadOnlyList<string?>? titles,
        int index,
        PdfDocument document)
    {
        if (titles is not null && index < titles.Count && !string.IsNullOrEmpty(titles[index]))
        {
            return titles[index]!;
        }

        if (!string.IsNullOrEmpty(document.Title))
        {
            return document.Title;
        }

        return "Document " +
            (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    // ── Split ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Splits a document into individual single-page PDFs.
    /// </summary>
    /// <param name="document">The document to split.</param>
    /// <param name="preserveEncryption">
    /// A lock captured from the source
    /// (<see cref="Chuvadi.Pdf.Documents.PdfDocument.CaptureEncryptionLock"/>) to
    /// keep its encryption on each single-page output (3.37.0, D-421); null writes
    /// the pages unencrypted, as before.
    /// </param>
    /// <returns>
    /// A list of <see cref="MemoryStream"/> objects, one per page,
    /// each containing a valid single-page PDF.
    /// </returns>
    /// <param name="allowSignatureInvalidation">When <see langword="false"/> (the default) and the source carries a digital signature, the write is refused with a <c>SignedDocumentModificationException</c>, because rewriting the file invalidates the signature; pass <see langword="true"/> to rewrite anyway, reporting the voided signature through <c>OnWarning</c> (3.37.0, D-530).</param>
    public static List<MemoryStream> SplitPages(PdfDocument document, SourceEncryptionLock? preserveEncryption = null, bool allowSignatureInvalidation = false)
    {
        return PdfWriteGuard.Run(document, "split", () =>
        {
            if (document is null)
            {
                throw new ArgumentNullException(nameof(document));
            }

            List<MemoryStream> results = new List<MemoryStream>(document.PageCount);

            WarnIfStructureTreeDropped(document);

            for (int i = 0; i < document.PageCount; i++)
            {
                MemoryStream ms = new MemoryStream();
                PageBuilder builder = new PageBuilder();
                builder.RegisterOptionalContent(0, document);
                builder.AddPage(document.Pages[i], document.Objects);
                builder.PreserveEncryption = preserveEncryption;
                builder.Write(ms);
                results.Add(ms);
            }

            return results;
        }, allowSignatureInvalidation: allowSignatureInvalidation);
    }

    /// <summary>
    /// Extracts a contiguous range of pages from a document into a new PDF.
    /// </summary>
    /// <param name="output">The stream to write the extracted pages to.</param>
    /// <param name="document">The source document.</param>
    /// <param name="startIndex">Zero-based index of the first page to include.</param>
    /// <param name="count">The number of pages to include.</param>
    /// <param name="preserveEncryption">
    /// A lock captured from the source
    /// (<see cref="Chuvadi.Pdf.Documents.PdfDocument.CaptureEncryptionLock"/>) to
    /// keep its encryption on the output (3.37.0, D-421); null writes the output
    /// unencrypted, as before.
    /// </param>
    /// <param name="allowSignatureInvalidation">When <see langword="false"/> (the default) and the source carries a digital signature, the write is refused with a <c>SignedDocumentModificationException</c>, because rewriting the file invalidates the signature; pass <see langword="true"/> to rewrite anyway, reporting the voided signature through <c>OnWarning</c> (3.37.0, D-530).</param>
    public static void ExtractPages(
        Stream output,
        PdfDocument document,
        int startIndex,
        int count,
        SourceEncryptionLock? preserveEncryption = null,
        bool allowSignatureInvalidation = false)
    {
        PdfWriteGuard.Run(document, "written", () =>
        {
            if (output is null)
            {
                throw new ArgumentNullException(nameof(output));
            }

            if (document is null)
            {
                throw new ArgumentNullException(nameof(document));
            }

            if (startIndex < 0 || startIndex >= document.PageCount)
            {
                throw new OperationsException(
                    $"startIndex {startIndex} is out of range [0, {document.PageCount}).");
            }

            if (count <= 0 || startIndex + count > document.PageCount)
            {
                throw new OperationsException(
                    $"count {count} is invalid for startIndex {startIndex} " +
                    $"with {document.PageCount} pages.");
            }

            PageBuilder builder = new PageBuilder();
            builder.RegisterOptionalContent(0, document);

            for (int i = startIndex; i < startIndex + count; i++)
            {
                builder.AddPage(document.Pages[i], document.Objects);
            }

            builder.PreserveEncryption = preserveEncryption;
            WarnIfStructureTreeDropped(document);
            builder.Write(output);
        }, allowSignatureInvalidation: allowSignatureInvalidation);
    }

    // ── Delete ────────────────────────────────────────────────────────────

    /// <summary>
    /// Writes a new PDF containing all pages except those at the given indices.
    /// </summary>
    /// <param name="output">The stream to write the result to.</param>
    /// <param name="document">The source document.</param>
    /// <param name="pageIndices">Zero-based indices of pages to remove.</param>
    /// <param name="preserveEncryption">
    /// A lock captured from the source
    /// (<see cref="Chuvadi.Pdf.Documents.PdfDocument.CaptureEncryptionLock"/>) to
    /// keep its encryption on the output (3.37.0, D-421); null writes the output
    /// unencrypted, as before.
    /// </param>
    /// <param name="allowSignatureInvalidation">When <see langword="false"/> (the default) and the source carries a digital signature, the write is refused with a <c>SignedDocumentModificationException</c>, because rewriting the file invalidates the signature; pass <see langword="true"/> to rewrite anyway, reporting the voided signature through <c>OnWarning</c> (3.37.0, D-530).</param>
    public static void DeletePages(
        Stream output,
        PdfDocument document,
        IEnumerable<int> pageIndices,
        SourceEncryptionLock? preserveEncryption = null,
        bool allowSignatureInvalidation = false)
    {
        PdfWriteGuard.Run(document, "written", () =>
        {
            if (output is null)
            {
                throw new ArgumentNullException(nameof(output));
            }

            if (document is null)
            {
                throw new ArgumentNullException(nameof(document));
            }

            if (pageIndices is null)
            {
                throw new ArgumentNullException(nameof(pageIndices));
            }

            HashSet<int> toDelete = new HashSet<int>(pageIndices);
            PageBuilder builder = new PageBuilder();
            builder.RegisterOptionalContent(0, document);

            for (int i = 0; i < document.PageCount; i++)
            {
                if (!toDelete.Contains(i))
                {
                    builder.AddPage(document.Pages[i], document.Objects);
                }
            }

            if (builder.PageCount == 0)
            {
                throw new OperationsException(
                    "All pages were deleted. A PDF must contain at least one page.");
            }

            builder.PreserveEncryption = preserveEncryption;
            WarnIfStructureTreeDropped(document);
            builder.Write(output);
        }, allowSignatureInvalidation: allowSignatureInvalidation);
    }

    // ── Rotate ────────────────────────────────────────────────────────────

    /// <summary>
    /// Writes a new PDF with the specified pages rotated by the given angle.
    /// </summary>
    /// <param name="output">The stream to write the result to.</param>
    /// <param name="document">The source document.</param>
    /// <param name="degrees">
    /// Rotation in degrees. Must be 0, 90, 180, or 270.
    /// Applied in addition to any existing /Rotate value on the page.
    /// </param>
    /// <param name="pageIndices">
    /// Zero-based indices of pages to rotate.
    /// Pass null or empty to rotate all pages.
    /// </param>
    /// <param name="preserveEncryption">
    /// A lock captured from the source
    /// (<see cref="Chuvadi.Pdf.Documents.PdfDocument.CaptureEncryptionLock"/>) to
    /// keep its encryption on the output (3.37.0, D-421); null writes the output
    /// unencrypted, as before.
    /// </param>
    /// <param name="allowSignatureInvalidation">When <see langword="false"/> (the default) and the source carries a digital signature, the write is refused with a <c>SignedDocumentModificationException</c>, because rewriting the file invalidates the signature; pass <see langword="true"/> to rewrite anyway, reporting the voided signature through <c>OnWarning</c> (3.37.0, D-530).</param>
    public static void RotatePages(
        Stream output,
        PdfDocument document,
        int degrees,
        IEnumerable<int>? pageIndices = null,
        SourceEncryptionLock? preserveEncryption = null,
        bool allowSignatureInvalidation = false)
    {
        PdfWriteGuard.Run(document, "written", () =>
        {
            if (output is null)
            {
                throw new ArgumentNullException(nameof(output));
            }

            if (document is null)
            {
                throw new ArgumentNullException(nameof(document));
            }

            if (degrees != 0 && degrees != 90 && degrees != 180 && degrees != 270)
            {
                throw new OperationsException(
                    $"Rotation must be 0, 90, 180, or 270 degrees. Got {degrees}.");
            }

            HashSet<int>? rotateSet = pageIndices is null
                ? null
                : new HashSet<int>(pageIndices);

            PageBuilder builder = new PageBuilder();
            builder.RegisterOptionalContent(0, document);

            for (int i = 0; i < document.PageCount; i++)
            {
                PdfPage page = document.Pages[i];

                if (rotateSet is null || rotateSet.Contains(i))
                {
                    int existing = page.Rotate;
                    int newRotate = (existing + degrees) % 360;
                    builder.AddPageWithRotation(page, document.Objects, newRotate);
                }
                else
                {
                    builder.AddPage(page, document.Objects);
                }
            }

            List<int> identity = new List<int>(document.PageCount);
            for (int i = 0; i < document.PageCount; i++)
            {
                identity.Add(i);
            }

            PreserveStructures(builder, document, identity);
            builder.PreserveEncryption = preserveEncryption;
            WarnIfStructureTreeDropped(document);
            builder.Write(output);
        }, allowSignatureInvalidation: allowSignatureInvalidation);
    }

    // 3.37.0 (D-434, Tier 0 / OPS-03/04): carry the high-value catalog
    // structures — bookmarks and form fields — into a rebuilt single-document
    // output (rotate, reorder) instead of dropping them. newToSource maps each
    // output page position to its source page index, so a bookmark or widget
    // lands on the same page it did in the source. (Named destinations, page
    // labels, language and title are a further step; tags are not preserved by
    // a rebuild and are reported, not carried.)
    private static void PreserveStructures(PageBuilder builder, PdfDocument document, IReadOnlyList<int> newToSource)
    {
        if (MergedAcroForm.Collect(document, 0) is FormSource form)
        {
            builder.AddFormSource(form);
            builder.FormFields = MergeFormFields.RenameOnConflict;
        }

        CarryLanguageAndInfo(builder, document);

        // Source page index -> output position (-1 when the page was dropped),
        // shared by every page-referencing structure below.
        int[] sourceToNew = new int[document.PageCount];
        for (int i = 0; i < sourceToNew.Length; i++)
        {
            sourceToNew[i] = -1;
        }

        for (int newPos = 0; newPos < newToSource.Count; newPos++)
        {
            int source = newToSource[newPos];
            if (source >= 0 && source < sourceToNew.Length)
            {
                sourceToNew[source] = newPos;
            }
        }

        CarryNamedDestinations(builder, document, sourceToNew);
        CarryPageLabels(builder, document, newToSource);

        IReadOnlyList<OutlineItem> items = OutlineReader.GetOutlines(document);
        if (items.Count > 0)
        {
            List<OutlineNode> roots = RemapOutlineItems(items, sourceToNew);
            if (roots.Count > 0)
            {
                builder.SetOutline(roots);
            }
        }
    }

    // 3.37.0 (D-434, 0.10): carries the named destinations through a rebuild,
    // remapping each one's target page to its new output position. A destination
    // whose page was dropped is not carried. Links that reference a destination
    // by name keep working, since the names are unchanged.
    private static void CarryNamedDestinations(PageBuilder builder, PdfDocument document, int[] sourceToNew)
    {
        IReadOnlyDictionary<string, PdfDestination> named = DestinationReader.GetNamedDestinations(document);
        if (named.Count == 0)
        {
            return;
        }

        List<PageBuilder.KeptDestination> kept = new List<PageBuilder.KeptDestination>();
        foreach (KeyValuePair<string, PdfDestination> entry in named)
        {
            int source = entry.Value.PageIndex;
            int mapped = source >= 0 && source < sourceToNew.Length ? sourceToNew[source] : -1;
            if (mapped >= 0)
            {
                kept.Add(new PageBuilder.KeptDestination(entry.Key, mapped, entry.Value));
            }
        }

        if (kept.Count > 0)
        {
            builder.SetNamedDestinations(kept);
        }
    }

    // 3.37.0 (D-434, 0.10): a page-label range from /PageLabels /Nums — the
    // first page it applies to and the label parts (style /S, prefix /P, the
    // numeric start /St, default 1).
    private readonly record struct PageLabelRange(int Start, PdfName? Style, PdfString? Prefix, int St);

    // 3.37.0 (0.10): carries /PageLabels through a rebuild. A page label is a
    // property of the page, so each page keeps its own label: every output
    // position is emitted as its own /Nums entry carrying the label its source
    // page had (for a rotate's identity order this reproduces the labels; for a
    // reorder it moves each label with its page). Dropped pages contribute none.
    private static void CarryPageLabels(PageBuilder builder, PdfDocument document, IReadOnlyList<int> newToSource)
    {
        List<PageLabelRange>? ranges = ReadPageLabels(document);
        if (ranges is null)
        {
            return;
        }

        PdfArray nums = new PdfArray(System.Array.Empty<PdfPrimitive>());
        for (int outPos = 0; outPos < newToSource.Count; outPos++)
        {
            if (ResolveLabel(ranges, newToSource[outPos], out PdfName? style, out PdfString? prefix, out int number))
            {
                nums.Add(new PdfInteger(outPos));
                nums.Add(BuildLabel(style, prefix, number));
            }
        }

        if (nums.Count > 0)
        {
            PdfDictionary pageLabels = new PdfDictionary();
            pageLabels.Set(PdfName.Intern("Nums"), nums);
            builder.SetPageLabels(pageLabels);
        }
    }

    private const int MaxNumberTreeDepth = 64;

    // Flattens the /PageLabels number tree (flat /Nums plus any /Kids, bounded)
    // into a sorted list of ranges, or null when the document has no page labels.
    private static List<PageLabelRange>? ReadPageLabels(PdfDocument document)
    {
        if (!document.Catalog.TryGetValue(PdfName.Intern("PageLabels"), out PdfPrimitive? labelsPrim)
            || labelsPrim is null
            || document.Objects.Resolve(labelsPrim) is not PdfDictionary pageLabels)
        {
            return null;
        }

        List<PageLabelRange> ranges = new List<PageLabelRange>();
        CollectNumberTree(pageLabels, document.Objects, ranges, 0);
        if (ranges.Count == 0)
        {
            return null;
        }

        ranges.Sort(static (a, b) => a.Start.CompareTo(b.Start));
        return ranges;
    }

    private static void CollectNumberTree(PdfDictionary node, PdfObjectStore store, List<PageLabelRange> into, int depth)
    {
        if (depth > MaxNumberTreeDepth)
        {
            return;
        }

        if (node.TryGetValue(PdfName.Intern("Nums"), out PdfPrimitive? numsPrim)
            && store.Resolve(numsPrim ?? PdfNull.Value) is PdfArray nums)
        {
            for (int i = 0; i + 1 < nums.Count; i += 2)
            {
                if (store.Resolve(nums[i]) is PdfInteger key && store.Resolve(nums[i + 1]) is PdfDictionary label)
                {
                    PdfName? style = ResolveEntry(label, "S", store) as PdfName;
                    PdfString? prefix = ResolveEntry(label, "P", store) as PdfString;
                    int st = ResolveEntry(label, "St", store) is PdfInteger start ? start.Value : 1;
                    into.Add(new PageLabelRange(key.Value, style, prefix, st));
                }
            }
        }

        if (node.TryGetValue(PdfName.Intern("Kids"), out PdfPrimitive? kidsPrim)
            && store.Resolve(kidsPrim ?? PdfNull.Value) is PdfArray kids)
        {
            for (int i = 0; i < kids.Count; i++)
            {
                if (store.Resolve(kids[i]) is PdfDictionary kid)
                {
                    CollectNumberTree(kid, store, into, depth + 1);
                }
            }
        }
    }

    private static PdfPrimitive ResolveEntry(PdfDictionary dict, string key, PdfObjectStore store) =>
        dict.TryGetValue(PdfName.Intern(key), out PdfPrimitive? value) ? store.Resolve(value ?? PdfNull.Value) : PdfNull.Value;

    // The label parts that apply to a source page: the range with the greatest
    // start not past the page, with the numeric value stepped from its /St.
    private static bool ResolveLabel(List<PageLabelRange> ranges, int page, out PdfName? style, out PdfString? prefix, out int number)
    {
        style = null;
        prefix = null;
        number = 0;

        PageLabelRange? applicable = null;
        foreach (PageLabelRange range in ranges)
        {
            if (range.Start <= page)
            {
                applicable = range;
            }
            else
            {
                break;
            }
        }

        if (applicable is PageLabelRange found)
        {
            style = found.Style;
            prefix = found.Prefix;
            number = found.St + (page - found.Start);
            return true;
        }

        return false;
    }

    // One /PageLabels /Nums label dictionary. /St is written only with a numeric
    // style and only when it is not the default of 1.
    private static PdfDictionary BuildLabel(PdfName? style, PdfString? prefix, int number)
    {
        PdfDictionary label = new PdfDictionary();
        if (style is not null)
        {
            label.Set(PdfName.Intern("S"), style);
            if (number != 1)
            {
                label.Set(PdfName.Intern("St"), number);
            }
        }

        if (prefix is not null)
        {
            label.Set(PdfName.Intern("P"), prefix);
        }

        return label;
    }

    // 3.37.0 (D-434, 0.10 merge-side): carries named destinations, page labels
    // and the document language across a merge, remapping each page reference to
    // the merged page order (source document d's pages start at pageOffsets[d]).
    // A named-destination name used by more than one source resolves
    // first-document-wins (a standard name-tree merge; renaming would need the
    // referencing links rewritten). Page-label ranges never clash — the offsets
    // keep each document's merged page indices distinct. (Merge keeps its own
    // /Info title handling via MergeOptions.DocumentTitles, so /Info is not
    // carried here.)
    private static void CarryMergedStructures(PageBuilder builder, IReadOnlyList<PdfDocument> documents, int[] pageOffsets)
    {
        for (int d = 0; d < documents.Count; d++)
        {
            if (documents[d].Catalog.TryGetValue(PdfName.Intern("Lang"), out PdfPrimitive? lang) && lang is not null)
            {
                builder.SetLanguage(documents[d].Objects.Resolve(lang));
                break;
            }
        }

        List<PageBuilder.KeptDestination> dests = new List<PageBuilder.KeptDestination>();
        HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
        for (int d = 0; d < documents.Count; d++)
        {
            foreach (KeyValuePair<string, PdfDestination> entry in DestinationReader.GetNamedDestinations(documents[d]))
            {
                if (entry.Value.PageIndex >= 0 && entry.Value.PageIndex < documents[d].PageCount && seen.Add(entry.Key))
                {
                    dests.Add(new PageBuilder.KeptDestination(entry.Key, pageOffsets[d] + entry.Value.PageIndex, entry.Value));
                }
            }
        }

        if (dests.Count > 0)
        {
            builder.SetNamedDestinations(dests);
        }

        PdfArray nums = new PdfArray(System.Array.Empty<PdfPrimitive>());
        for (int d = 0; d < documents.Count; d++)
        {
            List<PageLabelRange>? ranges = ReadPageLabels(documents[d]);
            if (ranges is null)
            {
                continue;
            }

            for (int p = 0; p < documents[d].PageCount; p++)
            {
                if (ResolveLabel(ranges, p, out PdfName? style, out PdfString? prefix, out int number))
                {
                    nums.Add(new PdfInteger(pageOffsets[d] + p));
                    nums.Add(BuildLabel(style, prefix, number));
                }
            }
        }

        if (nums.Count > 0)
        {
            PdfDictionary pageLabels = new PdfDictionary();
            pageLabels.Set(PdfName.Intern("Nums"), nums);
            builder.SetPageLabels(pageLabels);
        }
    }

    // 3.37.0 (D-434, 0.10): carries the single source document's language
    // (/Lang) and information dictionary (/Info — title, author, dates, …)
    // through a rotate/reorder rebuild, which previously dropped both. Neither
    // references a page, so there is nothing to remap; the values are resolved
    // (any indirect value inlined) and carried verbatim.
    private static void CarryLanguageAndInfo(PageBuilder builder, PdfDocument document)
    {
        if (document.Catalog.TryGetValue(PdfName.Intern("Lang"), out PdfPrimitive? lang) && lang is not null)
        {
            builder.SetLanguage(document.Objects.Resolve(lang));
        }

        if (document.Trailer.TryGetValue(PdfName.Intern("Info"), out PdfPrimitive? infoRef) && infoRef is not null
            && document.Objects.Resolve(infoRef) is PdfDictionary info && info.Count > 0)
        {
            PdfDictionary infoCopy = new PdfDictionary();
            foreach (KeyValuePair<PdfName, PdfPrimitive> entry in info)
            {
                infoCopy.Set(entry.Key, document.Objects.Resolve(entry.Value));
            }

            builder.SetDocumentInfo(infoCopy);
        }
    }

    // Rebuilds an outline subtree, mapping each item's source page index to its
    // output position (sourceToNew). An unresolved index, or one that maps to a
    // dropped page (-1), becomes a title-only bookmark.
    private static List<OutlineNode> RemapOutlineItems(IReadOnlyList<OutlineItem> items, int[] sourceToNew)
    {
        List<OutlineNode> result = new List<OutlineNode>(items.Count);
        foreach (OutlineItem item in items)
        {
            int mapped = item.DestinationPageIndex >= 0 && item.DestinationPageIndex < sourceToNew.Length
                ? sourceToNew[item.DestinationPageIndex]
                : -1;
            List<OutlineNode> children = RemapOutlineItems(item.Children, sourceToNew);
            result.Add(new OutlineNode(item.Title, mapped, children));
        }

        return result;
    }

    // ── Reorder ───────────────────────────────────────────────────────────

    /// <summary>
    /// Writes a new PDF with pages in the order specified by
    /// <paramref name="newOrder"/>.
    /// </summary>
    /// <param name="output">The stream to write the result to.</param>
    /// <param name="document">The source document.</param>
    /// <param name="newOrder">
    /// A permutation of zero-based page indices specifying the new order.
    /// Must contain exactly one entry per page.
    /// </param>
    /// <param name="preserveEncryption">
    /// A lock captured from the source
    /// (<see cref="Chuvadi.Pdf.Documents.PdfDocument.CaptureEncryptionLock"/>) to
    /// keep its encryption on the output (3.37.0, D-421); null writes the output
    /// unencrypted, as before.
    /// </param>
    /// <param name="allowSignatureInvalidation">When <see langword="false"/> (the default) and the source carries a digital signature, the write is refused with a <c>SignedDocumentModificationException</c>, because rewriting the file invalidates the signature; pass <see langword="true"/> to rewrite anyway, reporting the voided signature through <c>OnWarning</c> (3.37.0, D-530).</param>
    public static void ReorderPages(
        Stream output,
        PdfDocument document,
        IReadOnlyList<int> newOrder,
        SourceEncryptionLock? preserveEncryption = null,
        bool allowSignatureInvalidation = false)
    {
        PdfWriteGuard.Run(document, "written", () =>
        {
            if (output is null)
            {
                throw new ArgumentNullException(nameof(output));
            }

            if (document is null)
            {
                throw new ArgumentNullException(nameof(document));
            }

            if (newOrder is null)
            {
                throw new ArgumentNullException(nameof(newOrder));
            }

            if (newOrder.Count != document.PageCount)
            {
                throw new OperationsException(
                    $"newOrder has {newOrder.Count} entries but document has " +
                    $"{document.PageCount} pages.");
            }

            PageBuilder builder = new PageBuilder();
            builder.RegisterOptionalContent(0, document);

            foreach (int idx in newOrder)
            {
                if (idx < 0 || idx >= document.PageCount)
                {
                    throw new OperationsException(
                        $"Page index {idx} in newOrder is out of range [0, {document.PageCount}).");
                }

                builder.AddPage(document.Pages[idx], document.Objects);
            }

            PreserveStructures(builder, document, newOrder);
            builder.PreserveEncryption = preserveEncryption;
            WarnIfStructureTreeDropped(document);
            builder.Write(output);
        }, allowSignatureInvalidation: allowSignatureInvalidation);
    }

    // ── PageBuilder (private helper) ──────────────────────────────────────

    /// <summary>
    /// Accumulates page dictionaries and their referenced objects,
    /// then writes a complete self-contained PDF.
    /// </summary>
    private sealed class PageBuilder
    {
        private readonly List<PageEntry> _pages;

        // Re-based merged outline (top-level nodes), or null when no outline is
        // carried. Set by the outline-preserving Merge overload before Write.
        private List<OutlineNode>? _outlineRoots;

        // 3.37.0 (D-434, 0.10): the source document's language (/Lang) and
        // information dictionary (/Info — title and the rest of the metadata),
        // carried verbatim through a single-document rebuild so rotate/reorder
        // no longer drop them. Null when the source has none.
        private PdfPrimitive? _language;
        private PdfDictionary? _info;

        // 3.37.0 (D-434, 0.10): named destinations kept through a rebuild, each
        // with the OUTPUT page index its (remapped) target lands on and the
        // original view. Emitted as the catalog's /Names /Dests name tree so
        // that /GoTo links that reference a destination by name still resolve.
        private List<KeptDestination>? _namedDests;

        // 3.37.0 (D-434, 0.10): the output /PageLabels dictionary, built by the
        // caller (verbatim for an identity order, re-expressed for a reorder so
        // each page keeps its own label). Null when the source has none.
        private PdfDictionary? _pageLabels;

        internal readonly record struct KeptDestination(string Name, int OutputPageIndex, PdfDestination Destination);

        internal PageBuilder()
        {
            _pages = new List<PageEntry>();
        }

        internal int PageCount => _pages.Count;

        // 3.34.0 (D-335): the merged inputs' forms, how clashing names are
        // handled, and the output encryption (Merge only).
        private readonly List<FormSource> _formSources = new List<FormSource>();

        // (input, source annotation number) to the output page index, from
        // each added page's /Annots (first page wins).
        private readonly Dictionary<(int Doc, int Num), int> _annotPages = new Dictionary<(int Doc, int Num), int>();

        internal MergeFormFields FormFields { get; set; } = MergeFormFields.Drop;

        internal EncryptionOptions? Encryption { get; set; }

        internal SourceEncryptionLock? PreserveEncryption { get; set; }

        internal void AddFormSource(FormSource source)
        {
            _formSources.Add(source);
        }

        internal void SetOutline(List<OutlineNode> roots)
        {
            _outlineRoots = roots;
        }

        // 3.37.0 (0.10): carry the source /Lang verbatim (already resolved).
        internal void SetLanguage(PdfPrimitive language)
        {
            _language = language;
        }

        // 3.37.0 (0.10): carry the source /Info dictionary verbatim (its values
        // already resolved/inlined by the caller, which holds the resolver).
        internal void SetDocumentInfo(PdfDictionary info)
        {
            _info = info;
        }

        // 3.37.0 (0.10): carry the source's named destinations, already remapped
        // to output page indices (destinations whose page was dropped are not in
        // the list).
        internal void SetNamedDestinations(List<KeptDestination> destinations)
        {
            _namedDests = destinations;
        }

        // 3.37.0 (0.10): carry the output /PageLabels dictionary (already built
        // and remapped by the caller).
        internal void SetPageLabels(PdfDictionary pageLabels)
        {
            _pageLabels = pageLabels;
        }

        // Builds the catalog /Names value carrying a /Dests name tree. A single
        // leaf node whose /Names array lists (key, destination) pairs sorted by
        // key, as a name tree requires (PDF 32000-1:2008 §7.9.6). Each value is
        // an explicit destination array pointing at the output page.
        private static PdfDictionary BuildNamesTree(List<KeptDestination> destinations, List<PdfObjectId> pageIds)
        {
            List<KeptDestination> sorted = new List<KeptDestination>(destinations);
            sorted.Sort(static (a, b) => string.CompareOrdinal(a.Name, b.Name));

            PdfArray names = new PdfArray(Array.Empty<PdfPrimitive>());
            foreach (KeptDestination kept in sorted)
            {
                names.Add(new PdfString(Encoding.Latin1.GetBytes(kept.Name)));
                names.Add(EncodeDestination(kept.Destination, new PdfReference(pageIds[kept.OutputPageIndex])));
            }

            PdfDictionary destsTree = new PdfDictionary();
            destsTree.Set(PdfName.Intern("Names"), names);

            PdfDictionary namesDict = new PdfDictionary();
            namesDict.Set(PdfName.Intern("Dests"), destsTree);
            return namesDict;
        }

        // Encodes a resolved destination back to an explicit destination array
        // [page /Kind params …] (PDF 32000-1:2008 Table 151), pointing at pageRef.
        private static PdfArray EncodeDestination(PdfDestination destination, PdfReference pageRef)
        {
            List<PdfPrimitive> items = new List<PdfPrimitive> { pageRef };
            switch (destination.Kind)
            {
                case PdfDestinationKind.Fit:
                    items.Add(PdfName.Intern("Fit"));
                    break;
                case PdfDestinationKind.FitB:
                    items.Add(PdfName.Intern("FitB"));
                    break;
                case PdfDestinationKind.FitH:
                    items.Add(PdfName.Intern("FitH"));
                    items.Add(Coord(destination.Top));
                    break;
                case PdfDestinationKind.FitBH:
                    items.Add(PdfName.Intern("FitBH"));
                    items.Add(Coord(destination.Top));
                    break;
                case PdfDestinationKind.FitV:
                    items.Add(PdfName.Intern("FitV"));
                    items.Add(Coord(destination.Left));
                    break;
                case PdfDestinationKind.FitBV:
                    items.Add(PdfName.Intern("FitBV"));
                    items.Add(Coord(destination.Left));
                    break;
                case PdfDestinationKind.FitR:
                    items.Add(PdfName.Intern("FitR"));
                    items.Add(Coord(destination.Left));
                    items.Add(Coord(destination.Bottom));
                    items.Add(Coord(destination.Right));
                    items.Add(Coord(destination.Top));
                    break;
                default:
                    items.Add(PdfName.Intern("XYZ"));
                    items.Add(Coord(destination.Left));
                    items.Add(Coord(destination.Top));
                    items.Add(Coord(destination.Zoom));
                    break;
            }

            return new PdfArray(items.ToArray());
        }

        // A destination coordinate or zoom becomes a PdfReal, or PdfNull when
        // absent ("leave unchanged", PDF 32000-1:2008 §12.3.2.2).
        private static PdfPrimitive Coord(double? value)
        {
            return value is double d ? new PdfReal(d) : PdfNull.Value;
        }

        // OPS-02: the optional-content properties of each source document, kept
        // so the output catalog can carry /OCProperties. Without it a viewer
        // defaults every layer to on, turning hidden layers visible after a
        // page operation. Keyed by the same document index as the remap.
        private readonly Dictionary<int, OcSource> _ocSources = new Dictionary<int, OcSource>();

        private readonly record struct OcSource(PdfDictionary Properties, IPdfObjectResolver Resolver);

        private static readonly PdfName OcProperties = PdfName.Intern("OCProperties");
        private static readonly PdfName OcgsKey = PdfName.Intern("OCGs");
        private static readonly PdfName DefaultConfig = PdfName.Intern("D");
        private static readonly PdfName OcName = PdfName.Intern("Name");
        private static readonly PdfName BaseState = PdfName.Intern("BaseState");
        private static readonly PdfName OffKey = PdfName.Intern("OFF");
        private static readonly PdfName OrderKey = PdfName.Intern("Order");

        // Records a source document's /OCProperties against its document index
        // (OPS-02). Called once per distinct source; later calls for the same
        // index, and documents without optional content, are ignored.
        internal void RegisterOptionalContent(int docIndex, PdfDocument document)
        {
            if (_ocSources.ContainsKey(docIndex))
            {
                return;
            }

            if (document.Catalog.TryGetValue(OcProperties, out PdfPrimitive? value) && value is not null
                && document.Objects.Resolve(value) is PdfDictionary properties)
            {
                _ocSources[docIndex] = new OcSource(properties, document.Objects);
            }
        }

        internal void AddPage(PdfPage page, IPdfObjectResolver resolver, int docIndex = 0)
        {
            AddPageWithRotation(page, resolver, page.Rotate, docIndex);
        }

        internal void AddPageWithRotation(
            PdfPage page,
            IPdfObjectResolver resolver,
            int rotate,
            int docIndex = 0)
        {
            // Deep-copy the page dictionary, stripping /Parent (will be rewritten).
            PdfDictionary pageCopy = ObjectImporter.CopyDictionary(page.Dictionary);
            pageCopy.Set(PdfName.Type, PdfName.Page);
            pageCopy.Set(PdfName.Intern("Rotate"), rotate);

            // Remove /Parent — we will set it when building the page tree.
            if (pageCopy.ContainsKey(PdfName.Parent))
            {
                pageCopy.Set(PdfName.Parent, PdfNull.Value);
            }

            // 3.34.0: attributes the page inherits from its page-tree nodes
            // (§7.7.3.4: /Resources, /MediaBox, /CropBox; /Rotate is set
            // above) are written on the page itself, since the new page tree
            // does not carry them. Before, a page that inherited them lost
            // its fonts and images and was given US Letter (found by the
            // before/after run on the Phase B test bench's Govdocs1 files).
            PdfDictionary inherited = new PdfDictionary();
            foreach (PdfName key in InheritedPageKeys)
            {
                if (!pageCopy.ContainsKey(key) && FindInherited(page.Dictionary, resolver, key) is PdfPrimitive value)
                {
                    pageCopy.Set(key, value);
                    inherited.Set(key, value);
                }
            }

            // Copy referenced objects (Resources, Contents). 3.35.0 (OPS-01):
            // a reference to a page is not followed; Write points it at the
            // copy of that page when it is kept, and at nothing when it is
            // not, so a removed page never reaches the output.
            List<PdfIndirectObject> referencedObjects = new List<PdfIndirectObject>();
            HashSet<int> visited = new HashSet<int>();
            Dictionary<int, PdfDictionary> pageRefs = new Dictionary<int, PdfDictionary>();
            ObjectImporter.CollectReferences(page.Dictionary, resolver, referencedObjects, visited, pageRefs);
            ObjectImporter.CollectReferences(inherited, resolver, referencedObjects, visited, pageRefs);
            foreach (KeyValuePair<int, PdfDictionary> pageRef in pageRefs)
            {
                _pageRefs.TryAdd((docIndex, pageRef.Key), pageRef.Value);
            }

            if (resolver.Resolve(page.Dictionary.TryGetValue(PdfName.Intern("Annots"), out PdfPrimitive? annots) ? annots : PdfNull.Value) is PdfArray annotArray)
            {
                for (int a = 0; a < annotArray.Count; a++)
                {
                    if (annotArray[a] is PdfReference annotRef)
                    {
                        _annotPages.TryAdd((docIndex, annotRef.ObjectId.ObjectNumber), _pages.Count);
                    }
                }
            }

            _pages.Add(new PageEntry(pageCopy, referencedObjects, docIndex, page.Dictionary));
        }

        // References to pages met while copying, by (input, object number).
        private readonly Dictionary<(int Doc, int Num), PdfDictionary> _pageRefs = new Dictionary<(int Doc, int Num), PdfDictionary>();

        private static readonly PdfName[] InheritedPageKeys =
        {
            PdfName.Intern("Resources"),
            PdfName.Intern("MediaBox"),
            PdfName.Intern("CropBox"),
        };

        // The value of an inheritable key on the nearest page-tree ancestor,
        // as written there (a reference stays a reference), or null.
        private static PdfPrimitive? FindInherited(PdfDictionary page, IPdfObjectResolver resolver, PdfName key)
        {
            HashSet<PdfDictionary> seen = new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance) { page };
            PdfDictionary current = page;
            while (current.TryGetValue(PdfName.Parent, out PdfPrimitive? parentRef)
                && resolver.Resolve(parentRef) is PdfDictionary parent
                && seen.Add(parent))
            {
                if (parent.TryGetValue(key, out PdfPrimitive? value))
                {
                    return value;
                }

                current = parent;
            }

            return null;
        }

        // Builds the output catalog's /OCProperties from the registered source
        // documents (OPS-02): the layers the written pages actually use, with a
        // default configuration whose /OFF list and /Order are carried (merge:
        // unioned, first document's /Name kept), alternate /Configs dropped. A
        // layer the pages do not use is left out. Returns null when no written
        // page uses any optional content. References point at the already-copied
        // layer objects by their remapped numbers.
        private PdfDictionary? BuildOptionalContent(
            Dictionary<(int Doc, int Num), int> idRemap, HashSet<(int Doc, int Num)> written)
        {
            if (_ocSources.Count == 0)
            {
                return null;
            }

            List<int> order = new List<int>(_ocSources.Keys);
            order.Sort();

            List<PdfPrimitive> ocgs = new List<PdfPrimitive>();
            HashSet<int> ocgNumbers = new HashSet<int>();
            List<PdfPrimitive> off = new List<PdfPrimitive>();
            HashSet<int> offNumbers = new HashSet<int>();
            PdfArray orderArray = new PdfArray([]);
            PdfString? name = null;
            PdfName? baseState = null;

            foreach (int docIndex in order)
            {
                OcSource source = _ocSources[docIndex];
                if (source.Resolver.Resolve(Lookup(source.Properties, OcgsKey)) is PdfArray declared)
                {
                    foreach (PdfPrimitive item in declared)
                    {
                        if (TryUsedLayer(item, docIndex, idRemap, written, out int newNum) && ocgNumbers.Add(newNum))
                        {
                            ocgs.Add(new PdfReference(new PdfObjectId(newNum, 0)));
                        }
                    }
                }

                if (source.Resolver.Resolve(Lookup(source.Properties, DefaultConfig)) is not PdfDictionary config)
                {
                    continue;
                }

                if (name is null && config.TryGetValue(OcName, out PdfPrimitive? configName) && configName is PdfString nameString)
                {
                    name = nameString;
                }

                if (baseState is null && config.TryGetValue(BaseState, out PdfPrimitive? configBase) && configBase is PdfName baseName)
                {
                    baseState = baseName;
                }

                if (source.Resolver.Resolve(Lookup(config, OffKey)) is PdfArray offArray)
                {
                    foreach (PdfPrimitive item in offArray)
                    {
                        if (TryUsedLayer(item, docIndex, idRemap, written, out int newNum) && offNumbers.Add(newNum))
                        {
                            off.Add(new PdfReference(new PdfObjectId(newNum, 0)));
                        }
                    }
                }

                if (source.Resolver.Resolve(Lookup(config, OrderKey)) is PdfArray configOrder)
                {
                    RemapOrder(configOrder, docIndex, source.Resolver, idRemap, written, orderArray);
                }
            }

            if (ocgNumbers.Count == 0)
            {
                return null;
            }

            PdfDictionary defaultConfig = new PdfDictionary();
            if (name is not null)
            {
                defaultConfig.Set(OcName, name);
            }

            if (baseState is not null)
            {
                defaultConfig.Set(BaseState, baseState);
            }

            if (off.Count > 0)
            {
                defaultConfig.Set(OffKey, new PdfArray(off.ToArray()));
            }

            if (orderArray.Count > 0)
            {
                defaultConfig.Set(OrderKey, orderArray);
            }

            PdfDictionary properties = new PdfDictionary();
            properties.Set(OcgsKey, new PdfArray(ocgs.ToArray()));
            properties.Set(DefaultConfig, defaultConfig);
            return properties;
        }

        private static PdfPrimitive Lookup(PdfDictionary dict, PdfName key) =>
            dict.TryGetValue(key, out PdfPrimitive? value) && value is not null ? value : PdfNull.Value;

        // True when the item is a reference to a layer object that a written
        // page uses, giving its remapped output object number.
        private static bool TryUsedLayer(
            PdfPrimitive item, int docIndex, Dictionary<(int Doc, int Num), int> idRemap,
            HashSet<(int Doc, int Num)> written, out int newNum)
        {
            newNum = 0;
            if (item is PdfReference reference
                && written.Contains((docIndex, reference.ObjectId.ObjectNumber))
                && idRemap.TryGetValue((docIndex, reference.ObjectId.ObjectNumber), out int mapped))
            {
                newNum = mapped;
                return true;
            }

            return false;
        }

        // Copies a /D /Order array (a possibly-nested list of layer references,
        // sub-group arrays and title strings), keeping its structure, remapping
        // used-layer references and dropping references to layers no written
        // page uses. An empty sub-group is left out.
        private static void RemapOrder(
            PdfArray source, int docIndex, IPdfObjectResolver resolver,
            Dictionary<(int Doc, int Num), int> idRemap, HashSet<(int Doc, int Num)> written, PdfArray into)
        {
            foreach (PdfPrimitive item in source)
            {
                if (item is PdfReference reference && resolver.Resolve(reference) is PdfArray nestedIndirect)
                {
                    PdfArray sub = new PdfArray([]);
                    RemapOrder(nestedIndirect, docIndex, resolver, idRemap, written, sub);
                    if (sub.Count > 0)
                    {
                        into.Add(sub);
                    }
                }
                else if (item is PdfReference)
                {
                    if (TryUsedLayer(item, docIndex, idRemap, written, out int newNum))
                    {
                        into.Add(new PdfReference(new PdfObjectId(newNum, 0)));
                    }
                }
                else if (item is PdfArray nested)
                {
                    PdfArray sub = new PdfArray([]);
                    RemapOrder(nested, docIndex, resolver, idRemap, written, sub);
                    if (sub.Count > 0)
                    {
                        into.Add(sub);
                    }
                }
                else if (item is PdfString title)
                {
                    into.Add(title);
                }
            }
        }

        internal void Write(Stream output)
        {
            // Assign object numbers.
            // Layout:
            //   1 = Catalog
            //   2 = Pages root
            //   3..N = page objects
            //   N+1.. = referenced objects (Resources, Contents streams, etc.)
            List<PdfIndirectObject> allObjects = new List<PdfIndirectObject>();

            PdfObjectId catalogId = new PdfObjectId(1, 0);
            PdfObjectId pagesId = new PdfObjectId(2, 0);

            int nextId = 3;

            // Assign IDs to page dicts.
            List<PdfObjectId> pageIds = new List<PdfObjectId>();

            foreach (PageEntry entry in _pages)
            {
                PdfObjectId id = new PdfObjectId(nextId++, 0);
                pageIds.Add(id);
            }

            // Assign IDs to all referenced objects, building a remap table.
            // Keyed by (source document, original object number): object
            // numbers are per-document, so two inputs can legitimately reuse
            // the same number for different objects. Keying on the bare number
            // collapsed those distinct objects into one — corrupting pages
            // whose content streams happened to share a number across inputs.
            Dictionary<(int Doc, int Num), int> idRemap =
                new Dictionary<(int Doc, int Num), int>();

            foreach (PageEntry entry in _pages)
            {
                foreach (PdfIndirectObject refObj in entry.ReferencedObjects)
                {
                    (int, int) key = (entry.DocIndex, refObj.Id.ObjectNumber);
                    if (!idRemap.ContainsKey(key))
                    {
                        idRemap[key] = nextId++;
                    }
                }
            }

            foreach (FormSource form in _formSources)
            {
                foreach (PdfIndirectObject refObj in form.Objects)
                {
                    idRemap.TryAdd((form.DocIndex, refObj.Id.ObjectNumber), nextId++);
                }
            }

            // Build Pages root.
            PdfArray kidsArray = new PdfArray([]);

            foreach (PdfObjectId pid in pageIds)
            {
                kidsArray.Add(new PdfReference(pid));
            }

            // 3.35.0 (OPS-01): a reference to a kept page now names its copy
            // (a link to it works); one to a page not kept is written as null.
            foreach (KeyValuePair<(int Doc, int Num), PdfDictionary> pageRef in _pageRefs)
            {
                for (int i = 0; i < _pages.Count; i++)
                {
                    if (_pages[i].DocIndex == pageRef.Key.Doc && ReferenceEquals(_pages[i].Source, pageRef.Value))
                    {
                        idRemap[pageRef.Key] = pageIds[i].ObjectNumber;
                        break;
                    }
                }
            }

            PdfDictionary pagesDict = new PdfDictionary();
            pagesDict.Set(PdfName.Type, PdfName.Pages);
            pagesDict.Set(PdfName.Kids, kidsArray);
            pagesDict.Set(PdfName.Count, _pages.Count);
            allObjects.Add(new PdfIndirectObject(pagesId, pagesDict));

            // Build page objects, fixing /Parent and remapping references.
            for (int i = 0; i < _pages.Count; i++)
            {
                // _pages[i].PageDict is already detached from the source
                // (deep-copied in AddPage). Deep-copy again with the remap to
                // produce the final renumbered page, then set /Parent.
                PdfDictionary pageDict =
                    (PdfDictionary)ObjectImporter.DeepCopyPrimitive(
                        _pages[i].PageDict, _pages[i].DocIndex, idRemap, nullUnmapped: true);
                pageDict.Set(PdfName.Parent, new PdfReference(pagesId));
                allObjects.Add(new PdfIndirectObject(pageIds[i], pageDict));
            }

            // Add referenced objects with remapped IDs.
            HashSet<(int Doc, int Num)> addedOriginals = new HashSet<(int Doc, int Num)>();

            foreach (PageEntry entry in _pages)
            {
                foreach (PdfIndirectObject refObj in entry.ReferencedObjects)
                {
                    (int, int) key = (entry.DocIndex, refObj.Id.ObjectNumber);
                    if (addedOriginals.Contains(key))
                    {
                        continue;
                    }

                    addedOriginals.Add(key);
                    int newId = idRemap[key];
                    PdfPrimitive valueCopy =
                        ObjectImporter.DeepCopyPrimitive(refObj.Value, entry.DocIndex, idRemap, nullUnmapped: true);
                    allObjects.Add(new PdfIndirectObject(new PdfObjectId(newId, 0), valueCopy));
                }
            }

            foreach (FormSource form in _formSources)
            {
                foreach (PdfIndirectObject refObj in form.Objects)
                {
                    if (addedOriginals.Add((form.DocIndex, refObj.Id.ObjectNumber)))
                    {
                        PdfPrimitive valueCopy = ObjectImporter.DeepCopyPrimitive(refObj.Value, form.DocIndex, idRemap, nullUnmapped: true);
                        allObjects.Add(new PdfIndirectObject(
                            new PdfObjectId(idRemap[(form.DocIndex, refObj.Id.ObjectNumber)], 0), valueCopy));
                    }
                }
            }

            // Build catalog.
            PdfDictionary catalogDict = new PdfDictionary();
            catalogDict.Set(PdfName.Type, PdfName.Catalog);
            catalogDict.Set(PdfName.Pages, new PdfReference(pagesId));

            // Carry merged outlines (already re-based to merged page offsets).
            // Allocated last so outline object numbers follow the page and
            // referenced objects.
            if (_outlineRoots is not null && _outlineRoots.Count > 0)
            {
                PdfObjectId outlineRootId =
                    BuildOutlineObjects(_outlineRoots, pageIds, allObjects, ref nextId);
                catalogDict.Set(PdfName.Outlines, new PdfReference(outlineRootId));
            }

            if (FormFields != MergeFormFields.Drop && _formSources.Count > 0)
            {
                Dictionary<(int Doc, int Num), PdfReference> widgetPages = new Dictionary<(int Doc, int Num), PdfReference>();
                foreach (KeyValuePair<(int Doc, int Num), int> annot in _annotPages)
                {
                    widgetPages[annot.Key] = new PdfReference(pageIds[annot.Value]);
                }

                PdfDictionary? acroForm = MergedAcroForm.Build(_formSources, FormFields, allObjects, idRemap, widgetPages, ref nextId);
                if (acroForm is not null)
                {
                    catalogDict.Set(PdfName.Intern("AcroForm"), acroForm);
                }
            }

            // OPS-02: carry the layers the written pages use, so a hidden layer
            // stays hidden instead of defaulting to visible.
            PdfDictionary? optionalContent = BuildOptionalContent(idRemap, addedOriginals);
            if (optionalContent is not null)
            {
                catalogDict.Set(OcProperties, optionalContent);
            }

            // 3.37.0 (0.10): carry the source document's language.
            if (_language is not null)
            {
                catalogDict.Set(PdfName.Intern("Lang"), _language);
            }

            // 3.37.0 (0.10): re-emit the named destinations as a /Names /Dests
            // name tree, each pointing at its remapped output page. Links that
            // reference a destination by name keep working.
            if (_namedDests is not null && _namedDests.Count > 0)
            {
                catalogDict.Set(PdfName.Intern("Names"), BuildNamesTree(_namedDests, pageIds));
            }

            // 3.37.0 (0.10): carry the (remapped) page labels.
            if (_pageLabels is not null)
            {
                catalogDict.Set(PdfName.Intern("PageLabels"), _pageLabels);
            }

            allObjects.Add(new PdfIndirectObject(catalogId, catalogDict));

            // Build trailer.
            PdfDictionary trailer = new PdfDictionary();
            trailer.Set(PdfName.Root, new PdfReference(catalogId));

            // 3.37.0 (0.10): carry the source /Info (title and the rest of the
            // document metadata) as its own indirect object.
            if (_info is not null && _info.Count > 0)
            {
                PdfObjectId infoId = new PdfObjectId(nextId++, 0);
                allObjects.Add(new PdfIndirectObject(infoId, _info));
                trailer.Set(PdfName.Intern("Info"), new PdfReference(infoId));
            }

            PdfWriter.Write(output, allObjects, trailer, Encryption, preserveEncryption: PreserveEncryption);
        }

        // ── Object collection ──────────────────────────────────────────────

    }

    private sealed class PageEntry
    {
        internal PageEntry(
            PdfDictionary pageDict,
            List<PdfIndirectObject> referencedObjects,
            int docIndex,
            PdfDictionary source)
        {
            PageDict = pageDict;
            ReferencedObjects = referencedObjects;
            DocIndex = docIndex;
            Source = source;
        }

        // The source page dictionary, to recognise references to it.
        internal PdfDictionary Source { get; }

        internal PdfDictionary PageDict { get; }
        internal List<PdfIndirectObject> ReferencedObjects { get; }
        internal int DocIndex { get; }
    }

    // A node in the re-based merged outline tree: a title, the merged (global)
    // destination page index (-1 when none), and nested children. Ids are
    // assigned at write time so sibling/child links can be wired before the
    // item dictionaries are built.
    private sealed class OutlineNode
    {
        internal OutlineNode(string title, int pageIndex, List<OutlineNode> children)
        {
            Title = title;
            PageIndex = pageIndex;
            Children = children;
        }

        internal string Title { get; }
        internal int PageIndex { get; }
        internal List<OutlineNode> Children { get; }
        internal PdfObjectId Id { get; set; }
    }

    // Allocates the root /Outlines id and one id per node, builds every item
    // dictionary against the merged page ids, appends them to allObjects, and
    // returns the root id. Mirrors OutlineWriter's First/Last/Next/Prev/Parent/
    // Count wiring (PDF 32000-1:2008 §12.3.3).
    private static PdfObjectId BuildOutlineObjects(
        List<OutlineNode> roots,
        List<PdfObjectId> pageIds,
        List<PdfIndirectObject> allObjects,
        ref int nextId)
    {
        PdfObjectId rootId = new PdfObjectId(nextId++, 0);
        AssignOutlineIds(roots, ref nextId);
        int topVisible = BuildOutlineLevel(roots, rootId, pageIds, allObjects);

        PdfDictionary outlines = new PdfDictionary();
        outlines.Set(PdfName.Type, PdfName.Outlines);

        if (roots.Count > 0)
        {
            outlines.Set(PdfName.Intern("First"), new PdfReference(roots[0].Id));
            outlines.Set(PdfName.Intern("Last"), new PdfReference(roots[^1].Id));
        }

        outlines.Set(PdfName.Count, topVisible);
        allObjects.Add(new PdfIndirectObject(rootId, outlines));
        return rootId;
    }

    // Pre-order id assignment so every Next/Prev/First/Last reference resolves.
    private static void AssignOutlineIds(List<OutlineNode> siblings, ref int nextId)
    {
        for (int i = 0; i < siblings.Count; i++)
        {
            siblings[i].Id = new PdfObjectId(nextId++, 0);
            AssignOutlineIds(siblings[i].Children, ref nextId);
        }
    }

    // Emits the item dictionaries for one sibling list; returns the count of
    // visible items at this level for the parent's /Count.
    private static int BuildOutlineLevel(
        List<OutlineNode> siblings,
        PdfObjectId parentId,
        List<PdfObjectId> pageIds,
        List<PdfIndirectObject> allObjects)
    {
        for (int i = 0; i < siblings.Count; i++)
        {
            OutlineNode node = siblings[i];
            PdfDictionary item = new PdfDictionary();

            item.Set(PdfName.Intern("Title"), EncodeOutlineTitle(node.Title));
            item.Set(PdfName.Parent, new PdfReference(parentId));

            if (i > 0)
            {
                item.Set(PdfName.Intern("Prev"), new PdfReference(siblings[i - 1].Id));
            }

            if (i < siblings.Count - 1)
            {
                item.Set(PdfName.Intern("Next"), new PdfReference(siblings[i + 1].Id));
            }

            // Explicit [pageRef /Fit] destination; skipped (title-only) when the
            // re-based index is unresolved or out of range, so a bad entry never
            // produces a dangling reference.
            if (node.PageIndex >= 0 && node.PageIndex < pageIds.Count)
            {
                PdfArray dest = new PdfArray([
                    new PdfReference(pageIds[node.PageIndex]),
                    PdfName.Intern("Fit"),
                ]);
                item.Set(PdfName.Intern("Dest"), dest);
            }

            if (node.Children.Count > 0)
            {
                int childVisible = BuildOutlineLevel(node.Children, node.Id, pageIds, allObjects);
                item.Set(PdfName.Intern("First"), new PdfReference(node.Children[0].Id));
                item.Set(PdfName.Intern("Last"), new PdfReference(node.Children[^1].Id));

                // Negative /Count means the sub-tree is closed (collapsed).
                item.Set(PdfName.Count, -childVisible);
            }

            allObjects.Add(new PdfIndirectObject(node.Id, item));
        }

        return siblings.Count;
    }

    // Encodes an outline title as a PDF text string: PDFDocEncoding (Latin-1)
    // when every character fits in a byte, otherwise UTF-16BE with a leading
    // FE FF byte-order mark (PDF 32000-1:2008 §7.9.2.2). This preserves Indic /
    // CJK / other non-Latin1 titles, which a plain Latin-1 string would lose.
    private static PdfString EncodeOutlineTitle(string title)
    {
        bool needsUtf16 = false;

        for (int i = 0; i < title.Length; i++)
        {
            if (title[i] > 0xFF)
            {
                needsUtf16 = true;
                break;
            }
        }

        if (!needsUtf16)
        {
            return new PdfString(title);
        }

        byte[] utf16 = Encoding.BigEndianUnicode.GetBytes(title);
        byte[] bytes = new byte[utf16.Length + 2];
        bytes[0] = 0xFE;
        bytes[1] = 0xFF;
        Array.Copy(utf16, 0, bytes, 2, utf16.Length);
        return new PdfString(bytes);
    }

    // The distinct source documents of an assembly, for PdfWriteGuard.
    private static IEnumerable<PdfDocument> SourcesOf(IReadOnlyList<PageSelector>? pages)
    {
        if (pages is null)
        {
            yield break;
        }

        foreach (PageSelector page in pages)
        {
            yield return page.Document;
        }
    }
}
