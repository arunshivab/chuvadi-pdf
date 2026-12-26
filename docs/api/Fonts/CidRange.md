# CidRange

**Record** in `Chuvadi.Pdf.Fonts` (Fonts)

A `cidrange`/`cidchar` entry of an embedded CMap: character codes `Lo`..`Hi` map to CIDs starting at `StartCid` (so code `c` maps to `StartCid + (c - Lo)`). A single `cidchar` is the degenerate range with `Lo` == `Hi`.

```csharp
public readonly record struct CidRange(int Lo, int Hi, int StartCid, int ByteCount)
```

---

_Source: [`src/Chuvadi.Pdf.Fonts/CMapParser.cs`](../../../src/Chuvadi.Pdf.Fonts/CMapParser.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
