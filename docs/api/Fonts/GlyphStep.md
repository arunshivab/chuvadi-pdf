# GlyphStep

**Record** in `Chuvadi.Pdf.Fonts` (Fonts)

One glyph step over a text show operand (3.37.0, D-492 C-1): the number of bytes the code occupies, its advance `Width` in 1000-unit glyph space, and whether it is a single-byte space (code 32) subject to word spacing. Produced by `PdfFont.StepGlyphs(byte[])`.

```csharp
public readonly record struct GlyphStep(int ByteLength, double Width, bool WordSpaceByte)
```

---

_Source: [`src/Chuvadi.Pdf.Fonts/PdfFont.cs`](../../../src/Chuvadi.Pdf.Fonts/PdfFont.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
