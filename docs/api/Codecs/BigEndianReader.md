# BigEndianReader

**Class** in `Chuvadi.Pdf.Codecs.Jpeg2000` (Codecs)

A forward, bounds-checked big-endian reader over a byte buffer. Every read past the end throws `Jpeg2000Exception` rather than returning garbage, so a truncated codestream fails cleanly.

```csharp
public sealed class BigEndianReader
```

## Constructors

### `BigEndianReader(byte[] data)`

Initialises a reader over `data`.

**Parameters**

- `data` — The buffer to read. Not copied.

## Properties

### `Length`

```csharp
int Length => _data.Length
```

Gets the total length of the buffer.

### `Position`

```csharp
int Position
```

Gets or sets the current read position.

### `Remaining`

```csharp
int Remaining => _data.Length - Position
```

Gets the number of bytes remaining from the current position.

## Methods

### `ReadByte`

```csharp
byte ReadByte()
```

Reads one unsigned byte.

### `ReadUInt16`

```csharp
int ReadUInt16()
```

Reads a big-endian unsigned 16-bit value.

### `ReadUInt32`

```csharp
uint ReadUInt32()
```

Reads a big-endian unsigned 32-bit value.

### `ReadUInt64`

```csharp
ulong ReadUInt64()
```

Reads a big-endian unsigned 64-bit value.

### `Skip`

```csharp
void Skip(int count)
```

Advances the position by `count` bytes.

**Parameters**

- `count` — The number of bytes to skip. Must be non-negative.

### `PeekUInt16`

```csharp
int PeekUInt16()
```

Peeks a big-endian unsigned 16-bit value without advancing.

### `PeekUInt16At`

```csharp
int PeekUInt16At(int index)
```

Reads a big-endian unsigned 16-bit value at an absolute index without moving the cursor. Throws if the index is out of range.

**Parameters**

- `index` — The absolute byte offset.

---

_Source: [`src/Chuvadi.Pdf.Codecs.Jpeg2000/BigEndianReader.cs`](../../../src/Chuvadi.Pdf.Codecs.Jpeg2000/BigEndianReader.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
