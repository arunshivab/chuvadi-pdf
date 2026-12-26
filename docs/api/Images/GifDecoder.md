# GifDecoder

**Class** in `Chuvadi.Pdf.Images` (Images)

Decodes a GIF image (87a or 89a) into an `ImageFrame`.

```csharp
public static class GifDecoder
```

## Remarks

A clean-room decoder written to the GIF89a specification: the logical screen and colour tables, the variable-length-code LZW image data (Appendix F), the optional four-pass row interlace, and the Graphic Control Extension's transparent-colour index (which becomes a fully transparent alpha, so an embedder turns it into a PDF soft mask). `Decode(byte[], ImageDecodeLimits, System.Action{string})` returns the first frame placed on the logical screen; `DecodeAll(byte[], ImageDecodeLimits, System.Action{string})` returns every frame of an animation, composited with its disposal method. An image whose declared size exceeds `ImageDecodeLimits` is refused before any allocation. Only the BCL is used.

## Methods

### `Decode`

__static__

```csharp
static ImageFrame Decode(byte[] data, ImageDecodeLimits? limits = null, Action<string>? onWarning = null)
```

Decodes the first frame of a GIF from a byte array.

**Parameters**

- `data` — The complete GIF file bytes.
- `limits` — Size ceilings; `null` uses `ImageDecodeLimits.Default`.
- `onWarning` — Optional sink for non-fatal issues (truncated data); may be `null`.

**Returns:** The first frame, composited onto the logical screen. <exception cref="ArgumentNullException">`data` is null.</exception> <exception cref="ImageException">The bytes are not a decodable GIF, or the image exceeds `limits`.</exception>

### `Decode`

__static__

```csharp
static ImageFrame Decode(Stream input, ImageDecodeLimits? limits = null, Action<string>? onWarning = null)
```

Decodes the first frame of a GIF from a stream.

**Parameters**

- `input` — The stream positioned at the start of the GIF.
- `limits` — Size ceilings; `null` uses `ImageDecodeLimits.Default`.
- `onWarning` — Optional sink for non-fatal issues; may be `null`.

**Returns:** The first frame, composited onto the logical screen. <exception cref="ArgumentNullException">`input` is null.</exception> <exception cref="ImageException">The bytes are not a decodable GIF, or the image exceeds `limits`.</exception>

### `DecodeAll`

__static__

```csharp
static List<ImageFrame> DecodeAll(byte[] data, ImageDecodeLimits? limits = null, Action<string>? onWarning = null)
```

Decodes every frame of a GIF, composited onto the logical screen.

**Parameters**

- `data` — The complete GIF file bytes.
- `limits` — Size and frame-count ceilings; `null` uses `ImageDecodeLimits.Default`.
- `onWarning` — Optional sink for non-fatal issues: a frame after the first that could not be decoded (the frames read so far are still returned) and truncated image data (the undecoded pixels are left transparent). May be `null`.

**Returns:** One `ImageFrame` per decodable image block, in order, each the full logical-screen image after that frame has been drawn and the previous frames composited per their GIF disposal methods (none/do-not-dispose, restore-to-background, restore-to-previous). A single-frame GIF returns one frame, identical to `Decode(byte[], ImageDecodeLimits, System.Action{string})`. If a frame <em>after</em> the first fails to decode, the frames up to it are returned and the failure is reported through `onWarning` (3.37.0, D-708, O-1). <exception cref="ArgumentNullException">`data` is null.</exception> <exception cref="ImageException"> The bytes are not a decodable GIF, the first frame fails to decode, or the image or animation exceeds `limits`. </exception>

---

_Source: [`src/Chuvadi.Pdf.Images/GifDecoder.cs`](../../../src/Chuvadi.Pdf.Images/GifDecoder.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
