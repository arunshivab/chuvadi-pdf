# Jpeg2000Codestream

**Class** in `Chuvadi.Pdf.Codecs.Jpeg2000` (Codecs)

The parsed structure of a JPEG 2000 codestream main header plus its tile-part index — everything needed to drive the decode, without the pixel stages (entropy, wavelet, colour) which follow in later checkpoints.

```csharp
public sealed class Jpeg2000Codestream
```

## Properties

### `Size`

```csharp
required SizParameters Size
```

The image and tile geometry (SIZ).

### `DefaultCodingStyle`

```csharp
required CodingStyleParameters DefaultCodingStyle
```

The default coding style (COD).

### `DefaultQuantization`

```csharp
required QuantizationParameters DefaultQuantization
```

The default quantization (QCD).

### `ComponentCodingStyles`

```csharp
IReadOnlyList<CodingStyleParameters?> ComponentCodingStyles
```

Per-component coding-style overrides from main-header COC segments, indexed by component. An entry is null where no COC applies and the default COD governs that component. The list length equals the component count (it may be empty only when no SIZ component count was available).

### `ComponentQuantizations`

```csharp
IReadOnlyList<QuantizationParameters?> ComponentQuantizations
```

Per-component quantization overrides from main-header QCC segments, indexed by component. An entry is null where no QCC applies and the default QCD governs that component. The list length equals the component count.

### `ProgressionChanges`

```csharp
IReadOnlyList<ProgressionChange> ProgressionChanges
```

Main-header progression-order changes (POC); empty when none. A tile-part's own POC overrides these for that tile.

### `ComponentRoiShifts`

```csharp
IReadOnlyList<int> ComponentRoiShifts
```

Per-component ROI max-shift value from main-header RGN markers (0 = no ROI); indexed by component, empty when no RGN.

### `TileParts`

```csharp
IReadOnlyList<TilePart> TileParts
```

The tile-parts, in codestream order.

### `FromJp2`

```csharp
bool FromJp2
```

True when the codestream came wrapped in a JP2 file (box format).

---

_Source: [`src/Chuvadi.Pdf.Codecs.Jpeg2000/Jpeg2000Codestream.cs`](../../../src/Chuvadi.Pdf.Codecs.Jpeg2000/Jpeg2000Codestream.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
