# QuantizationStyle

**Enum** in `Chuvadi.Pdf.Codecs.Jpeg2000` (Codecs)

The quantization style (ITU-T T.800 Table A.28, Sqcd low 5 bits).

```csharp
public enum QuantizationStyle
```

## Values

| Name | Description |
|---|---|
| `None` | No quantization (reversible 5/3): one exponent per subband. |
| `ScalarDerived` | Scalar derived: a single step size, derived for every subband. |
| `ScalarExpounded` | Scalar expounded: an explicit step size per subband. |

---

_Source: [`src/Chuvadi.Pdf.Codecs.Jpeg2000/QuantizationParameters.cs`](../../../src/Chuvadi.Pdf.Codecs.Jpeg2000/QuantizationParameters.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
