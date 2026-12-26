# MeshTriangle

**Struct** in `Chuvadi.Pdf.Rendering.DisplayList` (Rendering)

One triangle of a tessellated mesh shading (types 4 to 7), in page space, with a single flat colour (the vertex-averaged RGB). Used by the SVG renderer to draw a mesh as filled polygons (3.37.0, SH-A).

```csharp
public readonly struct MeshTriangle
```

## Constructors

### `MeshTriangle(double ax, double ay, double bx, double by, double cx, double cy, double r, double g, double b)`

Initialises a `MeshTriangle`.

**Parameters**

- `ax` — First vertex x (page space).
- `ay` — First vertex y (page space).
- `bx` — Second vertex x (page space).
- `by` — Second vertex y (page space).
- `cx` — Third vertex x (page space).
- `cy` — Third vertex y (page space).
- `r` — Flat fill red, 0 to 1.
- `g` — Flat fill green, 0 to 1.
- `b` — Flat fill blue, 0 to 1.

## Properties

### `Ax`

```csharp
double Ax
```

Gets the first vertex x (page space).

### `Ay`

```csharp
double Ay
```

Gets the first vertex y (page space).

### `Bx`

```csharp
double Bx
```

Gets the second vertex x (page space).

### `By`

```csharp
double By
```

Gets the second vertex y (page space).

### `Cx`

```csharp
double Cx
```

Gets the third vertex x (page space).

### `Cy`

```csharp
double Cy
```

Gets the third vertex y (page space).

### `R`

```csharp
double R
```

Gets the flat fill red, 0 to 1.

### `G`

```csharp
double G
```

Gets the flat fill green, 0 to 1.

### `B`

```csharp
double B
```

Gets the flat fill blue, 0 to 1.

---

_Source: [`src/Chuvadi.Pdf.Rendering.DisplayList/RenderOp.cs`](../../../src/Chuvadi.Pdf.Rendering.DisplayList/RenderOp.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
