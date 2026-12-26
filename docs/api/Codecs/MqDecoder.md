# MqDecoder

**Class** in `Chuvadi.Pdf.Codecs.Jpeg2000` (Codecs)

The MQ arithmetic decoder (ITU-T T.800 Annex C), the entropy engine EBCOT Tier-1 drives. Decisions are decoded against an adaptive `MqContext`; the probability-estimation state machine (the Qe table) is built in. Reads a byte range of the codestream, feeding `0xFF` past the end as the standard's marker padding so a terminated segment decodes cleanly.

```csharp
public sealed class MqDecoder : ITier1BitSource
```

## Constructors

### `MqDecoder(byte[] data, int start, int length)`

Initialises the decoder over `data`[`start` .. start+`length`) and runs INITDEC.

**Parameters**

- `data` — The buffer holding the arithmetically-coded bytes.
- `start` — The first byte offset of the coded segment.
- `length` — The length of the coded segment in bytes.

## Methods

### `Decode`

```csharp
int Decode(MqContext[] contexts, int index)
```

Decodes one binary decision against context `index` in `contexts`, adapting that context's state.

**Parameters**

- `contexts` — The context-state array.
- `index` — The context to decode against.

**Returns:** The decoded bit (0 or 1).

---

_Source: [`src/Chuvadi.Pdf.Codecs.Jpeg2000/MqDecoder.cs`](../../../src/Chuvadi.Pdf.Codecs.Jpeg2000/MqDecoder.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
