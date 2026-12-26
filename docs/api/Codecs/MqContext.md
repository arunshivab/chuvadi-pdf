# MqContext

**Struct** in `Chuvadi.Pdf.Codecs.Jpeg2000` (Codecs)

One adaptive context state of the MQ arithmetic coder: the current index into the probability-estimation state machine and the sense of the more-probable symbol. EBCOT Tier-1 keeps an array of these, one per coding context.

```csharp
public struct MqContext
```

## Constructors

### `MqContext(byte index, byte mps)`

Initialises a context to a starting index and MPS.

**Parameters**

- `index` — The initial Qe-table index.
- `mps` — The initial more-probable symbol.

## Fields

### `Index`

```csharp
byte Index
```

The state-machine index (0–46) into the Qe table.

### `Mps`

```csharp
byte Mps
```

The more-probable symbol (0 or 1).

---

_Source: [`src/Chuvadi.Pdf.Codecs.Jpeg2000/MqContext.cs`](../../../src/Chuvadi.Pdf.Codecs.Jpeg2000/MqContext.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
