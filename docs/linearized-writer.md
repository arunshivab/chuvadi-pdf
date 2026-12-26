# How the linearized writer works

`PdfWriter.WriteLinearized(Stream, IEnumerable<PdfIndirectObject>, PdfDictionary)`
writes a linearized ("Fast Web View") PDF as defined in ISO 32000-1:2008,
Annex F. In a linearized file, a reader that has fetched only the start of the
file can show the first page, and can then jump to any other page using the
hint tables. Since 3.37.0 (D-520/D-521) the output passes `qpdf --check` with
no warnings, and Poppler and MuPDF read it as linearized.

The code is in `src/Chuvadi.Pdf.IO/LinearizedWriter.cs` (layout) and
`src/Chuvadi.Pdf.IO/PageHintTable.cs` (hint table encoding). Both were written
from the specification alone.

> **Citations.** Sections are cited by their Annex F titles. The top-level
> numbers (F.3 for the file structure, F.4 for the hint tables) and the table
> numbers follow ISO 32000-1:2008 as the author read it. Check them against
> your copy of the standard before quoting them elsewhere.

## 1. File layout (Annex F.3, "Linearized PDF document structure")

Annex F divides the file into numbered parts. The writer emits them in this
order:

| Part | Content | What the writer puts there |
|---|---|---|
| 1 | Header | `%PDF-1.7` and a binary comment line. |
| 2 | Linearization parameter dictionary (Table F.1) | The first object in the file, holding `/Linearized 1 /L /H /O /E /N /T`. |
| 3 | First-page cross-reference table and trailer | One subsection covering the first-page object numbers. Its trailer carries the source trailer's entries plus `/Size` (whole file) and `/Prev` (the main table). |
| 4 | Catalog and document-level objects | The catalog, and the page tree root unless page 1 uses it (section 4). |
| 6 | First-page section | Page 1's page object first, then every object page 1 uses. With `/PageMode /UseOutlines`, the outline tree follows. |
| 5 | Primary hint stream | Placed right after part 6; `/E` marks where it starts. |
| 7 | Remaining pages | For each later page: its page object, then the objects only that page uses. |
| 8 | Shared objects | Objects used by two or more later pages but not by page 1. |
| 9 | Other objects | The outline group (when not with page 1), then everything else. |
| 10 | Main cross-reference table and trailer | Entries 0…n−1. The final `startxref` points at the **first-page** table, so a reader that ignores linearization still reads the whole file. |

Parameter values:

- `/L` is the file length.
- `/H [offset length]` locates the primary hint stream.
- `/O` is page 1's object number.
- `/E` is the end of the first-page section.
- `/N` is the page count.
- `/T` is the offset of the end-of-line just before entry 0 of the main table.

## 2. Renumbering

A page offset hint table records only *how many* objects each page has. A
reader can locate a page's objects only if they are numbered consecutively,
starting at the page object, in file order. So the writer renumbers every
object:

- The main section takes 0…n−1 in file order: page 2's object is 1, its
  objects follow, then page 3, then the shared and other objects.
- The first-page section takes the numbers above that: the parameter
  dictionary, the catalog, page 1's objects, then the hint stream.

Every reference is rewritten to match. **No value and no stream byte changes;
only object numbers do.** A reference to an object that isn't in the input
stays a reference, pointing at a **free** cross-reference entry. That keeps its
meaning: a reference to a free object is null (ISO 32000-1 §7.3.10).

## 3. Inherited page attributes

A linearized reader fetches a page object on its own. It does not walk up the
page tree to collect inherited values. So each page gets its own copy of the
`/Resources`, `/MediaBox`, `/CropBox` and `/Rotate` it would inherit (§7.7.3.4),
and those entries are removed from the page tree nodes. Every page is still
shown exactly as before. Without this step, Poppler showed pages from nested
trees without their fonts.

## 4. Which objects belong to a page

Annex F splits a file into per-page sections, document-level objects and
other objects. The writer decides where each object goes like this:

1. **Document-level (part 4).** Whatever the catalog's `/AcroForm`,
   `/Threads`, `/OpenAction` and `/ViewerPreferences` reach belongs to no page,
   even when a page uses it too. This covers a form's widgets and its `/DR`
   font.
2. **Outlines.** What `/Outlines` reaches forms one group. It goes with page 1
   when the document opens with outlines shown, and in part 9 otherwise.
3. **Pages.** A page's objects are everything reachable from its page object.
   Every reference is followed; a walk stops only at the page tree, at other
   pages, and at the document-level and outline objects above. `/Thumb`
   (thumbnails sit with the other objects) and the page's own `/Parent` are not
   followed.
4. **Other catalog entries** (structure tree, `/Names`, `/Metadata`…). Their
   objects belong to page 1 if page 1 uses them. They never belong to a later
   page; a later page lists them as shared only if page 1 owns them.
5. **The catalog is a waypoint, not a wall.** A page or a document-level
   object can lead back to the catalog; a FieldMDP signature's `/Reference`
   naming the catalog is the common case. The catalog itself stays in part 4,
   but the walk carries on through it, and what lies beyond belongs to whoever
   reached it. When page 1 reaches it, that includes the page tree root, which
   then moves into the first-page section before `/E`.

An object used by one later page goes in that page's section. One used by
several later pages goes in the shared section. Anything page 1 uses goes in
the first-page section.

## 5. The primary hint stream (Annex F.4, "Hint tables")

The stream body holds, in order:

- the **page offset hint table** (Tables F.3, F.4);
- the **shared object hint table** (Tables F.5, F.6), at the offset in `/S`;
- when there are outlines, an **outline hint table**: a generic hint table
  located by `/O`.

Encoding details:

- **Headers** are fixed-size big-endian integers: 36 bytes for the page table
  and 24 for the shared table.
- **Entries are stored item by item.** All pages' item 1, then all pages' item
  2, and so on, with each item's run starting on a byte boundary. The
  shared-object entries are stored the same way.
- **Bit widths.** Each item is stored as its difference from the header's
  least value. The width is the bits needed for the largest difference, and it
  is 0 when all values are equal.
- **Page 1's entry** counts every object in the first-page section and lists
  no shared references.
- **Shared object table.** It holds one entry per first-page-section object,
  then one per shared-section object; each object is its own group. A later
  page's shared references are indexes into this list.
- **Content stream items.** Items 6/7 (offset and length of the content
  stream) describe the page's first content stream when it is in the page's
  own section, and are 0 otherwise.
- **Offsets after the hint stream** are recorded as if the hint stream were not
  in the file.

## 6. One pass, then a self-check

Every value whose digit count could move other bytes is written in a
fixed-width, space-padded field: the parameter dictionary's numbers and the
first-page trailer's `/Prev`. Every offset inside the hint tables is a fixed
32-bit item. So all sizes are known before any offset is, and the layout is
computed in a single pass.

The whole file is assembled in memory and checked before any byte reaches the
caller's stream:

- every cross-reference offset lands on its own `N 0 obj`;
- `/L`, `/E`, `/H` and `/T` match the bytes;
- the final `startxref` points at the first-page table;
- the hint tables decode back to the layout that was planned, page by page.

## 7. When the writer refuses (fail-closed)

The writer throws `LinearizedWriteNotSupportedException` and **writes
nothing** when:

- there is no page reachable from the catalog, or the catalog is missing;
- the page tree reaches a node twice (a cycle, or a page listed twice), has a
  `/Kids` entry that is not a reference, or is nested deeper than 1024 levels;
- an object number appears twice in the input;
- the trailer has `/Encrypt`, because renumbering would break the encryption
  keys (§7.6.2);
- the file would exceed the hint tables' 32-bit offsets;
- the self-check (section 6) fails.

The writer also refuses a **signed document** fail-closed: when the objects
carry a digital signature — a signed `/ByteRange` (reached through `/AcroForm`
`/Fields`, through a page's `/Annots`, or at any nesting depth) or a non-empty
catalog `/Perms` — `PdfWriter.WriteLinearized` throws
`LinearizedWriteNotSupportedException` and writes nothing, because linearizing
renumbers the whole file and would invalidate the signature. Pass
`allowSignatureInvalidation: true` to linearize it anyway, producing a file whose
signature no longer verifies (the signature dictionary is still written, over a
byte range the rewrite has changed); when the caller also supplies a warning sink, the voided signature is
reported through it as a `SignaturesInvalidated` warning (the writer has no
`PdfDocument` of its own through which to raise it). This mirrors, at the flat
object-list level, the fail-closed detector in `PdfDocument.HasSignature`, so the
linearized writer refuses the same signed shapes as every other write path
(3.37.0, D-528/D-530; documented here in 3.37.0, D-632, L-1).

Separately, a non-null `preserveEncryption` lock throws `PdfEncryptionException`.

## 8. Not produced

The writer does not produce:

- object streams or cross-reference streams in linearized output;
- an overflow hint stream (part 11);
- thumbnail, named-destination, interactive-form or other optional hint
  tables (only the outline table is written);
- MD5 signatures in the shared object hint table;
- a "first page" other than page 1 of the page tree.

## 9. Testing

- `tests/Chuvadi.Pdf.IO.Tests/LinearizedWriterAnnexFTests.cs` checks the
  layout in-process (the rules above, fail-closed behaviour, and the hint table
  encoding).
- `tests/Chuvadi.Pdf.IO.Tests/LinearizedExternalCheckTests.cs` runs qpdf and
  Poppler, as black-box checkers on Chuvadi's own output only, on the fixtures
  and on generated documents. When qpdf or Poppler is not on PATH the test logs
  that and returns. Set `CHUVADI_REQUIRE_QPDF=1` (CI) to make that a failure.
- When qpdf warns on a new file, narrow it with
  `tools/Chuvadi.Pdf.Tools.LinearizeShrink` (see its README), then add the
  minimal shape as a regression case.
