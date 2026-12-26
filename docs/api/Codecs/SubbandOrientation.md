# SubbandOrientation

**Enum** in `Chuvadi.Pdf.Codecs.Jpeg2000` (Codecs)

The wavelet subband a code-block belongs to. The orientation selects the zero-coding context assignment (ITU-T T.800 Table D.1): LL and LH use the same assignment, HL swaps the roles of horizontal and vertical neighbours, and HH keys off the diagonal.

```csharp
public enum SubbandOrientation
```

## Values

| Name | Description |
|---|---|
| `LL` | The LL (approximation) band — only at the lowest resolution. |
| `HL` | The HL (horizontally high-pass) band. |
| `LH` | The LH (vertically high-pass) band. |
| `HH` | The HH (diagonally high-pass) band. |

---

_Source: [`src/Chuvadi.Pdf.Codecs.Jpeg2000/SubbandOrientation.cs`](../../../src/Chuvadi.Pdf.Codecs.Jpeg2000/SubbandOrientation.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
