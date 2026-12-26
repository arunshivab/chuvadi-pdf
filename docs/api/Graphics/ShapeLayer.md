# ShapeLayer

**Class** in `Chuvadi.Pdf.Graphics` (Graphics)

A packed 8-bit accumulation buffer holding, per pixel, 3 or 4 colour channels plus alpha and shape, used as the layer of a transparency group that needs shape-channel compositing (PDF 32000-1:2008 §11.3.7): a knockout group, or one that paints under `/AIS`. Shape (geometric coverage) and alpha (shape × opacity) are tracked separately so `/AIS` and knockout give an exact result; the colour channels are RGB (3) or CMYK (4).

```csharp
public sealed class ShapeLayer
```

## Remarks

A new buffer is fully transparent (every byte zero: colour 0, alpha 0, shape 0). This type holds no blend-mode logic (which the rasterizer owns), so it stays a leaf of `Chuvadi.Pdf.Graphics` with no rendering dependency.

## Constructors

### `ShapeLayer(int width, int height, int channels)`

Initialises a transparent `ShapeLayer`.

**Parameters**

- `width` — Width in pixels. Must be positive.
- `height` — Height in pixels. Must be positive.
- `channels` — Colour channels: 3 (RGB) or 4 (CMYK).

## Properties

### `Width`

```csharp
int Width
```

Gets the width in pixels.

### `Height`

```csharp
int Height
```

Gets the height in pixels.

### `Channels`

```csharp
int Channels
```

Gets the number of colour channels (3 for RGB, 4 for CMYK).

### `BytesPerPixel`

```csharp
int BytesPerPixel => _stride
```

Gets the bytes per pixel (colour channels + alpha + shape).

## Methods

### `Get`

```csharp
void Get(int x, int y, float[] colour, out float alpha, out float shape)
```

Reads a pixel's colour channels (into `colour`, length `Channels`), alpha and shape, all in [0, 1]. Out-of-range coordinates yield all zero.

### `Set`

```csharp
void Set(int x, int y, float[] colour, float alpha, float shape)
```

Writes a pixel's colour channels (`colour`, length `Channels`), alpha and shape from values in [0, 1]. Values are clamped; out-of-range coordinates are ignored.

---

_Source: [`src/Chuvadi.Pdf.Graphics/ShapeLayer.cs`](../../../src/Chuvadi.Pdf.Graphics/ShapeLayer.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
