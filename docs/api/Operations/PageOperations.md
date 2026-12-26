# PageOperations

**Class** in `Chuvadi.Pdf.Operations` (Operations)

Provides static methods for high-level PDF page operations: merge, split, delete, rotate, and reorder.

```csharp
public static class PageOperations
```

## Remarks

All operations work at the PDF object-graph level — they copy and reassemble page dictionaries without modifying content streams. Each method writes a new PDF to the supplied output stream using `PdfWriter`. The input documents are not modified. PDF 32000-1:2008 §7.7.3 — Page tree nodes and page objects.

## Methods

### `Assemble`

__static__

```csharp
static void Assemble(Stream output, IReadOnlyList<PageSelector> pages) => Assemble(output, pages, null, false)
```

Binary-compatibility overload for 3.36.0 callers; forwards to the 3.37.0 signature with its defaults (D-535, P-1).

### `DeletePages`

__static__

```csharp
static void DeletePages(Stream output, PdfDocument document, IEnumerable<int> pageIndices) => DeletePages(output, document, pageIndices, null, false)
```

Binary-compatibility overload for 3.36.0 callers; forwards to the 3.37.0 signature with its defaults (D-535, P-1).

### `ExtractPages`

__static__

```csharp
static void ExtractPages(Stream output, PdfDocument document, int startIndex, int count) => ExtractPages(output, document, startIndex, count, null, false)
```

Binary-compatibility overload for 3.36.0 callers; forwards to the 3.37.0 signature with its defaults (D-535, P-1).

### `Merge`

__static__

```csharp
static void Merge(Stream output, IReadOnlyList<PdfDocument> documents, MergeOptions options) => Merge(output, documents, options, false)
```

Binary-compatibility overload for 3.36.0 callers; forwards to the 3.37.0 signature with its defaults (D-535, P-1).

### `ReorderPages`

__static__

```csharp
static void ReorderPages(Stream output, PdfDocument document, IReadOnlyList<int> newOrder) => ReorderPages(output, document, newOrder, null, false)
```

Binary-compatibility overload for 3.36.0 callers; forwards to the 3.37.0 signature with its defaults (D-535, P-1).

### `RotatePages`

__static__

```csharp
static void RotatePages(Stream output, PdfDocument document, int degrees, IEnumerable<int>? pageIndices) => RotatePages(output, document, degrees, pageIndices, null, false)
```

Binary-compatibility overload for 3.36.0 callers; forwards to the 3.37.0 signature with its defaults (D-535, P-1).

### `SplitPages`

__static__

```csharp
static List<MemoryStream> SplitPages(PdfDocument document) => SplitPages(document, null, false)
```

Binary-compatibility overload for 3.36.0 callers; forwards to the 3.37.0 signature with its defaults (D-535, P-1).

### `Merge`

__static__

```csharp
static void Merge(Stream output, params PdfDocument[] documents)
```

Merges two or more PDF documents into a single output stream. Pages appear in the order of the input documents.

**Parameters**

- `output` — The stream to write the merged PDF to.
- `documents` — The documents to merge, in order. <exception cref="ArgumentNullException"> Thrown when `output` or `documents` is null. </exception> <exception cref="OperationsException"> Thrown when any document has no pages or an invalid structure. </exception>

### `Merge`

__static__

```csharp
static void Merge(Stream output, IReadOnlyList<PdfDocument> documents, MergeOptions options, bool allowSignatureInvalidation = false)
```

Merges two or more PDF documents into a single output stream, optionally carrying each input's outline (bookmarks) into the result with page indices re-based to the merged offsets. Pages appear in the order of the input documents.

**Parameters**

- `output` — The stream to write the merged PDF to.
- `documents` — The documents to merge, in order.
- `options` — Options controlling outline preservation. <exception cref="ArgumentNullException"> Thrown when `output`, `documents`, or `options` is null. </exception> <exception cref="OperationsException"> Thrown when the document list is empty or contains a null document. </exception>
- `allowSignatureInvalidation` — When `false` (the default) and the source carries a digital signature, the write is refused with a `SignedDocumentModificationException`, because rewriting the file invalidates the signature; pass `true` to rewrite anyway, reporting the voided signature through `OnWarning` (3.37.0, D-530).

### `Assemble`

__static__

```csharp
static void Assemble(Stream output, IReadOnlyList<PageSelector> pages, SourceEncryptionLock? preserveEncryption = null, bool allowSignatureInvalidation = false)
```

Assembles a new PDF from an ordered list of source pages, each identified by a `PageSelector`. Unlike `ReorderPages(System.IO.Stream, Chuvadi.Pdf.Documents.PdfDocument, System.Collections.Generic.IReadOnlyList{int})` (a single-document permutation), the same page may appear any number of times and selectors may interleave pages from different source documents, all in one write. Output page order is exactly the order of `pages`.

**Parameters**

- `output` — The stream to write the assembled PDF to.
- `pages` — The ordered source pages; duplicates are allowed.
- `preserveEncryption` — A lock captured from one of the sources (`Chuvadi.Pdf.Documents.PdfDocument.CaptureEncryptionLock`) to encrypt the output with that source's protection (3.37.0, D-421). Null (the default) writes the output unencrypted; when null and the sources carry different encryption, `EncryptionLockMismatchException` is thrown rather than silently writing a decrypted join. <exception cref="ArgumentNullException"> Thrown when `output` or `pages` is null. </exception> <exception cref="OperationsException"> Thrown when the list is empty, a selector has a null document, or a page index is out of range for its source document. </exception> <exception cref="EncryptionLockMismatchException"> Thrown when `preserveEncryption` is null and the sources carry different source encryption. </exception>
- `allowSignatureInvalidation` — When `false` (the default) and the source carries a digital signature, the write is refused with a `SignedDocumentModificationException`, because rewriting the file invalidates the signature; pass `true` to rewrite anyway, reporting the voided signature through `OnWarning` (3.37.0, D-530).

### `SplitPages`

__static__

```csharp
static List<MemoryStream> SplitPages(PdfDocument document, SourceEncryptionLock? preserveEncryption = null, bool allowSignatureInvalidation = false)
```

Splits a document into individual single-page PDFs.

**Parameters**

- `document` — The document to split.
- `preserveEncryption` — A lock captured from the source (`Chuvadi.Pdf.Documents.PdfDocument.CaptureEncryptionLock`) to keep its encryption on each single-page output (3.37.0, D-421); null writes the pages unencrypted, as before.
- `allowSignatureInvalidation` — When `false` (the default) and the source carries a digital signature, the write is refused with a `SignedDocumentModificationException`, because rewriting the file invalidates the signature; pass `true` to rewrite anyway, reporting the voided signature through `OnWarning` (3.37.0, D-530).

**Returns:** A list of `MemoryStream` objects, one per page, each containing a valid single-page PDF.

### `ExtractPages`

__static__

```csharp
static void ExtractPages(Stream output, PdfDocument document, int startIndex, int count, SourceEncryptionLock? preserveEncryption = null, bool allowSignatureInvalidation = false)
```

Extracts a contiguous range of pages from a document into a new PDF.

**Parameters**

- `output` — The stream to write the extracted pages to.
- `document` — The source document.
- `startIndex` — Zero-based index of the first page to include.
- `count` — The number of pages to include.
- `preserveEncryption` — A lock captured from the source (`Chuvadi.Pdf.Documents.PdfDocument.CaptureEncryptionLock`) to keep its encryption on the output (3.37.0, D-421); null writes the output unencrypted, as before.
- `allowSignatureInvalidation` — When `false` (the default) and the source carries a digital signature, the write is refused with a `SignedDocumentModificationException`, because rewriting the file invalidates the signature; pass `true` to rewrite anyway, reporting the voided signature through `OnWarning` (3.37.0, D-530).

### `DeletePages`

__static__

```csharp
static void DeletePages(Stream output, PdfDocument document, IEnumerable<int> pageIndices, SourceEncryptionLock? preserveEncryption = null, bool allowSignatureInvalidation = false)
```

Writes a new PDF containing all pages except those at the given indices.

**Parameters**

- `output` — The stream to write the result to.
- `document` — The source document.
- `pageIndices` — Zero-based indices of pages to remove.
- `preserveEncryption` — A lock captured from the source (`Chuvadi.Pdf.Documents.PdfDocument.CaptureEncryptionLock`) to keep its encryption on the output (3.37.0, D-421); null writes the output unencrypted, as before.
- `allowSignatureInvalidation` — When `false` (the default) and the source carries a digital signature, the write is refused with a `SignedDocumentModificationException`, because rewriting the file invalidates the signature; pass `true` to rewrite anyway, reporting the voided signature through `OnWarning` (3.37.0, D-530).

### `RotatePages`

__static__

```csharp
static void RotatePages(Stream output, PdfDocument document, int degrees, IEnumerable<int>? pageIndices = null, SourceEncryptionLock? preserveEncryption = null, bool allowSignatureInvalidation = false)
```

Writes a new PDF with the specified pages rotated by the given angle.

**Parameters**

- `output` — The stream to write the result to.
- `document` — The source document.
- `degrees` — Rotation in degrees. Must be 0, 90, 180, or 270. Applied in addition to any existing /Rotate value on the page.
- `pageIndices` — Zero-based indices of pages to rotate. Pass null or empty to rotate all pages.
- `preserveEncryption` — A lock captured from the source (`Chuvadi.Pdf.Documents.PdfDocument.CaptureEncryptionLock`) to keep its encryption on the output (3.37.0, D-421); null writes the output unencrypted, as before.
- `allowSignatureInvalidation` — When `false` (the default) and the source carries a digital signature, the write is refused with a `SignedDocumentModificationException`, because rewriting the file invalidates the signature; pass `true` to rewrite anyway, reporting the voided signature through `OnWarning` (3.37.0, D-530).

### `ReorderPages`

__static__

```csharp
static void ReorderPages(Stream output, PdfDocument document, IReadOnlyList<int> newOrder, SourceEncryptionLock? preserveEncryption = null, bool allowSignatureInvalidation = false)
```

Writes a new PDF with pages in the order specified by `newOrder`.

**Parameters**

- `output` — The stream to write the result to.
- `document` — The source document.
- `newOrder` — A permutation of zero-based page indices specifying the new order. Must contain exactly one entry per page.
- `preserveEncryption` — A lock captured from the source (`Chuvadi.Pdf.Documents.PdfDocument.CaptureEncryptionLock`) to keep its encryption on the output (3.37.0, D-421); null writes the output unencrypted, as before.
- `allowSignatureInvalidation` — When `false` (the default) and the source carries a digital signature, the write is refused with a `SignedDocumentModificationException`, because rewriting the file invalidates the signature; pass `true` to rewrite anyway, reporting the voided signature through `OnWarning` (3.37.0, D-530).

---

_Source: [`src/Chuvadi.Pdf.Operations/PageOperations.cs`](../../../src/Chuvadi.Pdf.Operations/PageOperations.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
