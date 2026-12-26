# PdfMeshShading

**Class** in `Chuvadi.Pdf.Content` (Content)

A parsed mesh shading (PDF 32000-1:2008 §8.7.4.5.5–.8, Types 4–7) decoded to triangles for rendering: `Triangles` carry decoded shading-space coordinates and colour components, and `VertexRgb` resolves a vertex to sRGB through the shading's `/Function` and colour space. Gouraud meshes (Types 4/5) give one triangle per record; Coons and tensor-product patch meshes (Types 6/7) are tessellated into a triangle grid over each patch, with the four corner colours blended bilinearly. The raw element parser `ParseRaw` (shared with the redaction trimmer) handles all of Types 4–7 at the bit level.

```csharp
public sealed class PdfMeshShading
```

## Properties

### `ShadingType`

```csharp
int ShadingType
```

The shading type: 4 (free-form), 5 (lattice-form), 6 (Coons patch) or 7 (tensor-product patch).

### `Triangles`

```csharp
IReadOnlyList<Triangle> Triangles
```

The decoded triangles, each with three coloured vertices. For patch meshes (Types 6/7) these are the triangles tessellated across each patch.

## Methods

### `ParseRaw`

__static__

```csharp
static IReadOnlyList<MeshElement>? ParseRaw(byte[] data, MeshLayout layout)
```

Parses the raw elements of a Type 4–7 mesh data stream under `layout`. Parses under both the byte-aligned and packed record conventions and requires them to agree when both parse; returns null when the data cannot be parsed unambiguously. Shared by the renderer and the redaction trimmer (the single mesh parser, D-464 / SH-C).

**Parameters**

- `data` — The decoded mesh data (filters already applied).
- `layout` — The bit layout read from the shading dictionary.

**Returns:** The raw elements, or null when unparseable.

### `Parse`

__static__

```csharp
static PdfMeshShading? Parse(PdfDictionary dict, byte[] data, PdfObjectStore objects, ResolvedColorSpace? cmykOutputIntent = null)
```

Parses a Type 4 or 5 mesh shading from its already-decoded data stream and decodes it to coloured triangles for rendering. Returns null when the shading is not a Type 4/5 mesh, or the dictionary or data cannot be parsed.

**Parameters**

- `dict` — The shading stream's dictionary.
- `data` — The decoded mesh data (filters already applied).
- `objects` — The object store for resolving references.
- `cmykOutputIntent` — The document's CMYK output-intent space, used to convert a DeviceCMYK mesh's colours through a profile (3.37.0, #61); null keeps the naive path. An ICCBased mesh always converts through its own profile.

**Returns:** The parsed, decoded mesh, or null.

### `VertexRgb`

```csharp
(double R, double G, double B) VertexRgb(double[] components)
```

Resolves a vertex's decoded components to sRGB: through the shading's `/Function` when present, then its colour space (or by component count when no colour space is set — 1 gray, 4 CMYK, otherwise the first three).

**Parameters**

- `components` — The vertex's decoded components.

**Returns:** Red, green and blue each in [0, 1].

---

_Source: [`src/Chuvadi.Pdf.Content/PdfMeshShading.cs`](../../../src/Chuvadi.Pdf.Content/PdfMeshShading.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
