# CodingStyleParameters

**Class** in `Chuvadi.Pdf.Codecs.Jpeg2000` (Codecs)

The coding style from a COD (default) or COC (per-component) marker segment (ITU-T T.800 §A.6.1–A.6.2): decomposition levels, code-block geometry, progression, quality layers, the multiple-component transform flag and the wavelet kernel.

```csharp
public sealed class CodingStyleParameters
```

## Properties

### `StyleFlags`

```csharp
int StyleFlags
```

Raw Scod flags (bit 0 = custom precincts, bit 1 = SOP, bit 2 = EPH).

### `HasCustomPrecincts`

```csharp
bool HasCustomPrecincts => (StyleFlags & 0x01) != 0
```

Whether custom precinct sizes are present (Scod bit 0).

### `Progression`

```csharp
ProgressionOrder Progression
```

Packet progression order.

### `Layers`

```csharp
int Layers
```

Number of quality layers.

### `MultipleComponentTransform`

```csharp
int MultipleComponentTransform
```

Multiple-component transform flag (0 = none, 1 = RCT/ICT on first three components).

### `DecompositionLevels`

```csharp
int DecompositionLevels
```

Number of wavelet decomposition levels (0–32).

### `CodeBlockWidthExp`

```csharp
int CodeBlockWidthExp
```

Code-block width, as log2 minus 2 (so 2 means 16).

### `CodeBlockHeightExp`

```csharp
int CodeBlockHeightExp
```

Code-block height, as log2 minus 2.

### `CodeBlockStyle`

```csharp
int CodeBlockStyle
```

Raw code-block style flags (selective bypass, reset, termination, etc.).

### `Transform`

```csharp
WaveletTransform Transform
```

The wavelet transform kernel.

### `PrecinctSizes`

```csharp
IReadOnlyList<byte> PrecinctSizes
```

Per-resolution precinct size bytes when `HasCustomPrecincts` is set (one byte per resolution level: low nibble = width exp, high = height exp); empty when default (maximal) precincts apply.

---

_Source: [`src/Chuvadi.Pdf.Codecs.Jpeg2000/CodingStyleParameters.cs`](../../../src/Chuvadi.Pdf.Codecs.Jpeg2000/CodingStyleParameters.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
