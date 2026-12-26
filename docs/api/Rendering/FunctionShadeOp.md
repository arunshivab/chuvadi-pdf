# FunctionShadeOp

**Class** in `Chuvadi.Pdf.Rendering.Raster` (Rendering)

Paints a Type 1 (function-based) shading (PDF 32000-1:2008 §8.7.4.5.3) across the active clip region. The shading's 2-D `Domain` is mapped into page space by `DomainToPage`; each covered device pixel is mapped back into the domain and its colour evaluated from `Function`.

```csharp
public sealed class FunctionShadeOp : RenderOp
```

## Constructors

### `FunctionShadeOp(PdfFunction function, double[] domain, Transform domainToPage, ResolvedColorSpace? colorSpace, int componentCount, IReadOnlyList<ClipPath>? clips = null)`

Initialises a `FunctionShadeOp`.

**Parameters**

- `function` — The shading's colour function (2 inputs → N outputs).
- `domain` — The domain bounds [x0, x1, y0, y1].
- `domainToPage` — Maps domain (shading) space to page space (/Matrix × CTM).
- `colorSpace` — The resolved shading colour space, or null to map by component count.
- `componentCount` — The number of colour components the function outputs.
- `clips` — Clip paths active when this op was emitted. <exception cref="ArgumentNullException">`function` or `domain` is null.</exception>

## Properties

### `Function`

```csharp
PdfFunction Function
```

Gets the shading's colour function (2 inputs → N outputs).

### `Domain`

```csharp
double[] Domain
```

Gets the domain bounds [x0, x1, y0, y1].

### `DomainToPage`

```csharp
Transform DomainToPage
```

Gets the transform from domain (shading) space to page space.

### `ColorSpace`

```csharp
ResolvedColorSpace? ColorSpace
```

Gets the resolved shading colour space, or null to map by component count.

### `ComponentCount`

```csharp
int ComponentCount
```

Gets the number of colour components the function outputs.

### `Alpha`

```csharp
double Alpha
```

The constant alpha the shading is painted with, 0 to 1: the fill alpha (`/ca`) in effect times that of an enclosing transparency group.

### `CmykConverter`

```csharp
ResolvedColorSpace? CmykConverter
```

The CMYK→RGB converter for a DeviceCMYK or ICC-CMYK function shading (3.37.0, #61): the shading's own ICCBased profile, or the document CMYK output intent for a DeviceCMYK shading. Null uses the naive/alternate path.

---

_Source: [`src/Chuvadi.Pdf.Rendering.Raster/FunctionShadeOp.cs`](../../../src/Chuvadi.Pdf.Rendering.Raster/FunctionShadeOp.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
