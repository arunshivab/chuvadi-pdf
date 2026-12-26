# ImagePdfOptions

**Class** in `Chuvadi.Pdf.Authoring` (Authoring)

Options for `ImagePdfConverter`.

```csharp
public sealed class ImagePdfOptions
```

## Properties

### `Default`

__static__

```csharp
static ImagePdfOptions Default
```

Default options: page sized to the image at 96 DPI.

### `Sizing`

```csharp
ImagePageSizing Sizing
```

Gets or initialises the page sizing strategy. Default: `ImagePageSizing.SizeToImage`.

### `Dpi`

```csharp
double Dpi
```

Gets or initialises the resolution, in pixels per inch, used to convert image pixels to page points. Default: 96.

### `PageSize`

```csharp
PageSize PageSize
```

Gets or initialises the paper size used by `ImagePageSizing.FitToPage`. Default: A4. Use `PageSize.Landscape` for landscape orientation.

### `Margin`

```csharp
double Margin
```

Gets or initialises the page margin in points, applied on all four sides under `ImagePageSizing.FitToPage`. Default: 36 (half an inch).

### `CenterOnPage`

```csharp
bool CenterOnPage
```

Gets or initialises whether the image is centred inside the content area under `ImagePageSizing.FitToPage`; when false the image is placed at the top-left margin corner. Default: true.

### `UpscaleSmallImages`

```csharp
bool UpscaleSmallImages
```

Gets or initialises whether an image smaller than the content area is scaled up to fill it under `ImagePageSizing.FitToPage`. When false (the default) small images render at their natural `Dpi`-derived size.

### `ExpandTiffFrames`

```csharp
bool ExpandTiffFrames
```

Gets or initialises whether a multi-frame TIFF expands to one PDF page per frame. When false only the first frame converts. Default: true.

### `ExpandGifFrames`

```csharp
bool ExpandGifFrames
```

Gets or initialises whether a multi-frame (animated) GIF expands to one PDF page per frame. When false (the default) only the first frame converts — dropping a GIF into a document yields a single page, matching the usual intent. Set true to render every frame as its own page. Default: false.

### `Title`

```csharp
string? Title
```

Gets or initialises the document's /Title metadata.

### `Author`

```csharp
string? Author
```

Gets or initialises the document's /Author metadata.

### `OnWarning`

```csharp
Action<string>? OnWarning
```

Gets or initialises a sink for non-fatal decode warnings (3.37.0 cp8, D-731). When set, every warning the image decoders raise — a later animation frame that could not be decoded, or truncated image data — is delivered here, and conversion keeps the frames it did decode. When `null` (the default) `ExpandGifFrames` refuses a GIF whose later frame is damaged with an `Chuvadi.Pdf.Images.ImageException` rather than silently writing a shorter document; set this to accept the good frames and be told what was dropped.

### `DecodeLimits`

```csharp
Chuvadi.Pdf.Images.ImageDecodeLimits? DecodeLimits
```

Gets or initialises the image-decoder size ceilings (3.37.0 cp8, D-731). When `null` (the default) `Chuvadi.Pdf.Images.ImageDecodeLimits.Default` is used. Set a custom instance to raise or lower the per-image, frame-count and total-animation-pixel limits for the images being converted.

---

_Source: [`src/Chuvadi.Pdf.Authoring/ImagePdfConverter.cs`](../../../src/Chuvadi.Pdf.Authoring/ImagePdfConverter.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
