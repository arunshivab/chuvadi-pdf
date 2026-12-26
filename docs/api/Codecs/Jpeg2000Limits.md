# Jpeg2000Limits

**Class** in `Chuvadi.Pdf.Codecs.Jpeg2000` (Codecs)

Bounds applied while parsing an untrusted JPEG 2000 codestream, so a tiny header cannot force a huge allocation (a decompression bomb). All bounds are enforced <em>before</em> any per-sample allocation; exceeding one throws `Jpeg2000Exception` and the image is skipped (fail closed). The defaults are generous for real documents and far below anything that would exhaust memory.

```csharp
public sealed class Jpeg2000Limits
```

## Properties

### `Default`

__static__

```csharp
static Jpeg2000Limits Default
```

The default bounds.

### `MaxImageSamples`

```csharp
long MaxImageSamples
```

Maximum number of image samples (width × height × components) the decoder will accept. Default 268,435,456 (e.g. a 4-component ~8192×8192 image).

### `MaxDimension`

```csharp
int MaxDimension
```

Maximum image width or height in pixels. Default 65,536.

### `MaxComponents`

```csharp
int MaxComponents
```

Maximum number of components. Default 16,384 (the ITU-T T.800 ceiling); the total sample count is still bounded by `MaxImageSamples`.

### `MaxTiles`

```csharp
long MaxTiles
```

Maximum number of tiles (numXtiles × numYtiles). Default 1,048,576.

### `MaxTileParts`

```csharp
int MaxTileParts
```

Maximum tile-parts across the codestream. Default 65,536.

### `MaxDecompositionLevels`

```csharp
int MaxDecompositionLevels
```

Maximum wavelet decomposition levels (T.800 allows 0–32). Default 32.

### `MaxLayers`

```csharp
int MaxLayers
```

Maximum number of quality layers. Default 65,536.

### `MaxBitDepth`

```csharp
int MaxBitDepth
```

Maximum bit depth per component. Default 38 (T.800 permits up to 38).

---

_Source: [`src/Chuvadi.Pdf.Codecs.Jpeg2000/Jpeg2000Limits.cs`](../../../src/Chuvadi.Pdf.Codecs.Jpeg2000/Jpeg2000Limits.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
