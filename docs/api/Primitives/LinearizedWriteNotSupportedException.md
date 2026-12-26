# LinearizedWriteNotSupportedException

**Class** in `Chuvadi.Pdf.Primitives` (Primitives)

Thrown when linearized output is requested but cannot yet be produced conformantly, so the writer refuses rather than emit a file that strict readers reject.

```csharp
public sealed class LinearizedWriteNotSupportedException : PdfException
```

## Remarks

The linearized writer (ISO 32000-1 Annex F) builds the whole file in memory and checks its own layout before writing. It throws this exception, and writes nothing, when the input cannot be laid out as a conformant linearized file: no page reachable from the catalog, a page tree that reaches a node twice or holds a non-reference kid, a missing catalog, a duplicated object, a source `/Encrypt` entry (renumbering would break the encryption keys), a file too large for the hint tables' 32-bit offsets, or a layout that fails the self-check. A non-linearized save is unaffected.

## Constructors

### `LinearizedWriteNotSupportedException()`

Initialises a new instance with a default message.

### `LinearizedWriteNotSupportedException(string message) : base(message)`

Initialises a new instance with the given message.

**Parameters**

- `message` — A human-readable description of the failure.

### `LinearizedWriteNotSupportedException(string message, Exception innerException)`

Initialises a new instance with the given message and an inner exception.

**Parameters**

- `message` — A human-readable description of the failure.
- `innerException` — The exception that triggered this one.

---

_Source: [`src/Chuvadi.Pdf.Primitives/LinearizedWriteNotSupportedException.cs`](../../../src/Chuvadi.Pdf.Primitives/LinearizedWriteNotSupportedException.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
