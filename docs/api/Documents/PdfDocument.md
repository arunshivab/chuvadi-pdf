# PdfDocument

**Class** in `Chuvadi.Pdf.Documents` (Documents)

Represents an opened PDF document.

```csharp
public sealed class PdfDocument : IDisposable
```

## Remarks

`PdfDocument` wraps a `PdfReader` and exposes the document-level object model: pages, metadata, and the document catalog. Open a document with `Open(Stream, bool)` or `Open(string)` on desktop runtimes, or `OpenAsync(Stream, CancellationToken)` / `OpenAsync(string, CancellationToken)` on WebAssembly or any caller that needs to integrate with asynchronous I/O. Dispose the document when finished — it owns the underlying reader and stream. A `PdfDocument` is not safe for concurrent use: it loads objects and pages on demand into plain caches and reads through one stream. To work on one file from several threads, open one document per thread (from the same bytes if you like). Different documents on different threads are independent. See docs/THREAD-SAFETY.md. PDF 32000-1:2008 §7.7.2 — Document Catalog. PDF 32000-1:2008 §14.3.3 — Document information dictionary.

## Properties

### `Pages`

```csharp
PdfPageCollection Pages
```

Gets the collection of pages in the document. Pages are resolved lazily from the page tree. PDF 32000-1:2008 §7.7.3 — Page tree.

### `PageCount`

```csharp
int PageCount => Pages.Count
```

Gets the total number of pages.

### `Title`

```csharp
string? Title => GetInfoString(PdfName.Intern("Title"))
```

Gets the document Title, or null when not set. PDF 32000-1:2008 §14.3.3, Table 317 — Title.

### `Author`

```csharp
string? Author => GetInfoString(PdfName.Intern("Author"))
```

Gets the document Author, or null when not set.

### `Subject`

```csharp
string? Subject => GetInfoString(PdfName.Intern("Subject"))
```

Gets the document Subject, or null when not set.

### `Keywords`

```csharp
string? Keywords => GetInfoString(PdfName.Intern("Keywords"))
```

Gets the document Keywords, or null when not set.

### `Creator`

```csharp
string? Creator => GetInfoString(PdfName.Intern("Creator"))
```

Gets the name of the application that created the document.

### `Producer`

```csharp
string? Producer => GetInfoString(PdfName.Intern("Producer"))
```

Gets the name of the PDF producer application.

### `CreationDate`

```csharp
DateTimeOffset? CreationDate => TryParseDate(GetInfoString(PdfName.Intern("CreationDate")))
```

Gets the date and time the document was created, or null when not set or unparsable. PDF 32000-1:2008 §14.3.3, Table 317 — CreationDate.

### `ModDate`

```csharp
DateTimeOffset? ModDate => TryParseDate(GetInfoString(PdfName.Intern("ModDate")))
```

Gets the date and time the document was last modified, or null when not set or unparsable. PDF 32000-1:2008 §14.3.3, Table 317 — ModDate.

### `Trapped`

```csharp
string? Trapped => GetInfoName(PdfName.Intern("Trapped"))
```

Gets the /Trapped entry indicating whether the document has been modified to include trapping information.

### `XmpMetadata`

```csharp
byte[]? XmpMetadata => GetXmpMetadata()
```

Gets the XMP metadata stream bytes, or null when the document has no /Metadata entry in its Catalog. PDF 32000-1:2008 §14.3.2 — Metadata streams.

### `Catalog`

```csharp
PdfDictionary Catalog
```

Gets the raw document Catalog dictionary. PDF 32000-1:2008 §7.7.2 — Document Catalog.

### `Trailer`

```csharp
PdfDictionary Trailer => _reader.Trailer
```

Gets the raw trailer dictionary.

### `CmykOutputIntentProfile`

```csharp
PdfStream? CmykOutputIntentProfile
```

Gets the ICC profile stream of the document's CMYK output intent — the first `/OutputIntents` entry whose `/DestOutputProfile` is a 4-component (CMYK) profile — or null when the document declares none (PDF 32000-1:2008 §14.11.5). Renderers convert DeviceCMYK through this profile when present (3.37.0, #61). Resolved once and cached; a missing Catalog or a non-CMYK/absent profile yields null rather than throwing.

### `Linearization`

```csharp
LinearizationInfo? Linearization
```

Gets the document's linearization parameter dictionary, or null when the document is not linearized (Fast Web View).

### `IsLinearized`

```csharp
bool IsLinearized => Linearization is not null
```

Returns true when the document is linearized (Fast Web View).

### `IsXfa`

```csharp
bool IsXfa => XfaKind != XfaKind.None
```

Returns true when the document is an XFA form, i.e. its `/AcroForm` dictionary carries an `/XFA` entry. XFA content lives outside standard page content, so rendering such a document produces an essentially empty page; consumers can use this flag to show a notice instead of a blank page. Equivalent to `XfaKind != XfaKind.None`; see `XfaKind` to distinguish static, hybrid, and dynamic XFA.

### `XfaKind`

```csharp
XfaKind XfaKind
```

Classifies the document's use of XFA (none, static, hybrid, or dynamic), so a consumer can tell forms that render from the page content apart from dynamic XFA that needs a processor. PDF 32000-1:2008 §12.7.8.

### `Xfa`

```csharp
XfaPackets? Xfa
```

Gets the document's XFA (XML Forms Architecture) packets and data layer, or null when the document has no XFA form (`XfaKind` is `XfaKind.None`). Exposes the raw packets (template, datasets, config, …) and, from the datasets packet, the data layer as `XfaDataField` values with best-effort widget geometry. The result is computed once and cached. PDF 32000-1:2008 §12.7.8.

### `StructTreeRoot`

```csharp
PdfDictionary? StructTreeRoot
```

Gets the document's structure-tree root dictionary (the catalog's `/StructTreeRoot`), or null when the document has no resolvable structure tree. PDF 32000-1:2008 §14.7.2 — Structure Hierarchy.

### `HasStructTree`

```csharp
bool HasStructTree => StructTreeRoot is not null
```

Returns true when the document carries a structure tree (a resolvable `/StructTreeRoot` in the catalog). Independent of `IsTagged`: a file may carry a structure tree without formally declaring itself tagged, and a `/StructTreeRoot` that resolves to nothing reports false here.

### `IsTagged`

```csharp
bool IsTagged
```

Returns true when the document declares itself a Tagged PDF, i.e. its catalog `/MarkInfo` dictionary has `/Marked true`. PDF 32000-1:2008 §14.8 — Tagged PDF.

### `IsSigned`

```csharp
bool IsSigned => HasSignature()
```

Gets a value indicating whether the document carries a digital signature: an AcroForm field whose value is a signature dictionary (a `/ByteRange`), or a catalog permissions dictionary (`/Perms`, a usage-rights or DocMDP signature). Redacting, linearizing or fully re-saving such a document renumbers its objects and invalidates the signature, so those operations fail closed unless the caller opts in (3.37.0, D-528).

### `Info`

```csharp
PdfDictionary? Info => _reader.Info
```

Gets the raw document information dictionary, or null when absent.

### `Encryption`

```csharp
EncryptionInfo? Encryption
```

Gets the encryption properties of this document, or null when the document is not encrypted. PDF 32000-1:2008 §7.6 — Encryption.

### `Objects`

```csharp
PdfObjectStore Objects => _reader.Objects
```

Gets the underlying object store for direct object access.

### `Reader`

```csharp
PdfReader Reader => _reader
```

Gets the underlying `PdfReader` for low-level access such as reading raw file bytes for signature byte-range extraction.

### `Limits`

```csharp
PdfLimits? Limits => _reader.Objects.Limits
```

Gets the resource limits the document was opened with (applied by `PageRasterizer` and `TextExtractor`), or null for none.

### `OnWarning`

```csharp
Action<PdfWarning>? OnWarning => _reader.Objects.OnWarning
```

Gets the receiver of warnings the document was opened with (`PdfOpenOptions.OnWarning`), or null for none.

### `Warnings`

```csharp
IReadOnlyList<string> Warnings => _reader.Warnings
```

Gets the structural repairs made to the document. A non-empty list means the file was repaired while loading — for example, a page-tree object recovered from a corrupt cross-reference table, or an object whose cross-reference offset was wrong (recovered by scanning, read from a misnumbered definition, or treated as missing). Since 3.34.0 it also lists damaged object syntax that was read past, a page whose missing or invalid MediaBox was taken as US Letter, a page tree that loops back on itself, and a file opened without a password because only its embedded files are encrypted. Objects load lazily, so the list can grow after open: check it after rendering, extracting or saving, not only at open. The document is usable, and writing it back out (merge, reorder, extract, save) emits a clean, repaired file.

### `IsRecovered`

```csharp
bool IsRecovered => _reader.Warnings.Count > 0
```

Gets a value indicating whether the document has been repaired so far. Equivalent to `Warnings` being non-empty; like it, it can become true after open, when a damaged object is first loaded.

## Methods

### `Save`

```csharp
void Save(Stream output, EncryptionOptions? encryption) => Save(output, encryption, false, false)
```

Binary-compatibility overload for 3.36.0 callers; forwards to the 3.37.0 signature with its defaults (D-535, P-1).

### `Open`

__static__

```csharp
static PdfDocument Open(Stream stream, bool leaveOpen = false)
```

Opens a PDF document from the given stream.

**Parameters**

- `stream` — A readable, seekable PDF stream.
- `leaveOpen` — True to leave the stream open when this document is disposed.

**Remarks:** Synchronous blocking I/O. Not supported on WebAssembly; use `OpenAsync(Stream, CancellationToken)` for cross-platform code.

### `Open`

__static__

```csharp
static PdfDocument Open(Stream stream, string password, bool leaveOpen = false)
```

Opens an encrypted PDF using the given user or owner password.

**Parameters**

- `stream` — Readable, seekable PDF stream.
- `password` — User or owner password. Empty string for default.
- `leaveOpen` — Whether to leave the underlying stream open on dispose.

**Remarks:** Synchronous blocking I/O. Not supported on WebAssembly; use `OpenAsync(Stream, string, CancellationToken)` for cross-platform code.

### `Open`

__static__

```csharp
static PdfDocument Open(string path, string password)
```

Opens an encrypted PDF from a file path using the given password.

**Remarks:** Synchronous blocking I/O against the file system. Use `OpenAsync(string, string, CancellationToken)` for cross-platform code.

### `Open`

__static__

```csharp
static PdfDocument Open(string path)
```

Opens a PDF document from a file path.

**Parameters**

- `path` — The path to the PDF file.

**Remarks:** Synchronous blocking I/O against the file system. Use `OpenAsync(string, CancellationToken)` for cross-platform code.

### `Open`

__static__

```csharp
static PdfDocument Open(Stream stream, PdfOpenOptions options)
```

Opens a PDF document from the given stream with a password and/or resource limits.

**Parameters**

- `stream` — A readable, seekable PDF stream.
- `options` — The password, limits and stream ownership.

**Returns:** The opened document. <exception cref="ArgumentNullException">An argument is null.</exception> <exception cref="PdfPasswordRequiredException"> The file is encrypted and no password, or a wrong one, was given. </exception> <exception cref="PdfLimitExceededException"> The input is larger than `PdfLimits.MaxInputBytes` or has more pages than `PdfLimits.MaxPageCount`. </exception> <exception cref="PdfParseException"> The file cannot be parsed (any failure outside this list is reported as a `PdfParseException` with the original as the inner exception). </exception> <exception cref="PdfCorruptionException">The file parses but its structure is inconsistent.</exception> <exception cref="PdfEncryptionException">The file uses an unsupported security handler.</exception>

### `Open`

__static__

```csharp
static PdfDocument Open(string path, PdfOpenOptions options)
```

Opens a PDF document from a file path with a password and/or resource limits. See `Open(Stream, PdfOpenOptions)`.

**Parameters**

- `path` — The path to the PDF file.
- `options` — The password and limits.

**Returns:** The opened document.

### `RequiresPassword`

__static__

```csharp
static bool RequiresPassword(Stream stream)
```

Returns whether the PDF in `stream` needs a password to open (it is encrypted and the empty user password does not open it). Reads only the cross-reference data and the encryption dictionary; the stream position is restored.

**Parameters**

- `stream` — A readable, seekable PDF stream.

**Returns:** True when a password is needed. <exception cref="ArgumentNullException">`stream` is null.</exception> <exception cref="PdfParseException">The file structure cannot be read.</exception> <exception cref="PdfEncryptionException">The file uses an unsupported security handler.</exception>

### `RequiresPassword`

__static__

```csharp
static bool RequiresPassword(string path)
```

Returns whether the PDF file at `path` needs a password to open.

**Parameters**

- `path` — The path to the PDF file.

**Returns:** True when a password is needed.

### `OpenAsync`

__static__

```csharp
static async Task<PdfDocument> OpenAsync(Stream stream, CancellationToken cancellationToken = default)
```

Asynchronously opens a PDF document from the given stream.

**Parameters**

- `stream` — A readable PDF stream. Need not be seekable.
- `cancellationToken` — A token that cancels the buffer fill.

**Remarks:** The input stream is fully buffered into memory before parsing begins, making this method WebAssembly-compatible and tolerant of non-seekable streams. The document owns the internal buffer; the caller retains responsibility for disposing `stream`.

### `OpenAsync`

__static__

```csharp
static async Task<PdfDocument> OpenAsync(Stream stream, string password, CancellationToken cancellationToken = default)
```

Asynchronously opens an encrypted PDF document with the given password.

**Parameters**

- `stream` — A readable PDF stream. Need not be seekable.
- `password` — User or owner password. Empty string for default.
- `cancellationToken` — A token that cancels the buffer fill.

**Remarks:** See `OpenAsync(Stream, CancellationToken)` for the buffering and cancellation semantics. For unencrypted PDFs the password is ignored.

### `OpenAsync`

__static__

```csharp
static async Task<PdfDocument> OpenAsync(Stream stream, PdfOpenOptions options, CancellationToken cancellationToken = default)
```

Asynchronously opens a PDF document with a password and/or resource limits. The stream is buffered into memory (stopping early, with `PdfLimitExceededException`, past `PdfLimits.MaxInputBytes`); the caller keeps ownership of it.

**Parameters**

- `stream` — A readable PDF stream. Need not be seekable.
- `options` — The password and limits.
- `cancellationToken` — A token that cancels the buffer fill.

**Returns:** The opened document.

### `OpenAsync`

__static__

```csharp
static async Task<PdfDocument> OpenAsync(string path, CancellationToken cancellationToken = default)
```

Asynchronously opens a PDF document from a file path.

**Parameters**

- `path` — The path to the PDF file.
- `cancellationToken` — A token that cancels the buffer fill.

**Remarks:** Opens the file with `FileStream` configured for async I/O, buffers it fully into memory, then parses. The file handle is released before this method returns.

### `OpenAsync`

__static__

```csharp
static async Task<PdfDocument> OpenAsync(string path, string password, CancellationToken cancellationToken = default)
```

Asynchronously opens an encrypted PDF document from a file path.

**Parameters**

- `path` — The path to the PDF file.
- `password` — User or owner password. Empty string for default.
- `cancellationToken` — A token that cancels the buffer fill.

**Remarks:** See `OpenAsync(string, CancellationToken)` for I/O semantics.

### `CaptureEncryptionLock`

```csharp
SourceEncryptionLock? CaptureEncryptionLock() => _reader.EncryptionLock
```

Captures this document's encryption as an opaque `SourceEncryptionLock` when it was opened from an encrypted file, or returns null when it was not encrypted (3.36.0, item 4). Pass the lock to a save or compression that preserves encryption to write the same protection — the same owner and user passwords, permissions and file key — onto the output without knowing either password. The raw file key is never readable from the returned lock.

**Returns:** The encryption lock, or null when the document is not encrypted.

### `Save`

```csharp
void Save(Stream output, EncryptionOptions? encryption = null, bool keepEncryption = false, bool allowSignedOverwrite = false)
```

Re-serializes the document to `output`, optionally encrypting it. Passing `null` writes an unencrypted copy (decrypting the document when it was opened from an encrypted file); passing an `EncryptionOptions` (for example `EncryptionOptions.Aes256(string, string?)`, the recommended AES-256 / V5 / R6 scheme) writes an encrypted file. PDF 32000-1:2008 §7.6 — encryption.

**Parameters**

- `output` — The stream the document is written to.
- `encryption` — The encryption options, or null for no encryption.
- `keepEncryption` — When `true` and the document was opened from an encrypted file, the saved copy keeps the source encryption (same passwords and permissions) instead of being written in the clear (3.37.0, D-421). Ignored when `encryption` is given (that encryption is applied instead) or when the document is not encrypted. A legacy RC4 key length that is not a standard 128-bit key is refused rather than re-written.
- `allowSignedOverwrite` — When `false` (the default) and the document carries a digital signature, the save is refused with `SignedDocumentModificationException`, because a full rewrite invalidates the signature (3.37.0, D-421, IO-04). Set `true` to overwrite a signed document deliberately (for example to produce a revision whose signature no longer verifies — the signature dictionary is still written, over a byte range the rewrite has changed). <exception cref="PdfEncryptionException"> Thrown when `keepEncryption` is set but the source encryption cannot be captured, or uses a non-standard legacy RC4 key. </exception> <exception cref="SignedDocumentModificationException"> Thrown when the document is signed and `allowSignedOverwrite` is `false`. </exception>

### `Dispose`

```csharp
void Dispose()
```

<inheritdoc/>

---

_Source: [`src/Chuvadi.Pdf.Documents/PdfDocument.cs`](../../../src/Chuvadi.Pdf.Documents/PdfDocument.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
