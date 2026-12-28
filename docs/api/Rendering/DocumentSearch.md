# DocumentSearch

**Class** in `Chuvadi.Pdf.Rendering.DisplayList` (Rendering)

Searches the text of a `PdfDocument` by page, streaming matches asynchronously.

```csharp
public static class DocumentSearch
```

## Remarks

Reads the page's text in reading order, performs a sliding-window string search, and emits matches as they're found. Cancellation is checked between pages and between matches. 

 Since 3.38.0, text that the PDF gives a replacement for (/ActualText) is searched as that replacement, and a space is read between two pieces of text only where there is a gap or a new line between them. A query is also found with a space where two pieces touch, without one across a gap too narrow to be sure of, and where its words follow each other in the order the page is drawn in or in the order of its lines.

## Methods

### `SearchAsync`

__static__

```csharp
static async IAsyncEnumerable<SearchMatch> SearchAsync(PdfDocument document, string query, SearchOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
```

Searches the document for occurrences of `query`.

---

_Source: [`src/Chuvadi.Pdf.Rendering.DisplayList/DocumentSearch.cs`](../../../src/Chuvadi.Pdf.Rendering.DisplayList/DocumentSearch.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
