# ComponentSize

**Class** in `Chuvadi.Pdf.Codecs.Jpeg2000` (Codecs)

One component's sample descriptor from the SIZ segment.

```csharp
public sealed class ComponentSize
```

## Properties

### `BitDepth`

```csharp
int BitDepth
```

Bit depth of the component's samples (1–38).

### `Signed`

```csharp
bool Signed
```

Whether the component's samples are signed.

### `SubsampleX`

```csharp
int SubsampleX
```

Horizontal sub-sampling factor (XRsiz, ≥ 1).

### `SubsampleY`

```csharp
int SubsampleY
```

Vertical sub-sampling factor (YRsiz, ≥ 1).

---

_Source: [`src/Chuvadi.Pdf.Codecs.Jpeg2000/SizParameters.cs`](../../../src/Chuvadi.Pdf.Codecs.Jpeg2000/SizParameters.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
