# PdfAWriter

**Class** in `Chuvadi.Pdf.PdfA` (PdfA)

Writes PDF/A-1b and PDF/A-2b conforming documents.

```csharp
public static class PdfAWriter
```

## Methods

### `Write`

__static__

```csharp
static PdfAResult Write(Stream output, PdfDocument document, PdfAOptions options) => Write(output, document, options, false)
```

Binary-compatibility overload for 3.36.0 callers; forwards to the 3.37.0 signature with its defaults (D-535, P-1).

### `Write`

__static__

```csharp
static PdfAResult Write(Stream output, PdfDocument document, PdfAOptions options, bool allowSignatureInvalidation = false)
```

Writes `document` to `output` as a PDF/A file at the requested conformance level. When the document cannot be made conforming, nothing is written and the returned result reports why.

**Parameters**

- `output` — The destination stream.
- `document` — The source document (mutated in place during embedding).
- `options` — The conformance options.
- `allowSignatureInvalidation` — When `false` (the default) and the source carries a digital signature, the write is refused with a `SignedDocumentModificationException`, because rewriting the file invalidates the signature; pass `true` to rewrite anyway, reporting the voided signature through `OnWarning` (3.37.0, D-530).

**Returns:** The write result. <exception cref="ArgumentNullException">A parameter is null.</exception>

---

_Source: [`src/Chuvadi.Pdf.PdfA/PdfAWriter.cs`](../../../src/Chuvadi.Pdf.PdfA/PdfAWriter.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
