# ImageDecodeLimits

**Class** in `Chuvadi.Pdf.Images` (Images)

Caller-settable ceilings for the image decoders, enforced <b>before</b> any pixel buffer is allocated so a small, malformed or hostile file cannot demand a huge allocation from its header alone.

```csharp
public sealed class ImageDecodeLimits
```

## Remarks

The defaults are generous enough for ordinary images (including large scans) yet refuse the pathological cases a few header bytes can claim. A decoder throws `ImageException` when an image, or an animation, exceeds these. Pass a larger instance to raise them for input you trust (3.37.0, D-708).

## Properties

### `Default`

__static__

```csharp
static ImageDecodeLimits Default
```

The ceilings used when a caller passes none.

### `MaxPixels`

```csharp
long MaxPixels
```

The largest image, in pixels (width × height), that will be decoded. Default: 256Mpx (an image up to ~16384 × 16384; about 1 GiB as RGBA). Computed in 64-bit, so it also guards against the integer overflow a 65535 × 65535 header would otherwise cause.

### `MaxFrames`

```csharp
int MaxFrames
```

The largest number of frames an animation may hold. Default: 2048. A real animation of a few hundred frames is well within this; a runaway frame count is refused.

### `MaxTotalPixels`

```csharp
long MaxTotalPixels
```

The largest total pixel count an animation may decode — the sum, over frames, of the logical-screen area each composited frame occupies (frames × screen width × height). Default: 1Gpx (about 4 GiB as RGBA). `MaxPixels` bounds a single frame and `MaxFrames` the count, but neither bounds their product: a tiny file can declare a large screen and many small frames and so demand frames × screen bytes. `GifDecoder.DecodeAll` checks this before compositing each frame, so a few kilobytes cannot force gigabytes (3.37.0 cp8, D-731, F-4). Computed in 64-bit. The default still admits a real several-hundred-frame animation.

---

_Source: [`src/Chuvadi.Pdf.Images/ImageDecodeLimits.cs`](../../../src/Chuvadi.Pdf.Images/ImageDecodeLimits.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
