# HeaderFooterOptions

**Class** in `Chuvadi.Pdf.Operations` (Operations)

Options controlling header/footer content, geometry, and the content-fit strategy. Header and footer are independent; either may be null.

```csharp
public sealed class HeaderFooterOptions
```

## Properties

### `Header`

```csharp
BandText? Header
```

Gets or initialises the header band, or null for no header.

### `Footer`

```csharp
BandText? Footer
```

Gets or initialises the footer band, or null for no footer.

### `HeaderHeight`

```csharp
double HeaderHeight
```

Gets or initialises the reserved header band height in points (used when `Fit` scales content). Default: 36.

### `FooterHeight`

```csharp
double FooterHeight
```

Gets or initialises the reserved footer band height in points (used when `Fit` scales content). Default: 36.

### `HeaderBaselineOffset`

```csharp
double HeaderBaselineOffset
```

Gets or initialises the header baseline offset measured downward from the top of the reserved band, in points. Default: -24 (24 pt below the top).

### `FooterBaselineOffset`

```csharp
double FooterBaselineOffset
```

Gets or initialises the footer baseline offset measured upward from the bottom of the page, in points. Default: 18.

### `MarginX`

```csharp
double MarginX
```

Gets or initialises the horizontal margin for left/right segments, in points. Default: 36.

### `FontSize`

```csharp
double FontSize
```

Gets or initialises the font size in points. Default: 9.

### `Color`

```csharp
ColorF Color
```

Gets or initialises the text colour. Default: black.

### `FontData`

```csharp
byte[]? FontData
```

Gets or initialises the bytes of a TrueType/OpenType font to use as the primary face for the header/footer text, or null (the default) to use the LiPi Sans face for each script.

### `Background`

```csharp
ColorF? Background
```

Gets or initialises a background fill drawn behind page content when a reflow strategy is used, or null for none.

### `Fit`

```csharp
PageContentFit Fit
```

Gets or initialises how header/footer bands interact with existing content. Default: `PageContentFit.ReserveAndScale`.

### `PageIndices`

```csharp
IReadOnlyList<int>? PageIndices
```

Gets or initialises which pages receive the header/footer. Null means all pages; otherwise a zero-based page index set.

### `FilePath`

```csharp
string? FilePath
```

Gets or initialises the source file path for the `{filename}` and `{filepath}` tokens, or null.

### `Timestamp`

```csharp
System.DateTimeOffset? Timestamp
```

Gets or initialises the caller-supplied timestamp for the date/time tokens, or null.

### `Numbering`

```csharp
StampNumbering? Numbering
```

Gets or initialises the running number for the `{number}` token, or null (the default) for none (3.38.0, D-1029). It sets the start value, zero padding, prefix, suffix, style (arabic, roman, letters) and whether the first page is numbered. `{page}` and `{total}` are not affected.

### `PlaceInDisplaySpace`

```csharp
bool PlaceInDisplaySpace
```

Gets or initialises whether the bands are placed on the page as a viewer shows it (3.34.0, D-335): inside the shown box (the CropBox intersected with the MediaBox) and upright after the page's `/Rotate`, so the header is at the top of what the reader sees. Default: false, the historical placement on the unrotated MediaBox. With this set, `HeaderFooter.ResolveSegments` gives positions in display space (see `Chuvadi.Pdf.Documents.PdfPage.GetDisplayTransform`). Since 3.38.0 `StampPipeline.AddHeaderFooter` honours it too.

### `PreserveEncryption`

```csharp
SourceEncryptionLock? PreserveEncryption
```

Gets or initialises a lock captured from an encrypted source (`Chuvadi.Pdf.Documents.PdfDocument.CaptureEncryptionLock`) to keep its encryption on the output (3.37.0, D-421). Null (the default) writes the output unencrypted, as before.

---

_Source: [`src/Chuvadi.Pdf.Operations/HeaderFooterOptions.cs`](../../../src/Chuvadi.Pdf.Operations/HeaderFooterOptions.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
