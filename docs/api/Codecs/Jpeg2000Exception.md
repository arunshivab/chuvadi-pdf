# Jpeg2000Exception

**Class** in `Chuvadi.Pdf.Codecs.Jpeg2000` (Codecs)

Thrown when a JPEG 2000 codestream is malformed, uses an unsupported feature, or exceeds a `Jpeg2000Limits` bound (a decompression-bomb guard).

```csharp
public sealed class Jpeg2000Exception : Exception
```

## Constructors

### `Jpeg2000Exception()`

Initialises a new instance of the `Jpeg2000Exception` class.

### `Jpeg2000Exception(string message)`

Initialises a new instance with a message.

**Parameters**

- `message` — The error message.

### `Jpeg2000Exception(string message, Exception innerException)`

Initialises a new instance with a message and an inner exception.

**Parameters**

- `message` — The error message.
- `innerException` — The underlying cause.

---

_Source: [`src/Chuvadi.Pdf.Codecs.Jpeg2000/Jpeg2000Exception.cs`](../../../src/Chuvadi.Pdf.Codecs.Jpeg2000/Jpeg2000Exception.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
