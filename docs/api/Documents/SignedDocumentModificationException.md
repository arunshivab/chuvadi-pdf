# SignedDocumentModificationException

**Class** in `Chuvadi.Pdf.Documents` (Documents)

Thrown by `PdfDocument.Save(System.IO.Stream, Chuvadi.Pdf.IO.EncryptionOptions, bool, bool)` when the document carries a digital signature and the caller has not opted in to overwriting it. A full save rewrites the file, which breaks the byte range the signature covers and so invalidates it. Pass the save's opt-in flag to proceed anyway (for example to deliberately produce a revision whose signature no longer verifies — the signature dictionary is still written, over a byte range the rewrite has changed), or append changes as an incremental update instead.

```csharp
public sealed class SignedDocumentModificationException : PdfException
```

## Constructors

### `SignedDocumentModificationException()`

Initialises a new `SignedDocumentModificationException` with a default message.

### `SignedDocumentModificationException(string message)`

Initialises a new `SignedDocumentModificationException` with a message.

**Parameters**

- `message` — The error message.

### `SignedDocumentModificationException(string message, Exception innerException)`

Initialises a new `SignedDocumentModificationException` with a message and an inner exception.

**Parameters**

- `message` — The error message.
- `innerException` — The underlying cause.

---

_Source: [`src/Chuvadi.Pdf.Documents/SignedDocumentModificationException.cs`](../../../src/Chuvadi.Pdf.Documents/SignedDocumentModificationException.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
