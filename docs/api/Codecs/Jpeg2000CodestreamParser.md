# Jpeg2000CodestreamParser

**Class** in `Chuvadi.Pdf.Codecs.Jpeg2000` (Codecs)

Parses a JPEG 2000 Part 1 codestream (or a JP2 file wrapping one) into a `Jpeg2000Codestream`: the SIZ/COD/QCD main header and the tile-part index. Every structural bound is checked against a `Jpeg2000Limits` before allocation, so a hostile header cannot force a large allocation.

```csharp
public static class Jpeg2000CodestreamParser
```

## Methods

### `Parse`

__static__

```csharp
static Jpeg2000Codestream Parse(byte[] data, Jpeg2000Limits? limits = null)
```

Parses `data` — a raw code-stream or a JP2 file — using `limits` (or `Jpeg2000Limits.Default` when null). Throws `Jpeg2000Exception` on malformed input, an unsupported construct, or a limit breach.

**Parameters**

- `data` — The stream bytes (raw code-stream or JP2 file).
- `limits` — The bounds to enforce; null uses the defaults.

---

_Source: [`src/Chuvadi.Pdf.Codecs.Jpeg2000/Jpeg2000CodestreamParser.cs`](../../../src/Chuvadi.Pdf.Codecs.Jpeg2000/Jpeg2000CodestreamParser.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
