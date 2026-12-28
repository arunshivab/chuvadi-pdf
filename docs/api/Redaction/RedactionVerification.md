# RedactionVerification

**Class** in `Chuvadi.Pdf.Redaction` (Redaction)

The result of verifying that redaction regions are empty.

```csharp
public sealed class RedactionVerification
```

## Properties

### `Survivors`

```csharp
IReadOnlyList<RedactionSurvivor> Survivors
```

Gets everything still found inside the regions.

### `UncertainPages`

```csharp
IReadOnlyList<int> UncertainPages
```

Gets the zero-based indices of the pages that cannot be verified (3.38.0): the file does not state the widths of some of their text (see `PageRedactionReport.UncertainTextRunsRemoved`), so where it is drawn depends on the viewer, and it may be inside a region. The text need not be among `Survivors`. Text in a form drawn on several pages counts for the first. Empty for a file that `Redactor.ApplyWithReport` wrote with the same rectangles.

### `IsClean`

```csharp
bool IsClean => Survivors.Count == 0 && UncertainPages.Count == 0
```

Gets whether nothing survives inside any region. False, since 3.38.0, also when that cannot be told (`UncertainPages`).

### `SurvivingText`

```csharp
string SurvivingText
```

Gets the surviving glyph text, concatenated in page and drawing order.

---

_Source: [`src/Chuvadi.Pdf.Redaction/RedactionVerifier.cs`](../../../src/Chuvadi.Pdf.Redaction/RedactionVerifier.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
