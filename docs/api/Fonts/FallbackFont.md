# FallbackFont

**Class** in `Chuvadi.Pdf.Fonts.Rendering` (Fonts)

A caller-supplied fallback face, consulted for code points the resolved PDF font has no glyph for (3.37.0, #69). Opt-in: with no fallback face the renderer behaves as before (the missing glyph draws nothing). Build one with `FromBytes` or `FromStream` and set it on the render options; a caller reading a font file from disk does so itself (viewing assemblies never touch disk) and passes the bytes or stream. The library bundles no CJK face of its own.

```csharp
public sealed class FallbackFont
```

## Methods

### `FromBytes`

__static__

```csharp
static FallbackFont FromBytes(byte[] fontData)
```

Loads a fallback face from TrueType/OpenType font bytes. The bytes are parsed through the standard font loaders and their limits; a malformed face throws, exactly as an embedded font would.

**Parameters**

- `fontData` — The TrueType/OpenType font data.

**Returns:** The fallback face. <exception cref="ArgumentNullException">`fontData` is null.</exception>

### `FromStream`

__static__

```csharp
static FallbackFont FromStream(Stream stream)
```

Loads a fallback face from a stream of font bytes.

**Parameters**

- `stream` — The stream to read the font from.

**Returns:** The fallback face. <exception cref="ArgumentNullException">`stream` is null.</exception>

### `HasGlyph`

```csharp
bool HasGlyph(int codePoint)
```

True when the face has a glyph for `codePoint`.

**Parameters**

- `codePoint` — The Unicode code point.

**Returns:** Whether a glyph other than .notdef is present.

### `GetGlyphPath`

```csharp
Path GetGlyphPath(int codePoint, double pointSize)
```

Returns the glyph outline for `codePoint` scaled to `pointSize` points (glyph space, Y up), or an empty path when the face has no glyph for it or the outline cannot be produced.

**Parameters**

- `codePoint` — The Unicode code point.
- `pointSize` — The font size in points.

**Returns:** The scaled glyph outline, or an empty path.

---

_Source: [`src/Chuvadi.Pdf.Fonts.Rendering/FallbackFont.cs`](../../../src/Chuvadi.Pdf.Fonts.Rendering/FallbackFont.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
