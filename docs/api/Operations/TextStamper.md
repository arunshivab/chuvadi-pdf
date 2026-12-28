# TextStamper

**Class** in `Chuvadi.Pdf.Operations` (Operations)

Draws a single line of text at one of twelve anchor positions on selected pages, with template-token substitution (page numbers in several styles, file name/path, caller-supplied date/time, literal text). The stamp is an overlay: existing content is not moved. For running headers/footers that reserve space and reflow content, use `HeaderFooter`. PDF 32000-1:2008 §9.4 — text; §8.10.1 — form XObjects.

```csharp
public static class TextStamper
```

## Methods

### `Apply`

__static__

```csharp
static void Apply(Stream output, PdfDocument document, IEnumerable<int>? pageIndices, string template, StampAnchor anchor, double marginX, double marginY, double fontSize, ColorF color, string? filePath, DateTimeOffset? timestamp, byte[]? fontData) => Apply(output, document, pageIndices, template, anchor, marginX, marginY, fontSize, color, filePath, timestamp, fontData, null, false)
```

Binary-compatibility overload for 3.36.0 callers; forwards to the 3.37.0 signature with its defaults (D-535, P-1).

### `Apply`

__static__

```csharp
static void Apply(Stream output, PdfDocument document, IEnumerable<int>? pageIndices, string template, StampAnchor anchor, double marginX, double marginY, double fontSize, ColorF color, StampNumbering numbering, string? filePath, DateTimeOffset? timestamp, byte[]? fontData) => Apply(output, document, pageIndices, template, anchor, marginX, marginY, fontSize, color, numbering, filePath, timestamp, fontData, null, false)
```

Binary-compatibility overload for 3.36.0 callers; forwards to the 3.37.0 signature with its defaults (D-535, P-1).

### `Apply`

__static__

```csharp
static void Apply(Stream output, PdfDocument document, IEnumerable<int>? pageIndices, string template, StampAnchor anchor, double marginX, double marginY, double fontSize, ColorF color, string? filePath = null, DateTimeOffset? timestamp = null, byte[]? fontData = null, SourceEncryptionLock? preserveEncryption = null, bool allowSignatureInvalidation = false)
```

Stamps `template` onto the requested pages.

**Parameters**

- `output` — The stream to write the updated PDF to.
- `document` — The source document.
- `pageIndices` — Zero-based page indices to stamp. Null stamps every page.
- `template` — The text template (may contain tokens).
- `anchor` — Where on the page to place the text.
- `marginX` — Horizontal inset from the page edge, in points.
- `marginY` — Vertical inset from the page edge, in points.
- `fontSize` — Font size in points.
- `color` — Text colour.
- `filePath` — Source file path for the `{filename}`/`{filepath}` tokens, or null.
- `timestamp` — Caller-supplied timestamp for date/time tokens, or null.
- `fontData` — Bytes of a TrueType/OpenType font to use as the primary face (shaped and subset-embedded), or null to use the LiPi Sans face for each script.
- `preserveEncryption` — A lock captured from an encrypted source (`PdfDocument.CaptureEncryptionLock`) to keep its encryption on the output (3.37.0, D-421); null writes the output unencrypted, as before. <exception cref="ArgumentNullException"> Thrown when `output`, `document`, or `template` is null. </exception>
- `allowSignatureInvalidation` — When `false` (the default) and the source carries a digital signature, the write is refused with a `SignedDocumentModificationException`, because rewriting the file invalidates the signature; pass `true` to rewrite anyway, reporting the voided signature through `OnWarning` (3.37.0, D-530).

**Remarks:** (Since 3.36.0, D-412) The text is shaped and subset-embedded through the shared mark-text composer — Latin and Indic scripts via the LiPi Sans faces with a Noto Emoji fallback — so it is no longer restricted to the Helvetica WinAnsi repertoire and is always embedded.

### `Apply`

__static__

```csharp
static void Apply(Stream output, PdfDocument document, IEnumerable<int>? pageIndices, string template, StampAnchor anchor, double marginX, double marginY, double fontSize, ColorF color, StampNumbering numbering, string? filePath = null, DateTimeOffset? timestamp = null, byte[]? fontData = null, SourceEncryptionLock? preserveEncryption = null, bool allowSignatureInvalidation = false)
```

Stamps `template` onto the requested pages, resolving the `{number}` token from a running `StampNumbering` sequence (Bates / styled page numbering) in a single pass.

**Parameters**

- `output` — The stream to write the updated PDF to.
- `document` — The source document.
- `pageIndices` — Zero-based page indices to stamp. Null stamps every page. Pages skipped by `StampNumbering.FirstPage` are never stamped even when selected.
- `template` — The text template (may contain tokens, e.g. `{number}`).
- `anchor` — Where on the page to place the text.
- `marginX` — Horizontal inset from the page edge, in points.
- `marginY` — Vertical inset from the page edge, in points.
- `fontSize` — Font size in points.
- `color` — Text colour.
- `numbering` — The running numbering sequence used for `{number}`.
- `filePath` — Source file path for the `{filename}`/`{filepath}` tokens, or null.
- `timestamp` — Caller-supplied timestamp for date/time tokens, or null.
- `fontData` — Bytes of a TrueType/OpenType font to use as the primary face (shaped and subset-embedded), or null to use the LiPi Sans face for each script.
- `preserveEncryption` — A lock captured from an encrypted source (`PdfDocument.CaptureEncryptionLock`) to keep its encryption on the output (3.37.0, D-421); null writes the output unencrypted, as before. <exception cref="ArgumentNullException"> Thrown when `output`, `document`, `template`, or `numbering` is null. </exception>
- `allowSignatureInvalidation` — When `false` (the default) and the source carries a digital signature, the write is refused with a `SignedDocumentModificationException`, because rewriting the file invalidates the signature; pass `true` to rewrite anyway, reporting the voided signature through `OnWarning` (3.37.0, D-530).

**Remarks:** (Since 3.36.0, D-412) The text is shaped and subset-embedded through the shared mark-text composer — Latin and Indic scripts via the LiPi Sans faces with a Noto Emoji fallback — so it is no longer restricted to the Helvetica WinAnsi repertoire and is always embedded.

### `Apply`

__static__

```csharp
static void Apply(Stream output, PdfDocument document, string template, TextStampOptions options, SourceEncryptionLock? preserveEncryption = null, bool allowSignatureInvalidation = false)
```

Stamps `template` as `options` describes: one line of text or page numbers from any start value, optionally placed on the page as a viewer shows it (`TextStampOptions.PlaceInDisplaySpace`) (3.38.0, D-1029).

**Parameters**

- `output` — The stream to write the updated PDF to.
- `document` — The source document.
- `template` — The text template (may contain tokens, e.g. `{number}`).
- `options` — Placement, appearance, numbering and token values.
- `preserveEncryption` — A lock captured from an encrypted source (`PdfDocument.CaptureEncryptionLock`) to keep its encryption on the output; null (the default) writes the output unencrypted.
- `allowSignatureInvalidation` — When `false` (the default) and the source carries a digital signature, the write is refused with a `SignedDocumentModificationException`, because rewriting the file invalidates the signature; pass `true` to rewrite anyway, reporting the voided signature through `OnWarning`. <exception cref="ArgumentNullException"> Thrown when `output`, `document`, `template`, or `options` is null. </exception>

---

_Source: [`src/Chuvadi.Pdf.Operations/TextStamper.cs`](../../../src/Chuvadi.Pdf.Operations/TextStamper.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
