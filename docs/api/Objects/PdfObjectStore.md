# PdfObjectStore

**Class** in `Chuvadi.Pdf.Objects` (Objects)

In-memory store for PDF indirect objects, with lazy indirect reference resolution.

```csharp
public sealed class PdfObjectStore : IPdfObjectResolver
```

## Remarks

`PdfObjectStore` is the central object graph used during PDF reading, writing, and modification. It maps `PdfObjectId` values to `PdfIndirectObject` instances and resolves `PdfReference` primitives to their target values. Lazy loading: the store does not pre-populate itself. Objects are added on demand as the reader encounters them or as the document model requests them. An optional `Func{T, TResult}` loader delegate can be provided to load objects on demand from the underlying PDF stream. Thread safety: not thread-safe. Synchronise externally if needed.

## Constructors

### `PdfObjectStore()`

Creates an empty `PdfObjectStore` with no loader. Objects must be added explicitly via `Add(PdfIndirectObject)`.

### `PdfObjectStore(Func<PdfObjectId, PdfIndirectObject?> loader)`

Creates a `PdfObjectStore` with a loader delegate. When an object is not in the store, the loader is called and the result is cached.

**Parameters**

- `loader` — A function that loads an object given its `PdfObjectId`. Return null when the object does not exist.

## Properties

### `Limits`

```csharp
PdfLimits? Limits
```

Gets or sets the resource limits for work on this document's objects (set from `PdfOpenOptions.Limits` when the document is opened). `PageRasterizer` and `TextExtractor` apply them to every call. Null: no limits.

### `OnWarning`

```csharp
Action<PdfWarning>? OnWarning
```

Gets or sets the receiver of warnings about fallbacks taken while working on this document's objects (set from `PdfOpenOptions.OnWarning` when the document is opened). It is called on the thread doing the work; an exception it throws passes to the caller of that work. Null: warnings are not reported.

### `Count`

```csharp
int Count => _objects.Count
```

Gets the number of objects currently loaded in the store.

### `Objects`

```csharp
IEnumerable<PdfIndirectObject> Objects => _objects.Values
```

Gets the indirect objects ALREADY LOADED into the store — not the file's objects. The store loads lazily (see the type remarks), so on a freshly opened document this is almost empty and grows only as objects are resolved. It never includes object-stream-compressed objects or the objects of earlier incremental revisions that nothing has resolved yet. To enumerate everything a file holds, walk the xref (`Chuvadi.Pdf.Objects.XrefTable`) and resolve each entry by id, or walk the document's pages/resources; do not treat this set as the whole file (D-504). A public file-wide enumerator is planned for a future release.

## Methods

### `Add`

```csharp
void Add(PdfIndirectObject obj)
```

Adds or replaces an indirect object in the store.

### `Add`

```csharp
void Add(PdfObjectId id, PdfPrimitive value)
```

Adds a primitive with the given identity as an indirect object.

### `Remove`

```csharp
bool Remove(PdfObjectId id)
```

Removes the object with the given identity from the store. Returns true if it was present.

### `TryGet`

```csharp
bool TryGet(PdfObjectId id, out PdfIndirectObject? obj)
```

Attempts to get the indirect object with the given identity. If not in the store and a loader was provided, the loader is called.

### `Resolve`

```csharp
PdfPrimitive Resolve(PdfPrimitive primitive)
```

<inheritdoc/>

### `ResolveById`

```csharp
PdfPrimitive ResolveById(PdfObjectId id)
```

<inheritdoc/>

### `Contains`

```csharp
bool Contains(PdfObjectId id)
```

<inheritdoc/>

### `ResolveAs<T>`

```csharp
T? ResolveAs<T>(PdfPrimitive primitive) where T : PdfPrimitive
```

Resolves a primitive and attempts to cast the result to <typeparamref name="T"/>. Returns null when the object is missing or the value is not of the expected type.

### `ResolveDictionaryEntry<T>`

```csharp
T? ResolveDictionaryEntry<T>(PdfDictionary dictionary, PdfName key)
```

Resolves a `PdfDictionary` entry that may be a direct or indirect value. Returns null when the key is absent or the value is of the wrong type.

---

_Source: [`src/Chuvadi.Pdf.Objects/PdfObjectStore.cs`](../../../src/Chuvadi.Pdf.Objects/PdfObjectStore.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
