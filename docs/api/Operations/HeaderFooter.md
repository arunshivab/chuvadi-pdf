# HeaderFooter

**Class** in `Chuvadi.Pdf.Operations` (Operations)

Adds running headers and/or footers to a document, with three strategies for how the bands interact with existing content (see `PageContentFit`): overlay in the margins, always reserve-and-scale, or scale only when content intrudes. Header/footer text supports the same tokens as `TextStamper` (page numbers in several styles, file name/path, caller-supplied date/time, custom text), each with independent left/centre/ right segments. Set `HeaderFooterOptions.Numbering` for a running `{number}` that starts at any value.

```csharp
public static class HeaderFooter
```

## Methods

### `Apply`

__static__

```csharp
static void Apply(Stream output, PdfDocument document, HeaderFooterOptions options) => Apply(output, document, options, false)
```

Binary-compatibility overload for 3.36.0 callers; forwards to the 3.37.0 signature with its defaults (D-535, P-1).

### `Apply`

__static__

```csharp
static void Apply(Stream output, PdfDocument document, HeaderFooterOptions options, bool allowSignatureInvalidation = false)
```

Applies a header and/or footer to `document`.

**Parameters**

- `output` — The stream to write the updated PDF to.
- `document` — The source document.
- `options` — Header/footer content and layout options. <exception cref="ArgumentNullException"> Thrown when any argument is null. </exception>
- `allowSignatureInvalidation` — When `false` (the default) and the source carries a digital signature, the write is refused with a `SignedDocumentModificationException`, because rewriting the file invalidates the signature; pass `true` to rewrite anyway, reporting the voided signature through `OnWarning` (3.37.0, D-530).

### `ResolveSegments`

__static__

```csharp
static IReadOnlyList<HeaderFooterSegment> ResolveSegments(PdfDocument document, int pageIndex, HeaderFooterOptions options)
```

Resolves exactly what `Apply(System.IO.Stream, Chuvadi.Pdf.Documents.PdfDocument, Chuvadi.Pdf.Operations.HeaderFooterOptions)` would draw on one page — each non-empty header/footer segment with its token-substituted text and its placement — without writing a document. A live preview built from these segments matches the output byte-for-byte in text and position, because `Apply(System.IO.Stream, Chuvadi.Pdf.Documents.PdfDocument, Chuvadi.Pdf.Operations.HeaderFooterOptions)` draws from the same computation.

**Parameters**

- `document` — The document the options will be applied to.
- `pageIndex` — Zero-based page to resolve.
- `options` — The header/footer options.

**Returns:** The segments in drawing order (header left/centre/right, then footer). Empty when `pageIndex` is not targeted by `HeaderFooterOptions.PageIndices` or nothing resolves to text. <exception cref="ArgumentNullException"> Thrown when `document` or `options` is null. </exception> <exception cref="ArgumentOutOfRangeException"> Thrown when `pageIndex` is outside the document. </exception>

### `ResolveText`

__static__

```csharp
static string ResolveText(string template, int pageIndex, int totalPages, HeaderFooterOptions options)
```

Substitutes header/footer tokens in a single template for one page, using the same context `Apply(System.IO.Stream, Chuvadi.Pdf.Documents.PdfDocument, Chuvadi.Pdf.Operations.HeaderFooterOptions)` builds (1-based page number, total pages, `HeaderFooterOptions.FilePath`, `HeaderFooterOptions.Timestamp` and, since 3.38.0, the `HeaderFooterOptions.Numbering` value for the page). On a page that the numbering skips, `{number}` is empty here, while `ResolveSegments` and `Apply` leave out the whole segment.

**Parameters**

- `template` — Template text containing tokens such as `{page}`.
- `pageIndex` — Zero-based page index.
- `totalPages` — Total page count.
- `options` — Supplies the file path and timestamp tokens.

**Returns:** The substituted text. <exception cref="ArgumentNullException"> Thrown when `template` or `options` is null. </exception>

---

_Source: [`src/Chuvadi.Pdf.Operations/HeaderFooter.cs`](../../../src/Chuvadi.Pdf.Operations/HeaderFooter.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
