# ImageFrame

**Class** in `Chuvadi.Pdf.Images` (Images)

A decoded image frame held in a `PixelBuffer`.

```csharp
public sealed class ImageFrame
```

## Remarks

`ImageFrame` is the output of all decoders (`JpegDecoder`, `PngDecoder`) and the input to all encoders (`PngEncoder`, `BmpEncoder`). The pixel data is always stored in the `Chuvadi.Pdf.Graphics.PixelBuffer` BGRA format regardless of the original image colour space. The `OriginalFormat` property records what the source image looked like before conversion. A frame decoded from a DeviceCMYK (or four-component ICCBased) source may additionally retain its native CMYK samples (see `HasCmyk` and `GetCmyk`) alongside the BGRA pixels, so a consumer that composites in CMYK — a CMYK transparency group (PDF 32000-1:2008 §11.4.7) — can deposit the exact ink values instead of a lossy RGB round-trip. The BGRA pixels are unchanged, so every existing consumer behaves exactly as before.

## Constructors

### `ImageFrame(PixelBuffer pixels, ImageColorFormat originalFormat)`

Initialises an `ImageFrame` from an existing buffer.

### `ImageFrame(PixelBuffer pixels, ImageColorFormat originalFormat, byte[]? cmykSamples)`

Initialises an `ImageFrame` from an existing buffer, optionally retaining the source's native CMYK samples.

**Parameters**

- `pixels` — The decoded pixels in BGRA format.
- `originalFormat` — The colour format of the source before conversion.
- `cmykSamples` — The native CMYK samples, 4 bytes per pixel (C, M, Y, K) row-major in the same order as `pixels`, or `null` for no native CMYK. Must hold at least width × height × 4 bytes when supplied. <exception cref="ArgumentNullException">`pixels` is null.</exception> <exception cref="ArgumentException">`cmykSamples` is shorter than width × height × 4.</exception>

## Properties

### `Pixels`

```csharp
PixelBuffer Pixels
```

Gets the pixel data in BGRA format.

### `Width`

```csharp
int Width => Pixels.Width
```

Gets the width in pixels.

### `Height`

```csharp
int Height => Pixels.Height
```

Gets the height in pixels.

### `OriginalFormat`

```csharp
ImageColorFormat OriginalFormat
```

Gets the colour format of the source image before conversion.

### `HasCmyk`

```csharp
bool HasCmyk => _cmyk is not null
```

Gets a value indicating whether this frame retains native CMYK samples (in addition to the BGRA pixels) that `GetCmyk` can return.

## Methods

### `GetCmyk`

```csharp
(byte C, byte M, byte Y, byte K) GetCmyk(int x, int y)
```

Gets the native CMYK sample at (`x`, `y`), each channel a byte in [0, 255]. Returns all zero when no native CMYK is retained (`HasCmyk` is false) or the coordinate is out of range.

**Parameters**

- `x` — The column, 0-based.
- `y` — The row, 0-based.

**Returns:** The (C, M, Y, K) sample bytes.

### `Create`

__static__

```csharp
static ImageFrame Create(int width, int height, ImageColorFormat format)
```

Creates a new `ImageFrame` of the given dimensions, cleared to opaque white.

---

_Source: [`src/Chuvadi.Pdf.Images/ImageFrame.cs`](../../../src/Chuvadi.Pdf.Images/ImageFrame.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
