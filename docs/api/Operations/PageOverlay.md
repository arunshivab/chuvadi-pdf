# PageOverlay

**Class** in `Chuvadi.Pdf.Operations` (Operations)

Recolours existing pages by drawing a solid background fill behind the page content and/or rendering the existing content at reduced opacity. The page's content is wrapped in a form XObject and painted under an ExtGState constant-alpha (`/ca`), so 0 opacity yields a blank (optionally coloured) page and 1 leaves content fully opaque. PDF 32000-1:2008 §8.10.1 (form XObjects), §11.6.4.4 (constant alpha).

```csharp
public static class PageOverlay
```

## Methods

### `Apply`

__static__

```csharp
static void Apply(Stream output, PdfDocument document, IEnumerable<int>? pageIndices, ColorF? background, float contentOpacity) => Apply(output, document, pageIndices, background, contentOpacity, null, false)
```

Binary-compatibility overload for 3.36.0 callers; forwards to the 3.37.0 signature with its defaults (D-535, P-1).

### `Apply`

__static__

```csharp
static void Apply(Stream output, PdfDocument document, IEnumerable<int>? pageIndices, ColorF? background, float contentOpacity, SourceEncryptionLock? preserveEncryption = null, bool allowSignatureInvalidation = false)
```

Writes `document` to `output` with the requested pages recoloured.

**Parameters**

- `output` — The stream to write the updated PDF to.
- `document` — The source document.
- `pageIndices` — Zero-based indices of pages to recolour. Null recolours every page.
- `background` — Fill colour drawn behind the page content, or null for no fill.
- `contentOpacity` — Opacity of the existing content, 0 (fully transparent) to 1 (unchanged).
- `preserveEncryption` — A lock captured from an encrypted source (`PdfDocument.CaptureEncryptionLock`) to keep its encryption on the output (3.37.0, D-421); null writes the output unencrypted, as before. <exception cref="ArgumentNullException"> Thrown when `output` or `document` is null. </exception> <exception cref="ArgumentOutOfRangeException"> Thrown when `contentOpacity` is outside [0, 1]. </exception>
- `allowSignatureInvalidation` — When `false` (the default) and the source carries a digital signature, the write is refused with a `SignedDocumentModificationException`, because rewriting the file invalidates the signature; pass `true` to rewrite anyway, reporting the voided signature through `OnWarning` (3.37.0, D-530).

---

_Source: [`src/Chuvadi.Pdf.Operations/PageOverlay.cs`](../../../src/Chuvadi.Pdf.Operations/PageOverlay.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
