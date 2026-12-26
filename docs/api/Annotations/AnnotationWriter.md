# AnnotationWriter

**Class** in `Chuvadi.Pdf.Annotations` (Annotations)

Adds new annotations to a PDF document and writes the result.

```csharp
public static class AnnotationWriter
```

## Remarks

For each annotation, builds the corresponding PDF dictionary, appends an indirect-object reference to each targeted page's `/Annots` array, and writes the modified document. The original document is not changed.

## Methods

### `Add`

__static__

```csharp
static void Add(Stream output, PdfDocument document, IEnumerable<PdfAnnotation> annotations) => Add(output, document, annotations, null, false)
```

Binary-compatibility overload for 3.36.0 callers; forwards to the 3.37.0 signature with its defaults (D-535, P-1).

### `Add`

__static__

```csharp
static void Add(Stream output, PdfDocument document, IEnumerable<PdfAnnotation> annotations, SourceEncryptionLock? preserveEncryption = null, bool allowSignatureInvalidation = false)
```

Writes `document` with the given annotations added to `output`.

**Parameters**

- `output` — The stream the annotated document is written to.
- `document` — The source document.
- `annotations` — The annotations to add.
- `preserveEncryption` — A lock captured from an encrypted source (`PdfDocument.CaptureEncryptionLock`) to keep its encryption on the output (3.37.0, D-421); null writes the output unencrypted, as before.
- `allowSignatureInvalidation` — When `false` (the default) and the source carries a digital signature, the write is refused with a `SignedDocumentModificationException`, because rewriting the file invalidates the signature; pass `true` to rewrite anyway, reporting the voided signature through `OnWarning` (3.37.0, D-530).

---

_Source: [`src/Chuvadi.Pdf.Annotations/AnnotationWriter.cs`](../../../src/Chuvadi.Pdf.Annotations/AnnotationWriter.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
