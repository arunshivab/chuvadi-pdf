# CMapParseResult

**Class** in `Chuvadi.Pdf.Fonts` (Fonts)

The full result of parsing a ToUnicode CMap: the bf-char/bf-range mappings and the declared codespace ranges.

```csharp
public sealed class CMapParseResult
```

## Properties

### `Mapping`

```csharp
required IReadOnlyDictionary<int, string> Mapping
```

Code → Unicode string mapping from bfchar/bfrange sections.

### `CodespaceRanges`

```csharp
required IReadOnlyList<CodespaceRange> CodespaceRanges
```

Declared codespace ranges from begincodespacerange sections.

### `CidRanges`

```csharp
IReadOnlyList<CidRange> CidRanges
```

The `cidrange`/`cidchar` entries (code → CID), for an embedded `/Encoding` CMap. Empty for a ToUnicode CMap (which has no CID map).

### `WMode`

```csharp
int? WMode
```

The CMap body's `/WMode` writing-mode entry (0 = horizontal, 1 = vertical) read from its tokens, or `null` when the body does not declare it (the CMap default is then 0). Comments are ignored and any whitespace is allowed between the name and its value (D-502 N-1a).

---

_Source: [`src/Chuvadi.Pdf.Fonts/CMapParser.cs`](../../../src/Chuvadi.Pdf.Fonts/CMapParser.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
