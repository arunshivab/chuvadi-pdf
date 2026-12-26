# GroupBlendSpace

**Enum** in `Chuvadi.Pdf.Rendering.Raster` (Rendering)

The colour space a transparency group's objects are blended and composited in (PDF 32000-1:2008 §11.4.7, the group's `/CS` entry). Decides whether a layered group accumulates in RGB (the default) or in CMYK, so that per-channel separable blend modes act on the declared components. Since 3.37.0 (#68).

```csharp
public enum GroupBlendSpace
```

## Values

| Name | Description |
|---|---|
| `Rgb` | The group composites in RGB. This is the default for every group whose `/CS` is absent, DeviceGray, DeviceRGB or any three-component space, and matches the behaviour of every release before 3.37.0. |
| `Cmyk` | The group composites in CMYK: its interior objects accumulate in a CMYK buffer and separable blend modes act per cyan/magenta/yellow/key channel, converting to RGB only at the group boundary. Selected when the group's `/CS` is DeviceCMYK or an ICCBased space with four components. |

---

_Source: [`src/Chuvadi.Pdf.Rendering.Raster/GroupBlendSpace.cs`](../../../src/Chuvadi.Pdf.Rendering.Raster/GroupBlendSpace.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
