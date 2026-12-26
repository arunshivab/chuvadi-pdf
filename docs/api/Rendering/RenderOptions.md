# RenderOptions

**Class** in `Chuvadi.Pdf.Rendering` (Rendering)

Options that control how a PDF page is rasterized.

```csharp
public sealed class RenderOptions
```

## Constructors

### `RenderOptions()`

Initialises `RenderOptions` with default values.

## Properties

### `Default`

__static__

```csharp
static RenderOptions Default
```

Default options: 150 DPI, opaque white background, light hinting.

### `Dpi`

```csharp
double Dpi
```

Gets or initialises the output resolution in dots per inch. Higher values produce larger, sharper images. Typical values: 72 (screen), 96 (Windows default), 150, 300 (print). Default: 150. <exception cref="ArgumentOutOfRangeException"> The value is not a finite number greater than zero (3.35.0, GFX-01; before, NaN or infinity ended the process and 0 or a negative value gave an empty image). </exception>

### `Background`

```csharp
ColorF Background
```

Gets or initialises the background colour painted before page content. Default: opaque white.

### `FlatnessTolerance`

```csharp
double FlatnessTolerance
```

Gets or initialises the flatness tolerance for Bezier curve flattening in device pixels. Smaller = smoother curves, more segments. Default: 0.25 pixels.

### `SuperSample`

```csharp
int SuperSample
```

Gets or initialises the supersampling factor for anti-aliasing. The page is rendered at this multiple of the target resolution and box-filtered down, smoothing glyph and path edges. 1 disables supersampling (pixel-identical to the single-sample rasterizer). Typical quality value: 3 or 4. Default: 1.

### `AntiAlias`

```csharp
bool AntiAlias
```

Gets or initialises whether the scanline fill computes fractional pixel coverage (anti-aliasing). When false, fills are binary (pixel-identical to the original rasterizer). Default: true.

### `GammaCorrect`

```csharp
bool GammaCorrect
```

Gets or initialises whether the anti-aliased edge coverage of opaque fills blends in linear light (gamma-correct). When false, edges blend directly in sRGB space (the legacy behaviour, which renders edges slightly lighter). Transparency (/ca, /CA, soft masks, image alpha) always composites in sRGB, the blending colour space Acrobat uses, so 50% black over white is 128. Has no effect when `AntiAlias` is false. Default: true.

### `Hinting`

```csharp
HintingMode Hinting
```

Gets or initialises the glyph hinting mode. Default: `HintingMode.Light`.

### `AutohintUnhintedFonts`

```csharp
bool AutohintUnhintedFonts
```

Gets or initialises whether fonts that carry no hinting programs are grid-fitted by the geometric autohinter (Y axis only) when hinting is enabled. Fonts with their own bytecode are unaffected. Default: false since 3.35.0 (D1): such fonts are drawn unhinted, as Poppler, MuPDF and pdf.js draw them, which measured closer to Poppler on most pages of the hinting corpus; it was true before.

### `AnnotationMode`

```csharp
Chuvadi.Pdf.Documents.AnnotationMode AnnotationMode
```

Gets or initialises which annotations are drawn (3.31): View (the default, as on screen), Print (the Print flag decides), FormFieldsOnly or None. Form fields without up-to-date appearances and comments without appearances are drawn from their own entries in every mode.

### `Scale`

```csharp
double Scale => Dpi / 72.0
```

Computes the scale factor from PDF points to device pixels for this DPI.

### `Rotation`

```csharp
int Rotation
```

Gets or initialises a clockwise view rotation applied to the rendered page, in degrees: 0 (default), 90, 180 or 270. The output buffer takes the rotated size (width and height swapped for 90 and 270). Values are normalised modulo 360, so -90 means 270. <exception cref="ArgumentOutOfRangeException"> Thrown when the value is not a multiple of 90. </exception>

### `ApplyPageRotation`

```csharp
bool ApplyPageRotation
```

Gets or initialises whether the page's own `/Rotate` entry is applied, so the page renders upright the way PDF viewers display it. It adds to `Rotation`. Default: false (the page renders in its unrotated user space, as in earlier releases).

### `ViewerStyleStreamJoin`

```csharp
bool ViewerStyleStreamJoin
```

Gets or initialises whether the page's content streams are joined viewer-style — without the PDF §7.8.2 whitespace separator — so a string literal mistakenly split across two streams joins without a gap, matching Poppler. Default: false (spec-correct; the separator is inserted and the stream bytes are never altered) (3.37.0, backlog #73).

### `IgnoreOptionalContent`

```csharp
bool IgnoreOptionalContent
```

Gets or initialises whether optional content (layers) is ignored, so every layer draws whatever its state. Default: false — layers hidden in the document's default configuration are not drawn, as in Acrobat.

### `LayerVisibility`

```csharp
IReadOnlyDictionary<string, bool>? LayerVisibility
```

Gets or initialises per-layer visibility overrides (layer name → visible), applied on top of the document's default configuration — for example to drive a layers panel. Ignored when `IgnoreOptionalContent` is true. Default: null (no overrides).

### `LayerVisibilityById`

```csharp
IReadOnlyDictionary<int, bool>? LayerVisibilityById
```

Gets or initialises per-layer visibility overrides by layer id (3.32.0): `OptionalContentGroup.Id` → visible. They win over `LayerVisibility` for the same group, and set apart layers that share a name. Ignored when `IgnoreOptionalContent` is true. Default: null.

### `DisplayBox`

```csharp
PdfDisplayBox DisplayBox
```

Gets or initialises which page box is rendered (3.32.0, P2). Default: `PdfDisplayBox.CropBox` — the CropBox intersected with the MediaBox, what a viewer shows; content outside it is not drawn, and the output is the box's size with its lower-left corner at the bottom-left pixel. `PdfDisplayBox.MediaBox` renders the whole MediaBox, as before 3.32.0. Pages whose CropBox is absent or equals the MediaBox render the same either way. `PageRasterizer.RenderRegion` is not affected: its region is in absolute user space.

### `CmykOutputIntent`

```csharp
ResolvedColorSpace? CmykOutputIntent
```

The CMYK output-intent colour space to convert <b>DeviceCMYK</b> vector fills, strokes and glyphs through, instead of the naive subtractive math (3.37.0, #61). ICCBased /N 4 fills always use their own embedded profile regardless of this; this governs plain DeviceCMYK. Null (the default) keeps DeviceCMYK on the naive path. The library's document-level render helpers set this from the document's `/OutputIntents` when the caller left it null; an explicit value here always wins.

### `CjkFallbackFont`

```csharp
Chuvadi.Pdf.Fonts.Rendering.FallbackFont? CjkFallbackFont
```

A caller-supplied fallback face for code points the resolved PDF font has no glyph for — chiefly non-embedded CJK text relying on a predefined CMap, which the library has no bundled glyph source for (3.37.0, #69). Opt-in: null (the default) keeps today's behaviour (such text draws nothing). The library bundles no CJK face itself; the caller supplies one via `Chuvadi.Pdf.Fonts.Rendering.FallbackFont`.

## Methods

### `PixelSize`

```csharp
(int Width, int Height) PixelSize(double pageWidthPt, double pageHeightPt)
```

Computes the pixel dimensions for a page of the given PDF point size at this option's DPI.

---

_Source: [`src/Chuvadi.Pdf.Rendering/RenderOptions.cs`](../../../src/Chuvadi.Pdf.Rendering/RenderOptions.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
