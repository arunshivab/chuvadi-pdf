# OutputIntentCmyk

**Class** in `Chuvadi.Pdf.Content` (Content)

Builds an ICC CMYK colour space from a document's output-intent profile (`PdfDocument.CmykOutputIntentProfile`), for converting DeviceCMYK through the output profile at render time (3.37.0, #61).

```csharp
public static class OutputIntentCmyk
```

## Methods

### `Resolve`

__static__

```csharp
static ResolvedColorSpace? Resolve(PdfStream? profile, PdfObjectStore objects)
```

Resolves `profile` (a 4-component ICC profile stream) into an ICC CMYK colour space, reusing the ICCBased parse path. Returns null when `profile` is null, is not a usable 4-component ICC profile, or cannot be parsed — the caller then keeps DeviceCMYK on the naive path.

**Parameters**

- `profile` — The output-intent ICC profile stream, or null.
- `objects` — The object store for resolving references.

**Returns:** The ICC CMYK colour space, or null.

---

_Source: [`src/Chuvadi.Pdf.Content/OutputIntentCmyk.cs`](../../../src/Chuvadi.Pdf.Content/OutputIntentCmyk.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
