# TilePart

**Class** in `Chuvadi.Pdf.Codecs.Jpeg2000` (Codecs)

One tile-part from an SOT marker segment (ITU-T T.800 §A.4.2): which tile it belongs to, its position in that tile's sequence, and the byte range of its packet data (between SOD and the next SOT/EOC). The data is not decoded in this checkpoint.

```csharp
public sealed class TilePart
```

## Properties

### `TileIndex`

```csharp
int TileIndex
```

Tile index (Isot), zero-based, in raster order over the tile grid.

### `DeclaredLength`

```csharp
long DeclaredLength
```

Tile-part length in bytes (Psot) as declared by SOT, or 0 when "to EOC".

### `TilePartIndex`

```csharp
int TilePartIndex
```

This tile-part's index within its tile (TPsot).

### `TilePartCount`

```csharp
int TilePartCount
```

Number of tile-parts for this tile (TNsot), or 0 when not yet known.

### `DataOffset`

```csharp
int DataOffset
```

Offset of the tile-part's packet data (just after SOD) in the codestream.

### `DataLength`

```csharp
int DataLength
```

Length of the tile-part's packet data in bytes.

### `CodingStyle`

```csharp
CodingStyleParameters? CodingStyle
```

Per-tile coding-style override (COD in the tile-part header), or null.

### `Quantization`

```csharp
QuantizationParameters? Quantization
```

Per-tile quantization override (QCD in the tile-part header), or null.

### `ProgressionChanges`

```csharp
IReadOnlyList<ProgressionChange> ProgressionChanges
```

Per-tile progression-order changes (POC in the tile-part header); empty when none.

### `ComponentRoiShifts`

```csharp
IReadOnlyList<int> ComponentRoiShifts
```

Per-component ROI max-shift from RGN markers in the tile-part header (0 = none); empty when no tile RGN.

### `PackedPacketHeaders`

```csharp
IReadOnlyList<byte> PackedPacketHeaders
```

Packed packet-header bytes from this tile-part's PPT marker segments (Ippt, concatenated in Zppt order); empty when the packet headers are in-line in the bit-stream. When present, packet headers are read from here and only the packet bodies remain in the tile-part data (ITU-T T.800 §A.7.5).

---

_Source: [`src/Chuvadi.Pdf.Codecs.Jpeg2000/TilePart.cs`](../../../src/Chuvadi.Pdf.Codecs.Jpeg2000/TilePart.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
