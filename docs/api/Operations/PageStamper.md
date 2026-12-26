# PageStamper

**Class** in `Chuvadi.Pdf.Operations` (Operations)

Stamps a source page onto one or more existing pages of a target document under an affine transform, preserving the rest of the document. The source page is imported once as a form XObject and reused across target pages, so stamping a logo or letterhead onto every page is cheap. Existing content is isolated in its own graphics-state scope so stamps are unaffected by it.

```csharp
public static class PageStamper
```

## Methods

### `Place`

__static__

```csharp
static void Place(Stream output, PdfDocument target, int targetPageIndex, PdfDocument source, int sourcePageIndex, Transform transform, StampPlacement placement) => Place(output, target, targetPageIndex, source, sourcePageIndex, transform, placement, null, false)
```

Binary-compatibility overload for 3.36.0 callers; forwards to the 3.37.0 signature with its defaults (D-535, P-1).

### `Place`

__static__

```csharp
static void Place(Stream output, PdfDocument target, IReadOnlyList<int> targetPageIndices, PdfDocument source, int sourcePageIndex, Transform transform, StampPlacement placement) => Place(output, target, targetPageIndices, source, sourcePageIndex, transform, placement, null, false)
```

Binary-compatibility overload for 3.36.0 callers; forwards to the 3.37.0 signature with its defaults (D-535, P-1).

### `PlaceMany`

__static__

```csharp
static void PlaceMany(Stream output, PdfDocument target, IReadOnlyList<StampRequest> stamps) => PlaceMany(output, target, stamps, null, false)
```

Binary-compatibility overload for 3.36.0 callers; forwards to the 3.37.0 signature with its defaults (D-535, P-1).

### `PlaceOnAll`

__static__

```csharp
static void PlaceOnAll(Stream output, PdfDocument target, PdfDocument source, int sourcePageIndex, Transform transform, StampPlacement placement) => PlaceOnAll(output, target, source, sourcePageIndex, transform, placement, null, false)
```

Binary-compatibility overload for 3.36.0 callers; forwards to the 3.37.0 signature with its defaults (D-535, P-1).

### `RemoveStamp`

__static__

```csharp
static void RemoveStamp(Stream output, PdfDocument target, int targetPageIndex, string stampName) => RemoveStamp(output, target, targetPageIndex, stampName, null, false)
```

Binary-compatibility overload for 3.36.0 callers; forwards to the 3.37.0 signature with its defaults (D-535, P-1).

### `ReplaceStamp`

__static__

```csharp
static void ReplaceStamp(Stream output, PdfDocument target, int targetPageIndex, string stampName, PdfDocument source, int sourcePageIndex, Transform transform, StampPlacement placement) => ReplaceStamp(output, target, targetPageIndex, stampName, source, sourcePageIndex, transform, placement, null, false)
```

Binary-compatibility overload for 3.36.0 callers; forwards to the 3.37.0 signature with its defaults (D-535, P-1).

### `Place`

__static__

```csharp
static void Place(Stream output, PdfDocument target, int targetPageIndex, PdfDocument source, int sourcePageIndex, Transform transform, StampPlacement placement = StampPlacement.Overlay, SourceEncryptionLock? preserveEncryption = null, bool allowSignatureInvalidation = false)
```

Stamps a source page onto a single target page.

### `PlaceOnAll`

__static__

```csharp
static void PlaceOnAll(Stream output, PdfDocument target, PdfDocument source, int sourcePageIndex, Transform transform, StampPlacement placement = StampPlacement.Overlay, SourceEncryptionLock? preserveEncryption = null, bool allowSignatureInvalidation = false)
```

Stamps a source page onto every page of the target document.

### `RemoveStamp`

__static__

```csharp
static void RemoveStamp(Stream output, PdfDocument target, int targetPageIndex, string stampName, SourceEncryptionLock? preserveEncryption = null, bool allowSignatureInvalidation = false)
```

Removes a previously placed stamp from a target page by its resource name (for example "CvStamp0"), dropping both the stamp's content-stream invocation and its XObject resource entry. Original page content and any other stamps are preserved. The now-orphaned form object is left in the file; it is collected if the document is later optimized.

### `ReplaceStamp`

__static__

```csharp
static void ReplaceStamp(Stream output, PdfDocument target, int targetPageIndex, string stampName, PdfDocument source, int sourcePageIndex, Transform transform, StampPlacement placement = StampPlacement.Overlay, SourceEncryptionLock? preserveEncryption = null, bool allowSignatureInvalidation = false)
```

Replaces a stamp on a target page in a single pass: removes the stamp named `stampName` and places `source` in its stead. The replacement receives a fresh, non-colliding name.

### `Place`

__static__

```csharp
static void Place(Stream output, PdfDocument target, IReadOnlyList<int> targetPageIndices, PdfDocument source, int sourcePageIndex, Transform transform, StampPlacement placement = StampPlacement.Overlay, SourceEncryptionLock? preserveEncryption = null, bool allowSignatureInvalidation = false)
```

Stamps a source page onto a set of target pages.

### `PlaceMany`

__static__

```csharp
static void PlaceMany(Stream output, PdfDocument target, IReadOnlyList<StampRequest> stamps, SourceEncryptionLock? preserveEncryption = null, bool allowSignatureInvalidation = false)
```

Places any number of stamps — on any mix of target pages, from any mix of source documents and pages, each with its own transform, placement and opacity — in a single pass, writing the document once. Stamps on the same page are drawn in list order (later stamps paint over earlier ones within the same `StampPlacement`). Each distinct source page is imported once as a form XObject and shared across every stamp that uses it.

**Parameters**

- `output` — The stream to write the stamped PDF to.
- `target` — The document to stamp.
- `stamps` — The stamps to place.
- `preserveEncryption` — A lock captured from an encrypted source (`PdfDocument.CaptureEncryptionLock`) to keep its encryption on the output (3.37.0, D-421); null writes the output unencrypted, as before. <exception cref="ArgumentNullException"> Thrown when an argument or any stamp's source is null. </exception> <exception cref="ArgumentOutOfRangeException"> Thrown when a stamp's target page index is outside the document, its source page index is outside the source document, or its opacity is outside [0, 1]. </exception>
- `allowSignatureInvalidation` — When `false` (the default) and the <em>target</em> carries a digital signature, the write is refused with a `SignedDocumentModificationException`, because rewriting the file invalidates the signature; pass `true` to rewrite anyway, reporting the voided signature through `OnWarning` (3.37.0, D-530). A signed stamp <em>source</em> is read only and does not refuse the write; a `StampSourceSignatureNotCarried` warning notes that its signed appearance is not carried into the output (3.37.0, D-632, N-1).

---

_Source: [`src/Chuvadi.Pdf.Operations/PageStamper.cs`](../../../src/Chuvadi.Pdf.Operations/PageStamper.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
