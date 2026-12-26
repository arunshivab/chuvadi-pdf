# CjkFallbackFonts

**Class** in `Chuvadi.Pdf.Fonts.Cjk` (Fonts)

Resolves the bundled CJK fallback face for a PDF font's `CIDSystemInfo` ordering (3.37.0, #69). Set the result on `RenderOptions.CjkFallbackFont` so non-embedded CJK text draws real glyphs. Each face is a subset Noto Sans CJK Regular (SIL OFL 1.1), trimmed to its Adobe ordering's character set. Returns null for an unknown ordering, or when the subset for a known ordering has not been bundled — callers treat null as "no fallback" (opt-out), never an error.

```csharp
public static class CjkFallbackFonts
```

## Methods

### `ForOrdering`

__static__

```csharp
static FallbackFont? ForOrdering(string ordering)
```

The bundled fallback face for an Adobe ordering (`Japan1`, `GB1`, `CNS1` or `Korea1`), or null for an unknown ordering or one whose subset is not bundled. Cached per ordering.

**Parameters**

- `ordering` — The Adobe ordering from the font's CIDSystemInfo.

**Returns:** The fallback face, or null. <exception cref="ArgumentNullException">`ordering` is null.</exception>

### `ForCidSystemInfo`

__static__

```csharp
static FallbackFont? ForCidSystemInfo(string registry, string ordering)
```

The bundled fallback face for a `CIDSystemInfo` registry and ordering; non-Adobe registries return null. Convenience over `ForOrdering`.

**Parameters**

- `registry` — The CIDSystemInfo registry (e.g. `Adobe`).
- `ordering` — The CIDSystemInfo ordering.

**Returns:** The fallback face, or null. <exception cref="ArgumentNullException">A parameter is null.</exception>

---

_Source: [`src/Chuvadi.Pdf.Fonts.Cjk/CjkFallbackFonts.cs`](../../../src/Chuvadi.Pdf.Fonts.Cjk/CjkFallbackFonts.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
