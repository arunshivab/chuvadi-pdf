# DecodedImage

**Class** in `Chuvadi.Pdf.Codecs.Jpeg2000` (Codecs)

The output of the JPEG 2000 decode: one row-major sample plane per component (level-shifted and clamped to the component range), with the image geometry and per-component bit depth and sign. The PDF image pipeline maps these to an `ImageFrame` using the colour space.

```csharp
public sealed class DecodedImage
```

## Constructors

### `DecodedImage(int width, int height, int[][] components, int[] componentWidths, int[] componentHeights, int[] bitDepths, bool[] signed)`

Creates a decoded image.

**Parameters**

- `width` — The image width in samples (the reference grid).
- `height` — The image height in samples (the reference grid).
- `components` — The per-component sample planes (row-major).
- `componentWidths` — The per-component plane width (image width divided by the component sub-sampling factor, rounded up).
- `componentHeights` — The per-component plane height.
- `bitDepths` — The per-component bit depth.
- `signed` — The per-component signedness.

## Properties

### `Width`

```csharp
int Width
```

The image width in samples (the reference grid).

### `Height`

```csharp
int Height
```

The image height in samples (the reference grid).

### `ComponentCount`

```csharp
int ComponentCount => Components.Length
```

The number of components.

### `Components`

```csharp
int[][] Components
```

The per-component sample planes (row-major). Plane `c` has length `ComponentWidths`[c] × `ComponentHeights`[c], which equals Width × Height only when that component is not sub-sampled.

### `ComponentWidths`

```csharp
int[] ComponentWidths
```

The per-component plane width (image width divided by the sub-sampling factor, rounded up).

### `ComponentHeights`

```csharp
int[] ComponentHeights
```

The per-component plane height.

### `BitDepths`

```csharp
int[] BitDepths
```

The per-component bit depth.

### `Signed`

```csharp
bool[] Signed
```

The per-component signedness.

---

_Source: [`src/Chuvadi.Pdf.Codecs.Jpeg2000/DecodedImage.cs`](../../../src/Chuvadi.Pdf.Codecs.Jpeg2000/DecodedImage.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
