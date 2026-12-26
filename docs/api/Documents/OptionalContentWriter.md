# OptionalContentWriter

**Class** in `Chuvadi.Pdf.Documents` (Documents)

Writes optional-content (layer) visibility changes to a PDF document.

```csharp
public static class OptionalContentWriter
```

## Remarks

Complements `OptionalContentReader`: read the groups, then toggle any of them on or off by name and write a new document. The change edits the default configuration's (/OCProperties/D) /ON and /OFF arrays; the original document is not modified in place.

## Methods

### `SetVisibility`

__static__

```csharp
static void SetVisibility(Stream output, PdfDocument document, IReadOnlyDictionary<string, bool> visibilityByName) => SetVisibility(output, document, visibilityByName, null, false)
```

Binary-compatibility overload for 3.36.0 callers; forwards to the 3.37.0 signature with its defaults (D-535, P-1).

### `SetVisibility`

__static__

```csharp
static void SetVisibility(Stream output, PdfDocument document, IReadOnlyDictionary<string, bool> visibilityByName, SourceEncryptionLock? preserveEncryption = null, bool allowSignatureInvalidation = false)
```

Writes a copy of `document` to `output` with the named layers shown or hidden in the default configuration.

**Parameters**

- `output` — Destination stream for the modified document.
- `document` — The source document.
- `visibilityByName` — Layer name → visibility. `true` shows the layer, `false` hides it. Names not present in the document are ignored; layers not listed keep their current visibility.
- `preserveEncryption` — A lock captured from an encrypted source (`PdfDocument.CaptureEncryptionLock`) to keep its encryption on the output (3.37.0, D-421); null writes the output unencrypted, as before. <exception cref="ArgumentNullException">When any argument is null.</exception> <exception cref="InvalidOperationException"> When the document declares no optional content (/OCProperties). </exception>
- `allowSignatureInvalidation` — When `false` (the default) and the source carries a digital signature, the write is refused with a `SignedDocumentModificationException`, because rewriting the file invalidates the signature; pass `true` to rewrite anyway, reporting the voided signature through `OnWarning` (3.37.0, D-530).

---

_Source: [`src/Chuvadi.Pdf.Documents/OptionalContentWriter.cs`](../../../src/Chuvadi.Pdf.Documents/OptionalContentWriter.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
