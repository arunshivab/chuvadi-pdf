# WatermarkStamper

**Class** in `Chuvadi.Pdf.Watermark` (Watermark)

Stamps text or image watermarks onto PDF pages by appending new content streams, preserving the original page content.

```csharp
public static class WatermarkStamper
```

## Remarks

Watermarks are applied as additional content streams appended to each targeted page. The original content is untouched. Opacity is implemented via PDF ExtGState (/ca fill opacity, PDF 32000-1:2008 §11.6.4.4). Since 3.36.0 (D-412) text watermarks are shaped and subset-embedded through the shared mark-text composer: the text is segmented by script, shaped with the LiPi Sans face for each script (or a caller-supplied font), with a monochrome Noto Emoji fallback for code points the primary face lacks, and every face is embedded as a composite Type0/Identity-H font. The watermark is therefore always embedded and is no longer restricted to the Helvetica WinAnsi repertoire.

## Methods

### `ApplyImage`

__static__

```csharp
static void ApplyImage(Stream output, PdfDocument document, ImageFrame frame, ImageWatermarkOptions options) => ApplyImage(output, document, frame, options, null, false)
```

Binary-compatibility overload for 3.36.0 callers; forwards to the 3.37.0 signature with its defaults (D-535, P-1).

### `ApplyText`

__static__

```csharp
static void ApplyText(Stream output, PdfDocument document, TextWatermarkOptions options) => ApplyText(output, document, options, null, false)
```

Binary-compatibility overload for 3.36.0 callers; forwards to the 3.37.0 signature with its defaults (D-535, P-1).

### `ApplyText`

__static__

```csharp
static void ApplyText(Stream output, PdfDocument document, TextWatermarkOptions options, SourceEncryptionLock? preserveEncryption = null, bool allowSignatureInvalidation = false)
```

Applies a text watermark to all (or specified) pages of a document and writes the result to `output`.

**Parameters**

- `output` — The stream to write the watermarked PDF to.
- `document` — The source document.
- `options` — Watermark configuration.
- `preserveEncryption` — A lock captured from an encrypted source (`PdfDocument.CaptureEncryptionLock`) to keep its encryption on the output (3.37.0, D-421); null writes the output unencrypted, as before.
- `allowSignatureInvalidation` — When `false` (the default) and the source carries a digital signature, the write is refused with a `SignedDocumentModificationException`, because rewriting the file invalidates the signature; pass `true` to rewrite anyway, reporting the voided signature through `OnWarning` (3.37.0, D-530).

**Remarks:** (Since 3.36.0, D-412) The text is shaped and subset-embedded through the shared mark-text composer. When `TextWatermarkOptions.FontData` is supplied it is the primary face for every code point it covers; otherwise the LiPi Sans face for each script is used, with a Noto Emoji fallback. The watermark is always embedded.

### `ApplyImage`

__static__

```csharp
static void ApplyImage(Stream output, PdfDocument document, ImageFrame frame, ImageWatermarkOptions options, SourceEncryptionLock? preserveEncryption = null, bool allowSignatureInvalidation = false)
```

Applies an image watermark to all (or specified) pages of a document and writes the result to `output`.

**Parameters**

- `output` — The stream to write the watermarked PDF to.
- `document` — The source document.
- `frame` — The image to use as the watermark.
- `options` — Watermark configuration.
- `preserveEncryption` — A lock captured from an encrypted source (`PdfDocument.CaptureEncryptionLock`) to keep its encryption on the output (3.37.0, D-421); null writes the output unencrypted, as before.
- `allowSignatureInvalidation` — When `false` (the default) and the source carries a digital signature, the write is refused with a `SignedDocumentModificationException`, because rewriting the file invalidates the signature; pass `true` to rewrite anyway, reporting the voided signature through `OnWarning` (3.37.0, D-530).

---

_Source: [`src/Chuvadi.Pdf.Watermark/WatermarkStamper.cs`](../../../src/Chuvadi.Pdf.Watermark/WatermarkStamper.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
