# SizParameters

**Class** in `Chuvadi.Pdf.Codecs.Jpeg2000` (Codecs)

The image and tile geometry from the SIZ marker segment (ITU-T T.800 §A.5.1): the reference-grid size and offset, the tile size and offset, and the per-component bit depth, sign and sub-sampling.

```csharp
public sealed class SizParameters
```

## Properties

### `Capabilities`

```csharp
int Capabilities
```

Capabilities (Rsiz). 0 = Part-1 full; profile bits select restricted profiles.

### `GridWidth`

```csharp
long GridWidth
```

Reference grid width (Xsiz).

### `GridHeight`

```csharp
long GridHeight
```

Reference grid height (Ysiz).

### `ImageOffsetX`

```csharp
long ImageOffsetX
```

Horizontal image offset on the reference grid (XOsiz).

### `ImageOffsetY`

```csharp
long ImageOffsetY
```

Vertical image offset on the reference grid (YOsiz).

### `TileWidth`

```csharp
long TileWidth
```

Nominal tile width (XTsiz).

### `TileHeight`

```csharp
long TileHeight
```

Nominal tile height (YTsiz).

### `TileOffsetX`

```csharp
long TileOffsetX
```

Horizontal tile offset (XTOsiz).

### `TileOffsetY`

```csharp
long TileOffsetY
```

Vertical tile offset (YTOsiz).

### `Components`

```csharp
IReadOnlyList<ComponentSize> Components
```

The components (Csiz entries), in order.

### `ImageWidth`

```csharp
long ImageWidth => GridWidth - ImageOffsetX
```

The image width in pixels (Xsiz − XOsiz).

### `ImageHeight`

```csharp
long ImageHeight => GridHeight - ImageOffsetY
```

The image height in pixels (Ysiz − YOsiz).

### `TileColumns`

```csharp
long TileColumns => (GridWidth - TileOffsetX + TileWidth - 1) / TileWidth
```

Number of tile columns (T.800 eq. B-5).

### `TileRows`

```csharp
long TileRows => (GridHeight - TileOffsetY + TileHeight - 1) / TileHeight
```

Number of tile rows (T.800 eq. B-6).

---

_Source: [`src/Chuvadi.Pdf.Codecs.Jpeg2000/SizParameters.cs`](../../../src/Chuvadi.Pdf.Codecs.Jpeg2000/SizParameters.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
