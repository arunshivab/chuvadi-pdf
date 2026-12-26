# Jpeg2000Decoder

**Class** in `Chuvadi.Pdf.Codecs.Jpeg2000` (Codecs)

Decodes a JPEG 2000 Part-1 codestream (or JP2 file) to component sample planes (ITU-T T.800). Entry point for the PDF `/JPXDecode` image path.

```csharp
public static class Jpeg2000Decoder
```

## Methods

### `Decode`

__static__

```csharp
static DecodedImage Decode(byte[] data, Jpeg2000Limits? limits = null, int resolutionReduction = 0)
```

Decodes a codestream or JP2 file to its component sample planes.

**Parameters**

- `data` — The raw `/JPXDecode` bytes (codestream or JP2 file).
- `limits` — Resource caps for untrusted input; defaults applied when null.
- `resolutionReduction` — How many of the finest wavelet resolution levels to discard: 0 decodes at full resolution, 1 at half, and so on (ITU-T T.800 §B.5). Clamped per component to that component's decomposition depth.

**Returns:** The decoded component planes and geometry.

---

_Source: [`src/Chuvadi.Pdf.Codecs.Jpeg2000/Jpeg2000Decoder.cs`](../../../src/Chuvadi.Pdf.Codecs.Jpeg2000/Jpeg2000Decoder.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
