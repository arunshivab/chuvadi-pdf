# QuantizationParameters

**Class** in `Chuvadi.Pdf.Codecs.Jpeg2000` (Codecs)

The quantization from a QCD (default) or QCC (per-component) marker segment (ITU-T T.800 §A.6.4–A.6.5): the style, guard bits, and the raw per-subband step-size words (interpreted at the dequantisation stage in a later checkpoint).

```csharp
public sealed class QuantizationParameters
```

## Properties

### `Style`

```csharp
QuantizationStyle Style
```

The quantization style.

### `GuardBits`

```csharp
int GuardBits
```

Number of guard bits (0–7).

### `StepSizes`

```csharp
IReadOnlyList<int> StepSizes
```

The raw step-size words: one byte each for `QuantizationStyle.None` (exponent in the high 5 bits), otherwise one 16-bit word each (5-bit exponent + 11-bit mantissa). Decoded at dequantisation.

---

_Source: [`src/Chuvadi.Pdf.Codecs.Jpeg2000/QuantizationParameters.cs`](../../../src/Chuvadi.Pdf.Codecs.Jpeg2000/QuantizationParameters.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
