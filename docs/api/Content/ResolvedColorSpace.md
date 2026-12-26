# ResolvedColorSpace

**Class** in `Chuvadi.Pdf.Content` (Content)

A resolved PDF colour space that converts its colour components to sRGB.

```csharp
public sealed class ResolvedColorSpace
```

## Properties

### `Kind`

```csharp
Family Kind => _kind
```

Gets the colour-space family.

### `ComponentCount`

```csharp
int ComponentCount => _componentCount
```

Gets the number of colour components the space expects.

### `IsPattern`

```csharp
bool IsPattern => _kind == Family.Pattern
```

Gets a value indicating whether this is a Pattern space.

### `HasIccTransform`

```csharp
bool HasIccTransform => IccUsable()
```

Gets whether this space carries a usable embedded ICC profile that `ToRgb` applies: an ICCBased space whose profile is a device (Gray/RGB/CMYK) transform matching the component count (3.37.0, D-445). When false, `ToRgb` uses the alternate/math path.

## Methods

### `CmykConverter`

__static__

```csharp
static ResolvedColorSpace? CmykConverter(ResolvedColorSpace? contentSpace, ResolvedColorSpace? outputIntent)
```

Picks the colour space through which a 4-component (CMYK) colour should be converted to RGB for a shading or vector fill (3.37.0, #61): the content's own space when it is an ICCBased /N 4 profile; otherwise the document's CMYK `outputIntent` when the content space is DeviceCMYK (or absent). Returns null when neither applies — the caller then uses the naive subtractive math. Separation/DeviceN and non-CMYK spaces return null (they convert through their own `ToRgb`).

**Parameters**

- `contentSpace` — The content's declared colour space, or null.
- `outputIntent` — The document's CMYK output-intent space, or null.

**Returns:** The space to convert CMYK through, or null for the naive path.

### `DefaultDecode`

```csharp
double[] DefaultDecode()
```

The default `/Decode` ranges for an image in this space (PDF 32000-1:2008 §8.9.5.2, Table 89): two values (min, max) per component. [0, 1] for the device, CIE, ICC and tint (Separation/DeviceN) spaces; [0, 100] for Lab's L* and the space's a*/b* range for the others. Used by the raster decoder to map raw samples of any space to colour components (H-15, D-490).

**Returns:** A `2 × ComponentCount` array of (min, max) pairs.

### `ToRgb`

```csharp
double[] ToRgb(double[] components)
```

Converts colour components to sRGB. Components shorter than `ComponentCount` are treated as zero; longer inputs ignore the surplus. The result is three channels in [0, 1].

**Parameters**

- `components` — The colour components (sc / scn operands).

**Returns:** An sRGB triple in [0, 1].

### `Parse`

__static__

```csharp
static ResolvedColorSpace? Parse(PdfPrimitive colorSpace, PdfObjectStore objects)
```

Parses a colour-space object: a name (such as `/DeviceRGB`) or an array (such as `[/ICCBased stream]`). Returns `null` when the object cannot be understood.

**Parameters**

- `colorSpace` — The colour-space primitive.
- `objects` — The object store used to resolve references.

**Returns:** The resolved space, or `null`.

---

_Source: [`src/Chuvadi.Pdf.Content/ResolvedColorSpace.cs`](../../../src/Chuvadi.Pdf.Content/ResolvedColorSpace.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
