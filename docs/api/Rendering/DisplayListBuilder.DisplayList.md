# DisplayListBuilder

**Class** in `Chuvadi.Pdf.Rendering.DisplayList` (Rendering)

Builds a `PageDisplayList` by walking a page's content stream and translating each PDF operator to a `RenderOp`.

```csharp
public static class DisplayListBuilder
```

## Methods

### `Build`

__static__

```csharp
static PageDisplayList Build(PdfDocument document, int pageIndex, OptionalContentVisibility optionalContent, AnnotationMode annotations, bool flattenTransforms) => Build(document, pageIndex, optionalContent, annotations, flattenTransforms, false, false)
```

Binary-compatibility overload for 3.36.0 callers; forwards to the 3.37.0 signature with its defaults (D-535, P-1).

### `Build`

__static__

```csharp
static PageDisplayList Build(PdfDocument document, int pageIndex, bool flattenTransforms = false)
```

Builds a display list for the given page.

**Parameters**

- `document` — The source document.
- `pageIndex` — Zero-based page index.
- `flattenTransforms` — When true, the returned list contains no `TransformOp`s: the current transformation matrix is already baked into every op's geometry (and exposed per-op, e.g. `PathOp.Ctm`), so a consumer walking the raw op list never has to track a transform stack. Renderers that interpret `TransformOp` should leave this false (the default), which preserves the full op stream.

### `Build`

__static__

```csharp
static PageDisplayList Build(PdfDocument document, int pageIndex, OptionalContentVisibility optionalContent, bool flattenTransforms = false)
```

Builds the display list for one page with an explicit layer visibility: content in hidden optional-content groups is left out (pass `OptionalContentVisibility.AllVisible` to keep everything, as redaction verification does).

**Parameters**

- `document` — The document.
- `pageIndex` — Zero-based page index.
- `optionalContent` — Which layers are visible.
- `flattenTransforms` — As for `Build(PdfDocument, int, bool)`.

**Returns:** The page's display list. <exception cref="ArgumentNullException">Thrown when an argument is null.</exception> <exception cref="ArgumentOutOfRangeException">Thrown when the page index is out of range.</exception>

### `Build`

__static__

```csharp
static PageDisplayList Build(PdfDocument document, int pageIndex, OptionalContentVisibility optionalContent, AnnotationMode annotations, bool flattenTransforms = false, bool warnOnGraphicsStateDepth = false, bool viewerStyleStreamJoin = false)
```

Builds the display list for one page with an `AnnotationMode` (3.31): `AnnotationMode.Print` for printing (the Print flag decides), `AnnotationMode.FormFieldsOnly`, or `AnnotationMode.None`. The other overloads use `AnnotationMode.View`.

**Parameters**

- `document` — The document.
- `pageIndex` — Zero-based page index.
- `optionalContent` — Which layers are visible.
- `annotations` — Which annotations are drawn.
- `flattenTransforms` — As for `Build(PdfDocument, int, bool)`.
- `warnOnGraphicsStateDepth` — When `true` (set by the SVG render path), over-deep graphics-state nesting is warned through the document's receiver and drawing continues; when `false` (the default, used by the text/search reading path and redaction) it throws `PdfLimitExceededException` (3.37.0, D-421 / D-436 B).
- `viewerStyleStreamJoin` — When `true`, the page's content streams are joined without the §7.8.2 whitespace separator (matching Poppler for a string split across streams); default `false` is spec-correct (3.37.0, backlog #73).

**Returns:** The page's display list. <exception cref="ArgumentNullException">Thrown when an argument is null.</exception> <exception cref="ArgumentOutOfRangeException">Thrown when the page index is out of range.</exception>

### `Build`

__static__

```csharp
static PageDisplayList Build(PdfDocument document, int pageIndex, AnnotationMode annotations, bool flattenTransforms = false)
```

Builds the display list for one page with the document's default layer visibility and an `AnnotationMode` (3.31).

**Parameters**

- `document` — The document.
- `pageIndex` — Zero-based page index.
- `annotations` — Which annotations are drawn.
- `flattenTransforms` — As for `Build(PdfDocument, int, bool)`.

**Returns:** The page's display list. <exception cref="ArgumentNullException">Thrown when `document` is null.</exception> <exception cref="ArgumentOutOfRangeException">Thrown when the page index is out of range.</exception>

---

_Source: [`src/Chuvadi.Pdf.Rendering.DisplayList/DisplayListBuilder.cs`](../../../src/Chuvadi.Pdf.Rendering.DisplayList/DisplayListBuilder.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
