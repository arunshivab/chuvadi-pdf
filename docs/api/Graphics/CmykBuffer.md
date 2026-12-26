# CmykBuffer

**Class** in `Chuvadi.Pdf.Graphics` (Graphics)

A packed 8-bit CMYK + alpha pixel buffer, used as the accumulation layer of a transparency group whose blend colour space is CMYK (PDF 32000-1:2008 §11.4.7). The group's interior objects composite into this buffer so that separable blend modes act per cyan/magenta/yellow/key channel; the result is converted to RGB only at the group boundary.

```csharp
public sealed class CmykBuffer
```

## Remarks

Pixel layout: 5 bytes per pixel in memory order (C, M, Y, K, A). All channels are stored as 8-bit values in [0, 255] mapping linearly onto [0, 1]. A new buffer is fully transparent (every byte zero): C=M=Y=K=0 is "no ink" and A=0 is "nothing painted".  

 This type is a plain store: it holds no blend-mode logic (which lives in the rasterizer, the only layer that knows the blend modes), so it stays a leaf of `Chuvadi.Pdf.Graphics` with no rendering dependency.

## Constructors

### `CmykBuffer(int width, int height)`

Initialises a new `CmykBuffer` with every pixel transparent (C=M=Y=K=0, A=0).

**Parameters**

- `width` — Width in pixels. Must be positive.
- `height` — Height in pixels. Must be positive.

## Properties

### `Width`

```csharp
int Width
```

Gets the width of the buffer in pixels.

### `Height`

```csharp
int Height
```

Gets the height of the buffer in pixels.

### `ByteCount`

```csharp
int ByteCount => _pixels.Length
```

Gets the total number of bytes (Width × Height × 5).

## Methods

### `Get`

```csharp
(float C, float M, float Y, float K, float A) Get(int x, int y)
```

Gets the CMYK channels and alpha of a pixel, each in [0, 1]. Returns all zero for out-of-range coordinates.

### `Set`

```csharp
void Set(int x, int y, float c, float m, float yChannel, float k, float a)
```

Sets the CMYK channels and alpha of a pixel from values in [0, 1]. Out-of-range coordinates are silently ignored. Values are clamped.

## Fields

### `BytesPerPixel`

```csharp
const int BytesPerPixel = 5
```

The number of bytes each pixel occupies (C, M, Y, K, A).

---

_Source: [`src/Chuvadi.Pdf.Graphics/CmykBuffer.cs`](../../../src/Chuvadi.Pdf.Graphics/CmykBuffer.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
