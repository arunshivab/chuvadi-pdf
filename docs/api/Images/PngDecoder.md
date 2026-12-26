# PngDecoder

**Class** in `Chuvadi.Pdf.Images` (Images)

Decodes a PNG image into an `ImageFrame`.

```csharp
public static class PngDecoder
```

## Remarks

Supports: 
 
- Colour types: Grayscale (0), RGB (2), Indexed (3), Grayscale+Alpha (4), RGBA (6) 
- Bit depths: 1, 2, 4, 8 (16-bit downsampled to 8-bit) 
- Row filters: None, Sub, Up, Average, Paeth 
- Interlacing: None and Adam7 (interlace method 1), de-interlaced to the full image  PNG Specification 1.2 — http://www.libpng.org/pub/png/spec/1.2/

## Methods

### `Decode`

__static__

```csharp
static ImageFrame Decode(byte[] data) => Decode(data, null, null)
```

Binary-compatibility overload for 3.36.0 callers (D-737): the 3.37.0 image work added optional `limits`/`onWarning` parameters, which changed the compiled signature, so this restores the original one-argument token and forwards with the defaults. Keeps assemblies built against 3.36.0 working. 

 Unlike the signature-policy overloads, this forwards the 3.37.0 <b>safe default</b> (`ImageDecodeLimits.Default`, a 256&#160;Mpx ceiling), not 3.36.0's unlimited behaviour (G-1, D-755). 3.36.0 had no pixel ceiling, so a binary built against it now refuses a valid PNG larger than 256&#160;Mpx that it used to decode; raise or remove the ceiling by recompiling and calling the overload that takes `ImageDecodeLimits`. The ceiling is a resource guard, not a behaviour switch, so it is kept on by default for old binaries too.

**Parameters**

- `data` — The raw PNG bytes.

**Returns:** A decoded `ImageFrame`.

### `Decode`

__static__

```csharp
static ImageFrame Decode(Stream input) => Decode(input, null, null)
```

Binary-compatibility overload for 3.36.0 callers (D-737); forwards to the current signature with the defaults, including the 256&#160;Mpx `ImageDecodeLimits.Default` ceiling (G-1, D-755).

**Parameters**

- `input` — The stream positioned at the start of the PNG.

**Returns:** A decoded `ImageFrame`.

### `Decode`

__static__

```csharp
static ImageFrame Decode(byte[] data, ImageDecodeLimits? limits = null, Action<string>? onWarning = null)
```

Decodes a PNG from a byte array.

**Parameters**

- `data` — The raw PNG bytes.
- `limits` — Size ceilings; `null` uses `ImageDecodeLimits.Default` (3.37.0 cp8, D-731).
- `onWarning` — Optional sink for non-fatal issues; may be `null`. Threaded for parity with the other decoders (3.37.0 cp8, D-731).

**Returns:** A decoded `ImageFrame`. <exception cref="ImageException">Thrown on invalid PNG data, or when the image exceeds `limits`.</exception>

### `Decode`

__static__

```csharp
static ImageFrame Decode(Stream input, ImageDecodeLimits? limits = null, Action<string>? onWarning = null)
```

Decodes a PNG from a stream.

**Parameters**

- `input` — The stream positioned at the start of the PNG.
- `limits` — Size ceilings; `null` uses `ImageDecodeLimits.Default`.
- `onWarning` — Optional sink for non-fatal issues; may be `null`.

**Returns:** A decoded `ImageFrame`. <exception cref="ImageException">Thrown on invalid PNG data, or when the image exceeds `limits`.</exception>

---

_Source: [`src/Chuvadi.Pdf.Images/PngDecoder.cs`](../../../src/Chuvadi.Pdf.Images/PngDecoder.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
