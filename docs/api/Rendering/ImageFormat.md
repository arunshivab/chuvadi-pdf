# ImageFormat

**Enum** in `Chuvadi.Pdf.Rendering.DisplayList` (Rendering)

Raster format of image pixel data.

```csharp
public enum ImageFormat
```

## Values

| Name | Description |
|---|---|
| `Raw` | Raw raw byte buffer in the declared color space. |
| `Jpeg` | JPEG-encoded (DCT). Pass through unchanged where possible. |
| `Png` | PNG-encoded (FlateDecode-based). |
| `Jpx` | JPEG 2000 (JPXDecode) codestream bytes. N-2 (D-495): these are NOT raw samples — a sink must decode them through `ImageDecoding`, never interpret `ImageOp.PixelData` as pixels. |

---

_Source: [`src/Chuvadi.Pdf.Rendering.DisplayList/RenderOp.cs`](../../../src/Chuvadi.Pdf.Rendering.DisplayList/RenderOp.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
