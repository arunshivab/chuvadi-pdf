// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.27 — warnings for fallbacks (D-62, D-63); 3.34.0 ImageSkipped

namespace Chuvadi.Pdf.Primitives;

/// <summary>What a <see cref="PdfWarning"/> reports.</summary>
public enum PdfWarningKind
{
    /// <summary>
    /// An embedded font program could not be read; the text is drawn with
    /// the substitute used for a font that is not embedded.
    /// </summary>
    FontSubstituted,

    /// <summary>A glyph outline in an embedded font is damaged; that glyph draws nothing.</summary>
    GlyphSkipped,

    /// <summary>A shading could not be used (unsupported type or damaged entries); its paint is skipped.</summary>
    ShadingSkipped,

    /// <summary>
    /// An annotation needed an appearance made from its own entries (a form
    /// field with <c>/NeedAppearances</c>, or an annotation with no
    /// <c>/AP</c>), and it could not be made; the annotation draws nothing
    /// (3.31).
    /// </summary>
    AppearanceNotGenerated,

    /// <summary>
    /// A stream's data could not be decoded (for example an invalid Flate
    /// stream); it is treated as damaged and what it holds (an image, a form,
    /// the objects of an object stream) is skipped. The reason says why
    /// (3.32.0).
    /// </summary>
    StreamDamaged,

    /// <summary>
    /// A content stream operator could not be used and is skipped, for
    /// example a path operator with no current point (no <c>m</c> before
    /// it); the subject names the operator (3.33.0).
    /// </summary>
    ContentOperatorSkipped,

    /// <summary>
    /// An image could not be drawn and is skipped: its format is not
    /// supported yet (JPEG 2000), its data could not be decoded as an image,
    /// its colour space or bit depth is not supported, or its <c>/Mask</c>
    /// could not be read (the image is then left out rather than drawn
    /// unmasked). The reason says which (3.34.0).
    /// </summary>
    ImageSkipped,

    /// <summary>
    /// A document-rewriting operation (merge, page rotate/reorder/delete/extract,
    /// annotation add) could not carry the source's structure tree
    /// (<c>/StructTreeRoot</c> — the tags that drive PDF/UA and reflow) into the
    /// output, so the output is untagged; the rest of the high-value structure
    /// (bookmarks, named destinations, form fields, page labels, language, title)
    /// is preserved (3.37.0, D-421, IO-04 / 0.10c).
    /// </summary>
    StructureTreeDropped,

    /// <summary>
    /// A page's graphics-state nesting (<c>q</c> without a matching <c>Q</c>)
    /// exceeded <see cref="PdfLimits.MaxGraphicsStateDepth"/> while rendering to a
    /// raster image or to SVG. The render warns and keeps drawing rather than
    /// failing (text extraction and redaction still throw). Other memory bounds
    /// remain in force (3.37.0, D-421 / D-436 B).
    /// </summary>
    GraphicsStateDepthExceeded,

    /// <summary>
    /// The document's bookmark (outline) tree nests deeper than the reader's
    /// supported depth (256 levels), so the items below that depth are not read —
    /// and an operation that preserves outlines (such as merge) keeps only the
    /// levels that were read. The shallower bookmarks are intact (3.37.0,
    /// backlog #77 / DOC-01).
    /// </summary>
    OutlineDepthTruncated,

    /// <summary>
    /// A malformed JBIG2 image stream was decoded by taking a lenient recovery rather
    /// than failing: an out-of-range symbol-dictionary export run was capped to the
    /// symbols available, or a text region that referred to no symbol dictionary fell
    /// back to the dictionaries decoded so far. A spec-valid stream never triggers these
    /// recoveries, so the image is a best effort from damaged data; the reason says which
    /// recovery was taken (3.37.0, D-477).
    /// </summary>
    Jbig2RecoveryApplied,

    /// <summary>
    /// A document carrying a digital signature (a signed <c>/ByteRange</c>, or a
    /// permissions dictionary <c>/Perms</c>) was rewritten after the caller opted
    /// in to doing so — by any write path (save, redaction, linearization,
    /// compression, merge, stamp, flatten, crop and the rest). The rewrite
    /// renumbers the file's objects and so invalidates the existing signature; the
    /// caller accepted that by passing the opt-in option (3.37.0, D-528; extended
    /// to every write path in D-530). Without the opt-in the operation fails
    /// closed instead. Linearization raises this only when the caller supplies a
    /// warning sink (<c>PdfWriter.WriteLinearized</c> has no document of its own).
    /// </summary>
    SignaturesInvalidated,

    /// <summary>
    /// A stamp operation (<see cref="T:Chuvadi.Pdf.Operations.PageStamper"/>) drew
    /// a stamp whose <em>source</em> document carried a digital signature. The
    /// source is only read — its page is imported as a form XObject and its bytes
    /// are never rewritten — so the source file's own signature is untouched, but
    /// the signed appearance is not carried into the stamped output as a valid
    /// signature. The target document is still guarded for invalidation in the
    /// ordinary way (<see cref="SignaturesInvalidated"/>); this warning concerns
    /// the read-only source only, and the operation proceeds (3.37.0, D-632, N-1).
    /// </summary>
    StampSourceSignatureNotCarried,

    /// <summary>
    /// A page's text holds a character that the output format cannot carry (U+FFFE
    /// or U+FFFF in SVG: XML allows neither, and a browser refuses the whole file).
    /// The character is left out of the output's text and its glyph is still drawn,
    /// if the font or the one that stands in for it has the glyph; the reason says
    /// where (3.38.0, D-1074, D-1086). Text extraction keeps it.
    /// </summary>
    CharacterLeftOut,

    /// <summary>
    /// The file does not state the widths of some text, so where it is drawn depends
    /// on the viewer, and redaction could not match its characters with a rectangle:
    /// each text run the rectangle may touch was removed whole. The subject names the
    /// fonts, the reason gives the number of runs (3.38.0, D-1114).
    /// </summary>
    TextPositionUncertain,
}
