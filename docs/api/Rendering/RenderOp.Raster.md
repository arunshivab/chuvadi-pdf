# RenderOp

**Class** in `Chuvadi.Pdf.Rendering.Raster` (Rendering)

Abstract base for all operations in a `PageDisplayList`.

```csharp
public abstract class RenderOp
```

## Remarks

Each `RenderOp` describes one painting action in PDF user space (Y up, origin at the bottom-left of the MediaBox). The CTM in effect at the moment the op was emitted has already been applied to the op's geometry — consumers do not need to track a CTM stack.  

 Clipping is also pre-baked: `Clips` contains the list of clip paths active when this op was emitted. Empty when no clip is in effect (shares a single empty-array sentinel).  

 Subclasses are sealed; the hierarchy is closed.

## Properties

### `Clips`

```csharp
IReadOnlyList<ClipPath> Clips
```

Gets the clip paths active when this op was emitted. Empty when no clip is in effect.

### `BlendMode`

```csharp
PdfBlendMode BlendMode
```

Gets the separable blend mode for compositing this op against the backdrop (PDF §11.3.5). Normal is source-over.

### `SoftMask`

```csharp
RasterSoftMaskInfo? SoftMask
```

Gets the active soft mask (ExtGState `/SMask`) gating this op, or null when no soft mask is in effect.

### `AlphaIsShape`

```csharp
bool AlphaIsShape
```

Gets whether this op was painted under `/AIS true` (alpha-is-shape, PDF §11.3.7.3): its constant alpha and soft mask count as shape, not opacity. Consumed only by shape-engaged group compositing (#68 cp39); ignored on the ordinary paint path. Since 3.37.0. Default false.

### `Opacity`

```csharp
double Opacity
```

Gets this op's constant opacity (`ca`/`CA` × group alpha), carried separately from the colour for shape-engaged group compositing (#68 cp39) so native colour (e.g. CMYK) and opacity are not conflated. On the ordinary paint path opacity is folded into the colour and this stays 1. Since 3.37.0. Default 1.

### `Overprint`

```csharp
bool Overprint
```

Gets whether this op is painted with overprint on (ExtGState `/OP` for strokes, `/op` for fills, PDF §8.6.3). When true, in a CMYK-composited path the colorants this op does not paint are left at the backdrop value rather than knocked out. Consumed only by CMYK compositing; ignored on the ordinary RGB paint path. Since 3.37.0. Default false.

### `OverprintMode`

```csharp
int OverprintMode
```

Gets the overprint mode (ExtGState `/OPM`, PDF §8.6.3.2): 0 (a colorant is painted when the source colour space specifies it) or 1 ("nonzero overprint" — a colorant whose source value is 0 is also left at the backdrop). Only meaningful when `Overprint` is true. Default 0.

### `DisplayRgb`

```csharp
ColorF? DisplayRgb
```

Gets the colour to use for the RGB page deposit when it was resolved through an ICC profile (3.37.0, #61): for a CMYK fill, stroke or glyph whose colour space is ICC-based, the profiled sRGB, pre-computed once at emit. Null when no ICC conversion applies, in which case the deposit uses the op's own (device) colour. The native CMYK colour stays on the op regardless, so the CMYK-group compositing path is unaffected.

---

_Source: [`src/Chuvadi.Pdf.Rendering.Raster/RenderOp.cs`](../../../src/Chuvadi.Pdf.Rendering.Raster/RenderOp.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
