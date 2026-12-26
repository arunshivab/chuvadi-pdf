# MeshShadeOp

**Class** in `Chuvadi.Pdf.Rendering.Raster` (Rendering)

Paints a Gouraud-shaded triangle mesh shading (PDF 32000-1:2008 §8.7.4.5.5–.6, Types 4 and 5) across the active clip region. Each triangle's three vertices carry a page-space position (the CTM already applied) and a colour; the interior is filled by barycentric interpolation of the vertex colours.

```csharp
public sealed class MeshShadeOp : RenderOp
```

## Constructors

### `MeshShadeOp(IReadOnlyList<MeshTriangle> triangles, IReadOnlyList<ClipPath>? clips = null)`

Initialises a `MeshShadeOp`.

**Parameters**

- `triangles` — The mesh triangles, vertices in page space.
- `clips` — Clip paths active when this op was emitted. <exception cref="ArgumentNullException">`triangles` is null.</exception>

## Properties

### `Triangles`

```csharp
IReadOnlyList<MeshTriangle> Triangles
```

Gets the mesh triangles, vertices in page space.

### `Alpha`

```csharp
double Alpha
```

The constant alpha the shading is painted with, 0 to 1: the fill alpha (`/ca`) in effect times that of an enclosing transparency group.

---

_Source: [`src/Chuvadi.Pdf.Rendering.Raster/MeshShadeOp.cs`](../../../src/Chuvadi.Pdf.Rendering.Raster/MeshShadeOp.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
