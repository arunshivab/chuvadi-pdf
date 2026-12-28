# PdfWarningKind

**Enum** in `Chuvadi.Pdf.Primitives` (Primitives)

What a `PdfWarning` reports.

```csharp
public enum PdfWarningKind
```

## Values

| Name | Description |
|---|---|
| `FontSubstituted` | An embedded font program could not be read; the text is drawn with the substitute used for a font that is not embedded. |
| `GlyphSkipped` | A glyph outline in an embedded font is damaged; that glyph draws nothing. |
| `ShadingSkipped` | A shading could not be used (unsupported type or damaged entries); its paint is skipped. |
| `AppearanceNotGenerated` | An annotation needed an appearance made from its own entries (a form field with `/NeedAppearances`, or an annotation with no `/AP`), and it could not be made; the annotation draws nothing (3.31). |
| `StreamDamaged` | A stream's data could not be decoded (for example an invalid Flate stream); it is treated as damaged and what it holds (an image, a form, the objects of an object stream) is skipped. The reason says why (3.32.0). |
| `ContentOperatorSkipped` | A content stream operator could not be used and is skipped, for example a path operator with no current point (no `m` before it); the subject names the operator (3.33.0). |
| `ImageSkipped` | An image could not be drawn and is skipped: its format is not supported yet (JPEG 2000), its data could not be decoded as an image, its colour space or bit depth is not supported, or its `/Mask` could not be read (the image is then left out rather than drawn unmasked). The reason says which (3.34.0). |
| `StructureTreeDropped` | A document-rewriting operation (merge, page rotate/reorder/delete/extract, annotation add) could not carry the source's structure tree (`/StructTreeRoot` — the tags that drive PDF/UA and reflow) into the output, so the output is untagged; the rest of the high-value structure (bookmarks, named destinations, form fields, page labels, language, title) is preserved (3.37.0, D-421, IO-04 / 0.10c). |
| `GraphicsStateDepthExceeded` | A page's graphics-state nesting (`q` without a matching `Q`) exceeded `PdfLimits.MaxGraphicsStateDepth` while rendering to a raster image or to SVG. The render warns and keeps drawing rather than failing (text extraction and redaction still throw). Other memory bounds remain in force (3.37.0, D-421 / D-436 B). |
| `OutlineDepthTruncated` | The document's bookmark (outline) tree nests deeper than the reader's supported depth (256 levels), so the items below that depth are not read — and an operation that preserves outlines (such as merge) keeps only the levels that were read. The shallower bookmarks are intact (3.37.0, backlog #77 / DOC-01). |
| `Jbig2RecoveryApplied` | A malformed JBIG2 image stream was decoded by taking a lenient recovery rather than failing: an out-of-range symbol-dictionary export run was capped to the symbols available, or a text region that referred to no symbol dictionary fell back to the dictionaries decoded so far. A spec-valid stream never triggers these recoveries, so the image is a best effort from damaged data; the reason says which recovery was taken (3.37.0, D-477). |
| `SignaturesInvalidated` | A document carrying a digital signature (a signed `/ByteRange`, or a permissions dictionary `/Perms`) was rewritten after the caller opted in to doing so — by any write path (save, redaction, linearization, compression, merge, stamp, flatten, crop and the rest). The rewrite renumbers the file's objects and so invalidates the existing signature; the caller accepted that by passing the opt-in option (3.37.0, D-528; extended to every write path in D-530). Without the opt-in the operation fails closed instead. Linearization raises this only when the caller supplies a warning sink (`PdfWriter.WriteLinearized` has no document of its own). |
| `StampSourceSignatureNotCarried` | A stamp operation (`Chuvadi.Pdf.Operations.PageStamper`) drew a stamp whose <em>source</em> document carried a digital signature. The source is only read — its page is imported as a form XObject and its bytes are never rewritten — so the source file's own signature is untouched, but the signed appearance is not carried into the stamped output as a valid signature. The target document is still guarded for invalidation in the ordinary way (`SignaturesInvalidated`); this warning concerns the read-only source only, and the operation proceeds (3.37.0, D-632, N-1). |
| `CharacterLeftOut` | A page's text holds a character that the output format cannot carry (U+FFFE or U+FFFF in SVG: XML allows neither, and a browser refuses the whole file). The character is left out of the output's text and its glyph is still drawn, if the font or the one that stands in for it has the glyph; the reason says where (3.38.0, D-1074, D-1086). Text extraction keeps it. |
| `TextPositionUncertain` | The file does not state the widths of some text, so where it is drawn depends on the viewer, and redaction could not match its characters with a rectangle: each text run the rectangle may touch was removed whole. The subject names the fonts, the reason gives the number of runs (3.38.0, D-1114). |

---

_Source: [`src/Chuvadi.Pdf.Primitives/PdfWarningKind.cs`](../../../src/Chuvadi.Pdf.Primitives/PdfWarningKind.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
