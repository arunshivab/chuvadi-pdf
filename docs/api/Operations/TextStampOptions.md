# TextStampOptions

**Class** in `Chuvadi.Pdf.Operations` (Operations)

Options for a single-line text stamp or page number: where it goes, how it looks, how it is numbered, and whether it follows the page's rotation. Used by `TextStamper` and `StampPipeline`.

```csharp
public sealed class TextStampOptions
```

## Properties

### `Anchor`

```csharp
StampAnchor Anchor
```

Gets or initialises where on the page the text sits. Default: `StampAnchor.BottomCenter`.

### `MarginX`

```csharp
double MarginX
```

Gets or initialises the horizontal inset from the page edge, in points. Default: 24.

### `MarginY`

```csharp
double MarginY
```

Gets or initialises the vertical inset from the page edge, in points. Default: 24.

### `FontSize`

```csharp
double FontSize
```

Gets or initialises the font size in points. Default: 9.

### `Color`

```csharp
ColorF Color
```

Gets or initialises the text colour. Default: black.

### `PageIndices`

```csharp
IReadOnlyCollection<int>? PageIndices
```

Gets or initialises the zero-based page indices to stamp, or null (the default) for every page.

### `Numbering`

```csharp
StampNumbering? Numbering
```

Gets or initialises the running number for the `{number}` token, or null (the default) for none. Pages it skips (`StampNumbering.FirstPage`) are not stamped, even when they are in `PageIndices`. The sequence counts every page of the document. Without a numbering, `{number}` is replaced by nothing.

### `PlaceInDisplaySpace`

```csharp
bool PlaceInDisplaySpace
```

Gets or initialises whether the text is placed on the page as a viewer shows it: inside the shown box (the CropBox intersected with the MediaBox) and upright after the page's `/Rotate`, whether that is set on the page or inherited. Default: false, the placement on the unrotated MediaBox that the other overloads use.

### `FilePath`

```csharp
string? FilePath
```

Gets or initialises the source file path for the `{filename}` and `{filepath}` tokens, or null.

### `Timestamp`

```csharp
DateTimeOffset? Timestamp
```

Gets or initialises the timestamp for the date/time tokens, or null.

### `FontData`

```csharp
byte[]? FontData
```

Gets or initialises the bytes of a TrueType/OpenType font to use as the primary face (shaped and subset-embedded), or null (the default) to use the built-in face for each script. In a `StampPipeline`, null uses the pipeline's own font.

---

_Source: [`src/Chuvadi.Pdf.Operations/TextStampOptions.cs`](../../../src/Chuvadi.Pdf.Operations/TextStampOptions.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
