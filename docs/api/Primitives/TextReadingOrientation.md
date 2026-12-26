# TextReadingOrientation

**Struct** in `Chuvadi.Pdf.Primitives` (Primitives)

The dominant reading orientation of a page's text, derived from the direction its glyphs advance in page space. Text laid out with a rotated or reversed writing direction — for example a page whose content is pre-flipped to cancel its `/Rotate` — advances along something other than page +x, so ordering runs by raw page X/Y reverses or scrambles the reading order. This value supplies oriented sort keys so the same line-group / along-line ordering reads correctly whatever the writing direction, while collapsing to the raw page coordinates (and therefore leaving ordinary +x text unchanged) for the standard orientation.

```csharp
public readonly struct TextReadingOrientation : IEquatable<TextReadingOrientation>
```

## Properties

### `Standard`

__static__

```csharp
static TextReadingOrientation Standard
```

The standard orientation: glyphs advance along page +x and lines stack down the page. Its oriented keys equal the raw page coordinates, so ordering with it is identical to ordering by raw X / Y.

### `IsStandard`

```csharp
bool IsStandard => _ux == 1.0 && _uy == 0.0
```

True for the standard +x orientation, where `AlongKey` is the page X and `LineKey` is the negated page Y — i.e. reading order is unchanged from raw page coordinates.

### `WritingDirection`

```csharp
(double X, double Y) WritingDirection => (_ux, _uy)
```

The unit writing direction in page space, snapped to a cardinal axis.

## Methods

### `AlongKey`

```csharp
double AlongKey(double x, double y) => (x * _ux) + (y * _uy)
```

The coordinate of a page-space point measured along the writing direction. Within one line, a smaller value reads earlier.

**Parameters**

- `x` — Page-space X.
- `y` — Page-space Y.

**Returns:** The along-line coordinate.

### `LineKey`

```csharp
double LineKey(double x, double y) => (x * _uy) - (y * _ux)
```

The coordinate of a page-space point measured across lines, perpendicular to the writing direction. An earlier line in reading order has a smaller value. For the standard orientation this is the negated page Y, so a higher point on the page (larger Y) reads earlier, as before.

**Parameters**

- `x` — Page-space X.
- `y` — Page-space Y.

**Returns:** The cross-line coordinate.

### `FromAdvances`

__static__

```csharp
static TextReadingOrientation FromAdvances(IEnumerable<(double Dx, double Dy, double Weight)> samples)
```

Detects the dominant orientation from weighted glyph-advance samples. Each sample is the page-space advance vector of a text run (its last glyph's end minus its first glyph's origin) with a weight (typically the glyph count). The weighted sum of the unit advance directions is snapped to the nearest cardinal axis (+x, +y, −x, −y). With no usable sample — every advance is degenerate — the result is `Standard`.

**Parameters**

- `samples` — The advance-vector samples (dx, dy, weight).

**Returns:** The dominant reading orientation.

### `Equals`

```csharp
bool Equals(TextReadingOrientation other) => _ux == other._ux && _uy == other._uy
```

Indicates whether this orientation equals another.

**Parameters**

- `other` — The orientation to compare with.

**Returns:** True when the writing directions match.

### `Equals`

```csharp
override bool Equals(object? obj) => obj is TextReadingOrientation other && Equals(other)
```

<inheritdoc/>

### `GetHashCode`

```csharp
override int GetHashCode() => HashCode.Combine(_ux, _uy)
```

<inheritdoc/>

### `==`

__static__

```csharp
static bool operator ==(TextReadingOrientation left, TextReadingOrientation right) => left.Equals(right)
```

Indicates whether two orientations are equal.

**Parameters**

- `left` — The first orientation.
- `right` — The second orientation.

**Returns:** True when they match.

### `!=`

__static__

```csharp
static bool operator !=(TextReadingOrientation left, TextReadingOrientation right) => !left.Equals(right)
```

Indicates whether two orientations differ.

**Parameters**

- `left` — The first orientation.
- `right` — The second orientation.

**Returns:** True when they differ.

---

_Source: [`src/Chuvadi.Pdf.Primitives/TextReadingOrientation.cs`](../../../src/Chuvadi.Pdf.Primitives/TextReadingOrientation.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
