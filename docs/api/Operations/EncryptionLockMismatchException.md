# EncryptionLockMismatchException

**Class** in `Chuvadi.Pdf.Operations` (Operations)

Thrown when a join operation (`PageOperations.Merge(System.IO.Stream, System.Collections.Generic.IReadOnlyList{Chuvadi.Pdf.Documents.PdfDocument}, MergeOptions, bool)` or `PageOperations.Assemble(System.IO.Stream, System.Collections.Generic.IReadOnlyList{PageSelector}, Chuvadi.Pdf.Encryption.SourceEncryptionLock, bool)`) combines sources whose source encryption differs, so the output cannot be written with a single preserved lock. Resolve it by naming which source's lock the output should carry (capture it with `Chuvadi.Pdf.Documents.PdfDocument.CaptureEncryptionLock` and pass it as the preserve lock), or by decrypting the inputs first and writing the join unencrypted.

```csharp
public sealed class EncryptionLockMismatchException : PdfException
```

## Constructors

### `EncryptionLockMismatchException()`

Initialises a new `EncryptionLockMismatchException` with a default message.

### `EncryptionLockMismatchException(string message)`

Initialises a new `EncryptionLockMismatchException` with a message.

**Parameters**

- `message` — The error message.

### `EncryptionLockMismatchException(string message, Exception innerException)`

Initialises a new `EncryptionLockMismatchException` with a message and an inner exception.

**Parameters**

- `message` — The error message.
- `innerException` — The underlying cause.

---

_Source: [`src/Chuvadi.Pdf.Operations/EncryptionLockMismatchException.cs`](../../../src/Chuvadi.Pdf.Operations/EncryptionLockMismatchException.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
