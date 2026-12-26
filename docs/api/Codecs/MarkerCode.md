# MarkerCode

**Class** in `Chuvadi.Pdf.Codecs.Jpeg2000` (Codecs)

JPEG 2000 codestream marker codes (the two-byte values beginning `0xFF`), ITU-T T.800 Annex A. The delimiting markers `Soc`, `Sod`, `Eoc`, `Sop` and `Eph` carry no length field; every other marker is followed by a two-byte segment length.

```csharp
public static class MarkerCode
```

## Fields

### `Soc`

```csharp
const int Soc = 0xFF4F
```

Start of codestream (delimiting).

### `Siz`

```csharp
const int Siz = 0xFF51
```

Image and tile size.

### `Cod`

```csharp
const int Cod = 0xFF52
```

Coding style default.

### `Coc`

```csharp
const int Coc = 0xFF53
```

Coding style component.

### `Rgn`

```csharp
const int Rgn = 0xFF5E
```

Region of interest.

### `Qcd`

```csharp
const int Qcd = 0xFF5C
```

Quantization default.

### `Qcc`

```csharp
const int Qcc = 0xFF5D
```

Quantization component.

### `Poc`

```csharp
const int Poc = 0xFF5F
```

Progression order change.

### `Tlm`

```csharp
const int Tlm = 0xFF55
```

Tile-part lengths, main header.

### `Plm`

```csharp
const int Plm = 0xFF57
```

Packet length, main header.

### `Plt`

```csharp
const int Plt = 0xFF58
```

Packet length, tile-part header.

### `Ppm`

```csharp
const int Ppm = 0xFF60
```

Packed packet headers, main header.

### `Ppt`

```csharp
const int Ppt = 0xFF61
```

Packed packet headers, tile-part header.

### `Crg`

```csharp
const int Crg = 0xFF63
```

Component registration.

### `Com`

```csharp
const int Com = 0xFF64
```

Comment.

### `Sot`

```csharp
const int Sot = 0xFF90
```

Start of tile-part.

### `Sop`

```csharp
const int Sop = 0xFF91
```

Start of packet (delimiting, in-bitstream).

### `Eph`

```csharp
const int Eph = 0xFF92
```

End of packet header (delimiting, in-bitstream).

### `Sod`

```csharp
const int Sod = 0xFF93
```

Start of data (delimiting).

### `Eoc`

```csharp
const int Eoc = 0xFFD9
```

End of codestream (delimiting).

---

_Source: [`src/Chuvadi.Pdf.Codecs.Jpeg2000/MarkerCode.cs`](../../../src/Chuvadi.Pdf.Codecs.Jpeg2000/MarkerCode.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
