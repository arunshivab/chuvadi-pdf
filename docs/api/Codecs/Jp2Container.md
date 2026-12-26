# Jp2Container

**Class** in `Chuvadi.Pdf.Codecs.Jpeg2000` (Codecs)

Reads the JP2 file-format box structure (ITU-T T.800 Annex I) far enough to detect a JP2 file and extract its contiguous code-stream (`jp2c` box). A PDF `JPXDecode` stream usually carries a raw code-stream, but may carry a full JP2 file; this distinguishes the two. Colour-box (`colr`/`pclr`/ `cmap`/`cdef`) interpretation is a later checkpoint.

```csharp
public static class Jp2Container
```

## Methods

### `IsJp2`

__static__

```csharp
static bool IsJp2(byte[] data)
```

True when `data` begins with the JP2 signature box (rather than a raw code-stream starting with the SOC marker).

**Parameters**

- `data` — The stream bytes.

### `ExtractCodestream`

__static__

```csharp
static byte[] ExtractCodestream(byte[] data)
```

Extracts the raw code-stream bytes from a JP2 file by locating the `jp2c` box. Throws `Jpeg2000Exception` if the box structure is malformed or no code-stream box is present.

**Parameters**

- `data` — The JP2 file bytes.

---

_Source: [`src/Chuvadi.Pdf.Codecs.Jpeg2000/Jp2Container.cs`](../../../src/Chuvadi.Pdf.Codecs.Jpeg2000/Jp2Container.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
