# ProgressionChange

**Class** in `Chuvadi.Pdf.Codecs.Jpeg2000` (Codecs)

One progression-order change from a POC marker segment (ITU-T T.800 §A.6.6): the resolution / component / layer sub-range and the progression order that governs the packets inside it. The packet stream is the concatenation of each change's packets, in marker order.

```csharp
public sealed class ProgressionChange
```

## Properties

### `ResolutionStart`

```csharp
int ResolutionStart
```

Resolution level index at which the change starts (inclusive, RSpoc).

### `ComponentStart`

```csharp
int ComponentStart
```

Component index at which the change starts (inclusive, CSpoc).

### `LayerEnd`

```csharp
int LayerEnd
```

Layer index (exclusive) at which the change ends (LYEpoc).

### `ResolutionEnd`

```csharp
int ResolutionEnd
```

Resolution level index (exclusive) at which the change ends (REpoc).

### `ComponentEnd`

```csharp
int ComponentEnd
```

Component index (exclusive) at which the change ends (CEpoc; 0 is read as "all components").

### `Progression`

```csharp
ProgressionOrder Progression
```

The progression order for packets inside this change (Ppoc).

---

_Source: [`src/Chuvadi.Pdf.Codecs.Jpeg2000/ProgressionChange.cs`](../../../src/Chuvadi.Pdf.Codecs.Jpeg2000/ProgressionChange.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
