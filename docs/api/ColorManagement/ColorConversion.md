# ColorConversion

**Class** in `Chuvadi.Pdf.ColorManagement` (ColorManagement)

Static color-conversion helpers. Default path uses the pure-math CMYK→sRGB approximation; pass an `IccProfile` for ICC-accurate conversion.

```csharp
public static class ColorConversion
```

## Methods

### `CmykToSrgb`

__static__

```csharp
static (byte R, byte G, byte B) CmykToSrgb(byte c, byte m, byte y, byte k)
```

Converts a single CMYK pixel to sRGB using the math approximation.

### `CmykToSrgb`

__static__

```csharp
static void CmykToSrgb(ReadOnlySpan<byte> cmyk, Span<byte> rgb)
```

Converts an interleaved CMYK pixel buffer to interleaved RGB in-place.

### `CmykToSrgb`

__static__

```csharp
static void CmykToSrgb(IccProfile profile, ReadOnlySpan<byte> cmyk, Span<byte> rgb)
```

Converts an interleaved CMYK buffer to RGB using an ICC profile.

---

_Source: [`src/Chuvadi.Pdf.Color/ColorConversion.cs`](../../../src/Chuvadi.Pdf.Color/ColorConversion.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
