// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §8 (Graphics), §9 (Text), §9.4.3 (Text-showing operators)
// PHASE: Phase 2.1 — display-list intermediate
//        v2.1.2 — text-run word boundary correctness

using System;
using System.Collections.Generic;
using Chuvadi.Pdf.Annotations;
using Chuvadi.Pdf.Content;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Fonts;
using Chuvadi.Pdf.Primitives;
using Chuvadi.Pdf.Rendering.Walking;

namespace Chuvadi.Pdf.Rendering.DisplayList;

/// <summary>
/// Builds a <see cref="PageDisplayList"/> by walking a page's content stream
/// and translating each PDF operator to a <see cref="RenderOp"/>.
/// </summary>
public static class DisplayListBuilder
{
    // ── 3.36.0 binary-compatibility overloads (D-535, P-1) ──────────────
    /// <summary>Binary-compatibility overload for 3.36.0 callers; forwards to the 3.37.0 signature with its defaults (D-535, P-1).</summary>
    public static PageDisplayList Build(PdfDocument document, int pageIndex, OptionalContentVisibility optionalContent, AnnotationMode annotations, bool flattenTransforms) => Build(document, pageIndex, optionalContent, annotations, flattenTransforms, false, false);

    /// <summary>
    /// Builds a display list for the given page.
    /// </summary>
    /// <param name="document">The source document.</param>
    /// <param name="pageIndex">Zero-based page index.</param>
    /// <param name="flattenTransforms">
    /// When true, the returned list contains no <see cref="TransformOp"/>s: the
    /// current transformation matrix is already baked into every op's geometry
    /// (and exposed per-op, e.g. <see cref="PathOp.Ctm"/>), so a consumer
    /// walking the raw op list never has to track a transform stack. Renderers
    /// that interpret <see cref="TransformOp"/> should leave this false (the
    /// default), which preserves the full op stream.
    /// </param>
    public static PageDisplayList Build(
        PdfDocument document, int pageIndex, bool flattenTransforms = false)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (pageIndex < 0 || pageIndex >= document.PageCount)
        {
            throw new ArgumentOutOfRangeException(nameof(pageIndex));
        }
        PdfPage page = document.Pages[pageIndex];
        return new Builder(document, page.OptionalContent).BuildPage(page, flattenTransforms);
    }

    /// <summary>
    /// Builds the display list for one page with an explicit layer
    /// visibility: content in hidden optional-content groups is left out
    /// (pass <see cref="OptionalContentVisibility.AllVisible"/> to keep
    /// everything, as redaction verification does).
    /// </summary>
    /// <param name="document">The document.</param>
    /// <param name="pageIndex">Zero-based page index.</param>
    /// <param name="optionalContent">Which layers are visible.</param>
    /// <param name="flattenTransforms">As for <see cref="Build(PdfDocument, int, bool)"/>.</param>
    /// <returns>The page's display list.</returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when the page index is out of range.</exception>
    public static PageDisplayList Build(
        PdfDocument document, int pageIndex, OptionalContentVisibility optionalContent,
        bool flattenTransforms = false)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(optionalContent);
        if (pageIndex < 0 || pageIndex >= document.PageCount)
        {
            throw new ArgumentOutOfRangeException(nameof(pageIndex));
        }
        PdfPage page = document.Pages[pageIndex];
        return new Builder(document, optionalContent).BuildPage(page, flattenTransforms);
    }

    /// <summary>
    /// Builds the display list for one page with an <see cref="AnnotationMode"/>
    /// (3.31): <see cref="AnnotationMode.Print"/> for printing (the Print flag
    /// decides), <see cref="AnnotationMode.FormFieldsOnly"/>, or
    /// <see cref="AnnotationMode.None"/>. The other overloads use
    /// <see cref="AnnotationMode.View"/>.
    /// </summary>
    /// <param name="document">The document.</param>
    /// <param name="pageIndex">Zero-based page index.</param>
    /// <param name="optionalContent">Which layers are visible.</param>
    /// <param name="annotations">Which annotations are drawn.</param>
    /// <param name="flattenTransforms">As for <see cref="Build(PdfDocument, int, bool)"/>.</param>
    /// <param name="warnOnGraphicsStateDepth">
    /// When <see langword="true"/> (set by the SVG render path), over-deep
    /// graphics-state nesting is warned through the document's receiver and
    /// drawing continues; when <see langword="false"/> (the default, used by the
    /// text/search reading path and redaction) it throws
    /// <see cref="PdfLimitExceededException"/> (3.37.0, D-421 / D-436 B).
    /// </param>
    /// <param name="viewerStyleStreamJoin">
    /// When <see langword="true"/>, the page's content streams are joined without
    /// the §7.8.2 whitespace separator (matching Poppler for a string split across
    /// streams); default <see langword="false"/> is spec-correct (3.37.0, backlog #73).
    /// </param>
    /// <returns>The page's display list.</returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when the page index is out of range.</exception>
    public static PageDisplayList Build(
        PdfDocument document, int pageIndex, OptionalContentVisibility optionalContent,
        AnnotationMode annotations, bool flattenTransforms = false, bool warnOnGraphicsStateDepth = false,
        bool viewerStyleStreamJoin = false)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(optionalContent);
        if (pageIndex < 0 || pageIndex >= document.PageCount)
        {
            throw new ArgumentOutOfRangeException(nameof(pageIndex));
        }

        PdfPage page = document.Pages[pageIndex];
        return new Builder(document, optionalContent, annotations, warnOnGraphicsStateDepth, viewerStyleStreamJoin).BuildPage(page, flattenTransforms);
    }

    /// <summary>
    /// Builds the display list for one page with the document's default layer
    /// visibility and an <see cref="AnnotationMode"/> (3.31).
    /// </summary>
    /// <param name="document">The document.</param>
    /// <param name="pageIndex">Zero-based page index.</param>
    /// <param name="annotations">Which annotations are drawn.</param>
    /// <param name="flattenTransforms">As for <see cref="Build(PdfDocument, int, bool)"/>.</param>
    /// <returns>The page's display list.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="document"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when the page index is out of range.</exception>
    public static PageDisplayList Build(
        PdfDocument document, int pageIndex, AnnotationMode annotations, bool flattenTransforms = false)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (pageIndex < 0 || pageIndex >= document.PageCount)
        {
            throw new ArgumentOutOfRangeException(nameof(pageIndex));
        }

        PdfPage page = document.Pages[pageIndex];
        // 3.34.0 (#43): printing uses the layers' print state.
        OptionalContentVisibility visibility = annotations == AnnotationMode.Print ? page.OptionalContent.ForPrinting() : page.OptionalContent;
        return new Builder(document, visibility, annotations).BuildPage(page, flattenTransforms);
    }

    // The page's list for search: as PdfPageExtensions.GetTextRuns builds it,
    // with each text op carrying the /ActualText it is shown inside, and no spaces
    // added for gaps.
    internal static PageDisplayList BuildForSearch(PdfDocument document, int pageIndex)
    {
        PdfPage page = document.Pages[pageIndex];
        Builder builder = new Builder(document, page.OptionalContent, AnnotationMode.View, warnOnGraphicsStateDepth: true)
        {
            ForSearch = true,
        };
        return builder.BuildPage(page, flattenTransforms: false);
    }

    private sealed class Builder : IContentOperatorSink
    {
        // The list is for search: its text ops carry their /ActualText, and no
        // spaces are added between them.
        internal bool ForSearch { get; init; }

        // One entry per open marked-content sequence, holding the /ActualText
        // that starts there (null for any other). The outermost one is in
        // effect, as in text extraction (§14.9.4).
        private Stack<ActualTextSpan?> _actualTexts = new Stack<ActualTextSpan?>();
        private ActualTextSpan? _currentActualText;

        private readonly PdfDocument _doc;

        // 3.37.0 (#61 cp3): the document's CMYK output-intent colour space, so a
        // DeviceCMYK fill/stroke converts through the profile (SVG parity with the
        // raster path, cp49) instead of the naive math. Resolved lazily — a fast
        // null when the document declares no CMYK output intent (the common case),
        // so there is no ICC parse where there is no profile. ICCBased /N 4 fills
        // already convert through their own profile via the scn path.
        private ResolvedColorSpace? _cmykOutputIntent;
        private bool _cmykOutputIntentResolved;

        private ResolvedColorSpace? CmykOutputIntent
        {
            get
            {
                if (!_cmykOutputIntentResolved)
                {
                    _cmykOutputIntent = Chuvadi.Pdf.Content.OutputIntentCmyk.Resolve(_doc.CmykOutputIntentProfile, _doc.Objects);
                    _cmykOutputIntentResolved = true;
                }

                return _cmykOutputIntent;
            }
        }

        private PdfColor CmykToPdfColor(double c, double m, double y, double k)
        {
            ResolvedColorSpace? outputIntent = CmykOutputIntent;
            if (outputIntent is not null)
            {
                double[] rgb = outputIntent.ToRgb(new double[] { c, m, y, k });
                if (rgb.Length >= 3)
                {
                    return PdfColor.Rgb(rgb[0], rgb[1], rgb[2]);
                }
            }

            return PdfColor.Cmyk(c, m, y, k);
        }
        private readonly BuilderStateStack _stack = new();
        private readonly List<RenderOp> _ops = new();
        private readonly Dictionary<string, FontWidths> _widthsByKey = new();
        private readonly Dictionary<string, bool> _compositeByKey = new();
        // v2.1.2: collected for downstream renderers that embed font programs
        // (e.g. SvgRenderer emits CSS @font-face data URLs from these). Keys
        // match the resource-name used in TextOp.FontKey.
        private readonly Dictionary<string, PdfDictionary> _fontDictsByKey = new();

        // 3.31: one DisplayListFont per font dictionary (by identity).
        private readonly Dictionary<PdfDictionary, DisplayListFont> _fontObjects = new(ReferenceEqualityComparer.Instance);

        // Follow-up item 2 (docs/v2.1.8-filter-array-and-followups.md):
        // resolved PdfFont cache, keyed by the resource-name used in
        // TextOp.FontKey. DecodeText is invoked per character code via
        // DecodeSingleCode; previously each call rebuilt the PdfFont — and
        // therefore re-parsed the ToUnicode CMap — for every glyph. Building
        // the PdfFont once per key and reusing it removes that per-character
        // re-parse. The resolution and diagnostic chain in DecodeText is
        // unchanged; only the PdfFont.FromDictionary build is memoised.
        private readonly Dictionary<string, PdfFont> _pdfFontByKey = new();

        // Resolved presentation style per font resource key (computed once in SetFont).
        private readonly Dictionary<string, FontStyle> _styleByKey = new();

        // v2.1.8: graceful-degradation events accumulated during build,
        // surfaced on PageDisplayList.Diagnostics. Deduplicated by
        // (kind, message) so a single condition that fires per-character
        // (e.g. font resolution failure on every glyph of a 31-char string)
        // emits one diagnostic, not 31.
        private readonly List<RenderingDiagnostic> _diagnostics = new();
        private readonly HashSet<(DiagnosticKind, string)> _diagnosticKeys = new();

        private PdfDictionary? _resources;

        // True while an inline image (BI ... EI) is being emitted.
        private bool _drawingInlineImage;
        private int _formDepth;

        // Default coordinate space of the content stream currently being walked
        // (identity for the page; the form space at Do for a form XObject).
        // Pattern /Matrix maps pattern space into this space (§8.7.2).
        private AffineMatrix _patternBaseCtm = AffineMatrix.Identity;

        // Tiling-pattern cells nest (a cell may paint with a pattern); the
        // depth guard stops self-referencing patterns recursing without bound.
        private int _patternDepth;
        private const int MaxPatternDepth = 8;
        private const int MaxTilingTiles = 4096;
        private readonly Dictionary<(PdfStream Cell, PdfColor? Color), PageDisplayList> _tilingCellCache = new();
        // Form XObjects are entered up to this nesting depth. Aligned with the
        // redactor's own form-collection depth (D-492 C-3) so the pattern
        // locator and RedactionVerifier — which read this display list — see as
        // deep as the redactor rewrites; forms deeper than this are blanked by
        // the redactor (C-2), so nothing below it survives unredacted. Real
        // documents do not nest form XObjects anywhere near this deep.
        private const int MaxFormDepth = 32;

        // A soft mask's group (ReadSoftMask/BuildSoftMaskGroup) and a Type 3
        // glyph's procedure (GetOrBuildType3GlyphList) each build a sub-list;
        // a mask whose group sets a soft mask, or a glyph that draws itself,
        // would recurse without bound (c08, c09). The depth is carried into the
        // sub-builder, which guards and stops.
        private int _softMaskDepth;
        private const int MaxSoftMaskDepth = 8;
        private int _type3Depth;
        private const int MaxType3Depth = 8;

        // Type 3 font state: parsed fonts per resource key, cached glyph
        // sub-display-lists, and a d1 colour-suppression flag.
        private readonly Dictionary<string, Type3Font?> _type3FontCache = new();
        private readonly Dictionary<(string Font, int Code, PdfColor Fill), PageDisplayList> _type3GlyphCache = new();
        private bool _suppressColorOps;

        // ── Optional-content (layer) membership ──────────────────────────────
        //
        // Marked-content nesting stack: one entry per BMC/BDC, holding the
        // resolved OCG layer name for an /OC sequence, or null for any other
        // marked-content tag. This is independent of the q/Q graphics-state
        // stack (PDF 32000-1:2008 §8.10.1) — marked content nests on its own.
        // _currentLayers is the cached outer-first snapshot of the non-null
        // entries, stamped onto every emitted op by Add.
        private readonly List<string?> _markedContentStack = new();
        private IReadOnlyList<string> _currentLayers = Array.Empty<string>();

        // 3.21: layer visibility. _hiddenStack parallels _markedContentStack
        // (true where that BDC /OC sequence is hidden); _hiddenDepth counts the
        // hidden entries, so painting ops are dropped while it is non-zero.
        // Graphics-state, clip and scope ops are kept so state stays exact.
        private readonly OptionalContentVisibility _visibility;

        // 3.27: fallbacks are reported, once per subject for one page build,
        // shared with sub-builders (forms, patterns, Type 3 glyphs).
        private HashSet<string> _warned = new HashSet<string>(StringComparer.Ordinal);
        private int? _pageNumber;

        // 3.34.0 (#52a): content cut short by syntax damage.
        public void ContentDamaged(string reason)
        {
            if (_doc.Objects.OnWarning is Action<PdfWarning> warn && _warned.Add("content damaged"))
            {
                warn(new PdfWarning(PdfWarningKind.StreamDamaged, _pageNumber, "content", reason + " What came before is drawn; the rest is left out."));
            }
        }

        /// <inheritdoc />
        public bool WarnOnGraphicsStateDepth => _warnOnGraphicsStateDepth;

        /// <inheritdoc />
        public void GraphicsStateDepthExceeded(int depth)
        {
            if (_doc.Objects.OnWarning is Action<PdfWarning> warn && _warned.Add("graphics-state depth"))
            {
                warn(new PdfWarning(PdfWarningKind.GraphicsStateDepthExceeded, _pageNumber, "content", "The graphics-state nesting (q without a matching Q) exceeds the limit; the page is drawn anyway, with deeper nesting kept."));
            }
        }
        private readonly List<bool> _hiddenStack = new();
        private int _hiddenDepth;

        // ── v2.1.2: gap-tracking for word-boundary space insertion ───────────
        //
        // After each text emit on the same line, we record the text-matrix
        // X position that EmitText left things at (post-advance) and whether
        // the run ended with a space character. Before the next emit, we
        // compare the recorded X position to the current text-matrix X
        // position. A gap larger than a fraction of the space-width tells
        // us the PDF intends a word break, and we insert a synthetic space
        // glyph at the start of the next run so the extracted text contains
        // the space character.
        //
        // Guards:
        //   - skip if no previous run on this line
        //   - skip if the previous run ENDED with a space — otherwise we'd
        //     produce double spaces (the "Current  Job" symptom)
        //   - skip if the next run STARTS with a space — same reason
        //
        // The line break operators (Td, TD, Tm, T*, ', ") and BT reset
        // this tracking so we never insert a space across a line boundary.
        private bool _hasPrevRunOnLine;
        private double _prevRunEndX;   // post-emit text-matrix E (X translation)
        private double _prevRunEndY;   // post-emit text-matrix F — sanity check
        private bool _prevRunEndedWithSpace;
        // Gap threshold: a gap exceeding 30% of a space-width is treated as a
        // word boundary. PDFBox uses similar values, determined by trial and
        // error against real PDFs. PDF.js uses 0.1–0.25 depending on context.
        // 0.3 is conservative — we insert fewer spurious spaces and miss a
        // few legitimate breaks. Better than the opposite.
        private const double GapToleranceFraction = 0.3;

        internal Builder(PdfDocument doc, OptionalContentVisibility visibility, AnnotationMode annotations = AnnotationMode.View, bool warnOnGraphicsStateDepth = false, bool viewerStyleStreamJoin = false)
        {
            _doc = doc;
            _visibility = visibility;
            _annotationMode = annotations;
            _warnOnGraphicsStateDepth = warnOnGraphicsStateDepth;
            _viewerStyleStreamJoin = viewerStyleStreamJoin;
        }

        // 3.37.0 (backlog #73): join the page's content streams viewer-style
        // (no §7.8.2 whitespace separator) when the render opted in.
        private readonly bool _viewerStyleStreamJoin;

        // 3.37.0 (D-421 / D-436 B): true only when this list is being built for a
        // render (SVG); the text/search reading path and redaction leave it false
        // so the graphics-state-depth limit still throws.
        private readonly bool _warnOnGraphicsStateDepth;

        // 3.31 (D-146): which annotations are drawn, and the one being drawn
        // now (stamped on every op it produces).
        private readonly AnnotationMode _annotationMode;
        private AnnotationSource? _currentAnnotation;
        // 3.31 (D-173): the transparency groups started so far, the ids of
        // those open now (outermost first) and the array stamped on ops.
        private readonly List<TransparencyGroup> _groups = new List<TransparencyGroup>();
        private readonly List<int> _openGroups = new List<int>();
        private int[] _currentGroupIds = Array.Empty<int>();

        internal PageDisplayList BuildPage(PdfPage page, bool flattenTransforms)
        {
            _pageNumber = page.PageNumber;
            _resources = page.Resources;
            if (_annotationMode != AnnotationMode.FormFieldsOnly)
            {
                byte[] content = ContentStreamLoader.Load(page.Contents, _doc.Objects, page.PageNumber, _viewerStyleStreamJoin);
                ContentStreamWalker.Walk(content, this);
            }

            if (_annotationMode != AnnotationMode.None)
            {
                EmitAnnotationAppearances(page);
            }
            int rotation = 0;
            if (page.Dictionary.TryGetValue(PdfName.Intern("Rotate"), out PdfPrimitive? rv)
                && rv is PdfInteger ri) { rotation = ri.Value; }
            IReadOnlyList<OptionalContentGroup> layers = OptionalContentReader.GetGroups(_doc);
            IReadOnlyList<RenderOp> ops = flattenTransforms ? WithoutTransformOps(_ops) : _ops;
            IReadOnlyList<TransparencyGroup> groups = FinishGroups(ops);
            PdfRectangle media = page.MediaBox;
            // 3.34.0 (D-334): the one shared rule for the shown box.
            PdfRectangle crop = page.GetDisplayBox(PdfDisplayBox.CropBox);
            return new PageDisplayList(
                ops, page.Width, page.Height, rotation, _fontDictsByKey, _diagnostics, layers)
            {
                MediaBox = media,
                CropBox = crop,
                BleedBox = Intersect(page.BleedBox, crop),
                TrimBox = Intersect(page.TrimBox, crop),
                ArtBox = Intersect(page.ArtBox, crop),
                Fonts = new List<DisplayListFont>(_fontObjects.Values),
                TransparencyGroups = groups,
            };
        }

        // 3.31 (D-173): the group table for the final op list. A group that
        // paints nothing (only q/Q, clips or nested empty groups) is left out
        // and its id removed from its ops; the rest are numbered 1, 2, 3 … in
        // start order, and each gets its run. Every op inside a group is
        // emitted while the group's form is being walked, so each run is
        // unbroken and nested inside its parent's.
        private List<TransparencyGroup> FinishGroups(IReadOnlyList<RenderOp> ops)
        {
            List<TransparencyGroup> table = new List<TransparencyGroup>();
            if (_groups.Count == 0)
            {
                return table;
            }

            bool[] paints = new bool[_groups.Count + 1];
            foreach (RenderOp op in ops)
            {
                if (IsPaintingOp(op))
                {
                    foreach (int id in op.GroupIds)
                    {
                        paints[id] = true;
                    }
                }
            }

            int[] newId = new int[_groups.Count + 1];
            int next = 1;
            for (int id = 1; id <= _groups.Count; id++)
            {
                newId[id] = paints[id] ? next++ : 0;
            }

            Dictionary<int[], int[]> renumbered = new Dictionary<int[], int[]>(ReferenceEqualityComparer.Instance);
            foreach (RenderOp op in _ops)
            {
                if (op.GroupIds is not int[] { Length: > 0 } old)
                {
                    continue;
                }

                if (!renumbered.TryGetValue(old, out int[]? mapped))
                {
                    mapped = Array.FindAll(Array.ConvertAll(old, id => newId[id]), id => id > 0);
                    renumbered[old] = mapped;
                }

                op.GroupIds = mapped;
                if (mapped.Length == 0)
                {
                    op.GroupTransparency = null;
                }
            }

            int[] first = new int[next];
            int[] count = new int[next];
            Array.Fill(first, -1);
            for (int i = 0; i < ops.Count; i++)
            {
                foreach (int id in ops[i].GroupIds)
                {
                    if (first[id] < 0)
                    {
                        first[id] = i;
                    }

                    count[id]++;
                }
            }

            foreach (TransparencyGroup g in _groups)
            {
                if (newId[g.Id] == 0)
                {
                    continue;
                }

                int? parent = g.ParentId;
                while (parent is int p && newId[p] == 0)
                {
                    parent = _groups[p - 1].ParentId;
                }

                int id = newId[g.Id];
                table.Add(g with
                {
                    Id = id,
                    ParentId = parent is int kept ? newId[kept] : null,
                    FirstOpIndex = first[id],
                    OpCount = count[id],
                });
            }

            return table;
        }

        // Draws the page's annotation normal appearances (/AP /N) after the
        // page content, the way an interactive viewer paints them. Each
        // appearance is a form XObject placed onto the annotation /Rect by the
        // §12.5.5 algorithm; the form's own /Matrix and /Resources are applied
        // by the shared form-XObject path. Hybrid XFA/AcroForm documents carry
        // their field values in widget appearance streams, so this is also what
        // makes such values visible in SVG output and searchable text.
        // PDF 32000-1:2008 §12.5.5 — Appearance streams.
        private void EmitAnnotationAppearances(PdfPage page)
        {
            IReadOnlyList<AnnotationAppearance> appearances =
                PageAnnotationAppearances.Collect(page, _doc.Objects, _annotationMode, GeneratedAppearances.Instance);

            for (int i = 0; i < appearances.Count; i++)
            {
                AnnotationAppearance ap = appearances[i];
                if (IsHiddenByEntry(ap.Annotation))
                {
                    continue;
                }

                _currentAnnotation = DescribeAnnotation(ap);
                SaveState();
                ConcatMatrix(ap.ScaleX, 0, 0, ap.ScaleY, ap.OffsetX, ap.OffsetY);
                EmitFormXObject(ap.Appearance);
                RestoreState();
                _currentAnnotation = null;
            }
        }

        // Page boxes are clipped to the box that contains them (§14.11.2).
        private static PdfRectangle Intersect(PdfRectangle box, PdfRectangle outer)
        {
            double x1 = Math.Max(Math.Min(box.X1, box.X2), Math.Min(outer.X1, outer.X2));
            double y1 = Math.Max(Math.Min(box.Y1, box.Y2), Math.Min(outer.Y1, outer.Y2));
            double x2 = Math.Min(Math.Max(box.X1, box.X2), Math.Max(outer.X1, outer.X2));
            double y2 = Math.Min(Math.Max(box.Y1, box.Y2), Math.Max(outer.Y1, outer.Y2));
            return x2 > x1 && y2 > y1 ? new PdfRectangle(x1, y1, x2, y2) : outer;
        }

        private AnnotationSource DescribeAnnotation(AnnotationAppearance ap)
        {
            PdfDictionary a = ap.Annotation;
            string subtype = _doc.Objects.ResolveAs<PdfName>(a.TryGetValue(PdfName.Subtype, out PdfPrimitive? st) ? st ?? PdfNull.Value : PdfNull.Value)?.Value ?? string.Empty;
            int flags = a.GetInteger(PdfName.Intern("F"), 0);
            string? fieldName = null;
            if (subtype == "Widget")
            {
                List<string> parts = new List<string>();
                PdfDictionary? d = a;
                for (int depth = 0; d is not null && depth < 32; depth++)
                {
                    if (d.TryGetValue(PdfName.Intern("T"), out PdfPrimitive? t) && _doc.Objects.Resolve(t ?? PdfNull.Value) is PdfString s)
                    {
                        parts.Insert(0, s.ToTextString());
                    }

                    d = d.TryGetValue(PdfName.Intern("Parent"), out PdfPrimitive? p) ? _doc.Objects.ResolveAs<PdfDictionary>(p ?? PdfNull.Value) : null;
                }

                fieldName = parts.Count > 0 ? string.Join(".", parts) : null;
            }

            return new AnnotationSource(a, subtype, flags, fieldName, ap.IsGenerated);
        }

        // Returns a copy of the op list with every TransformOp removed. Safe
        // because the CTM is already baked into each op's geometry and exposed
        // per-op (e.g. PathOp.Ctm), so no transform-stack tracking is needed.
        private static List<RenderOp> WithoutTransformOps(List<RenderOp> ops)
        {
            List<RenderOp> filtered = new List<RenderOp>(ops.Count);
            foreach (RenderOp op in ops)
            {
                if (op is not TransformOp)
                {
                    filtered.Add(op);
                }
            }
            return filtered;
        }

        // Appends an emitted op, stamping the optional-content layers currently
        // in scope. All op emission funnels through here so layer membership is
        // applied in exactly one place. PDF 32000-1:2008 §8.11.3.2.
        private void Add(RenderOp op)
        {
            if (_hiddenDepth > 0 && IsPaintingOp(op))
            {
                return;
            }

            op.Layers = _currentLayers;
            op.Clips = _stack.Current.Clips;
            op.Annotation = _currentAnnotation;
            op.GroupIds = _currentGroupIds;
            if (_currentGroupIds.Length > 0)
            {
                BuilderState g = _stack.Current;
                op.GroupTransparency = new OpTransparency(g.LocalFillAlpha, g.LocalStrokeAlpha, g.LocalBlendMode, g.LocalSoftMask);
            }

            _ops.Add(op);
        }

        // ── IContentOperatorSink — marked content / optional content ──────────

        /// <inheritdoc />
        public void BeginMarkedContent(string tag, string? propertyName, string? inlineActualText)
        {
            BeginMarkedContent(tag, propertyName);
            if (!ForSearch)
            {
                return;
            }

            ActualTextSpan? span = null;
            if (_currentActualText is null
                && (inlineActualText ?? NamedActualText(propertyName)) is string text)
            {
                span = new ActualTextSpan(text);
                _currentActualText = span;
            }

            _actualTexts.Push(span);
        }

        // The /ActualText of a /Properties entry, or null. A damaged entry has none.
        private string? NamedActualText(string? propertyName)
        {
            try
            {
                return propertyName is not null
                    && ResolvePropertyEntry(propertyName) is PdfPrimitive entry
                    && _doc.Objects.ResolveAs<PdfDictionary>(entry) is PdfDictionary properties
                    && properties.TryGetValue(PdfName.Intern("ActualText"), out PdfPrimitive? value)
                    && _doc.Objects.Resolve(value) is PdfString text
                    ? text.ToTextString()
                    : null;
            }
            catch (PdfException ex) when (!Chuvadi.Pdf.Primitives.PdfWorkScope.IsAbort(ex))
            {
                return null;
            }
        }

        /// <inheritdoc />
        public void BeginMarkedContent(string tag, string? propertyName)
        {
            string? layer = (tag == "OC" && propertyName is not null)
                ? ResolveOptionalContentName(propertyName)
                : null;
            _markedContentStack.Add(layer);
            bool hidden = tag == "OC" && propertyName is not null
                && !_visibility.IsVisible(ResolvePropertyEntry(propertyName));
            _hiddenStack.Add(hidden);
            if (hidden)
            {
                _hiddenDepth++;
            }

            RecomputeCurrentLayers();
        }

        /// <inheritdoc />
        public void EndMarkedContent()
        {
            if (_actualTexts.Count > 0 && _actualTexts.Pop() is ActualTextSpan ended)
            {
                ended.IsClosed = true;
                _currentActualText = null;
            }

            if (_markedContentStack.Count > 0)
            {
                _markedContentStack.RemoveAt(_markedContentStack.Count - 1);
                RecomputeCurrentLayers();
            }

            if (_hiddenStack.Count > 0)
            {
                if (_hiddenStack[^1])
                {
                    _hiddenDepth--;
                }

                _hiddenStack.RemoveAt(_hiddenStack.Count - 1);
            }
        }

        // Painting ops are what hidden optional content suppresses; scope,
        // clip, opacity and blend-mode ops carry state and are always kept.
        private static bool IsPaintingOp(RenderOp op) =>
            op is PathOp or TextOp or ImageOp or ShadingOp or Type3UseOp or TilingPatternOp;

        // The raw /Resources /Properties entry for a BDC property name (kept as
        // the reference so OCG identity is preserved), or null.
        private PdfPrimitive? ResolvePropertyEntry(string propertyName)
        {
            if (_resources is null
                || !_resources.TryGetValue(PdfName.Intern("Properties"), out PdfPrimitive? propsPrim)
                || _doc.Objects.ResolveAs<PdfDictionary>(propsPrim) is not PdfDictionary properties
                || !properties.TryGetValue(PdfName.Intern(propertyName), out PdfPrimitive? entry))
            {
                return null;
            }

            return entry;
        }

        // True when a form/image XObject or annotation carries an /OC entry
        // that is hidden (PDF 32000-1:2008 §8.11.3.3).
        private bool IsHiddenByEntry(PdfDictionary dict) =>
            dict.TryGetValue(PdfName.Intern("OC"), out PdfPrimitive? oc) && !_visibility.IsVisible(oc);

        // Rebuilds the cached outer-first snapshot of active layer names from
        // the marked-content stack (entries that are null — non-/OC marked
        // content — contribute nothing).
        private void RecomputeCurrentLayers()
        {
            List<string> active = new();
            foreach (string? name in _markedContentStack)
            {
                if (name is not null) { active.Add(name); }
            }
            _currentLayers = active.Count == 0 ? Array.Empty<string>() : active;
        }

        // Resolves a BDC /OC property name through /Resources /Properties to the
        // referenced OCG's /Name. Handles a direct OCG dictionary and an OCMD
        // that references one or more OCGs (the first named group is used).
        // Returns null when the chain cannot be resolved.
        private string? ResolveOptionalContentName(string propertyName)
        {
            if (_resources is null
                || !_resources.TryGetValue(PdfName.Intern("Properties"), out PdfPrimitive? propsPrim)
                || _doc.Objects.ResolveAs<PdfDictionary>(propsPrim) is not PdfDictionary properties
                || !properties.TryGetValue(PdfName.Intern(propertyName), out PdfPrimitive? entryPrim)
                || _doc.Objects.ResolveAs<PdfDictionary>(entryPrim) is not PdfDictionary entry)
            {
                return null;
            }

            string? direct = NameOfOcg(entry);
            if (direct is not null) { return direct; }

            // OCMD: /OCGs is a single OCG reference or an array of them.
            if (entry.TryGetValue(PdfName.Intern("OCGs"), out PdfPrimitive? ocgsPrim))
            {
                PdfPrimitive resolved = _doc.Objects.Resolve(ocgsPrim);
                if (resolved is PdfDictionary single)
                {
                    return NameOfOcg(single);
                }

                if (_doc.Objects.ResolveAs<PdfArray>(ocgsPrim) is PdfArray array)
                {
                    for (int i = 0; i < array.Count; i++)
                    {
                        if (_doc.Objects.ResolveAs<PdfDictionary>(array[i]) is PdfDictionary member)
                        {
                            string? memberName = NameOfOcg(member);
                            if (memberName is not null) { return memberName; }
                        }
                    }
                }
            }

            return null;
        }

        // Reads an OCG dictionary's /Name (a direct PDF string), decoded the
        // same way OptionalContentReader does. Returns null when absent.
        private static string? NameOfOcg(PdfDictionary ocg)
        {
            if (ocg.TryGetValue(PdfName.Intern("Name"), out PdfPrimitive? namePrim)
                && namePrim is PdfString nameStr)
            {
                return System.Text.Encoding.Latin1.GetString(nameStr.Bytes);
            }
            return null;
        }

        // ── IContentOperatorSink — graphics state ─────────────────────────

        /// <inheritdoc />
        public void SaveState()
        {
            BuilderState s = _stack.Current;
            _stack.Push();
            Add(new TransformOp { Push = true, Ctm = s.Ctm });
        }

        /// <inheritdoc />
        public void RestoreState()
        {
            _stack.Pop();
            Add(new TransformOp { Push = false, Ctm = _stack.Current.Ctm });
        }

        /// <inheritdoc />
        public void ConcatMatrix(double a, double b, double c, double d, double e, double f)
        {
            BuilderState s = _stack.Current;
            AffineMatrix m = new(a, b, c, d, e, f);
            s.Ctm = m.Multiply(s.Ctm);
        }

        /// <inheritdoc />
        public void SetLineWidth(double width)
        {
            _stack.Current.LineWidth = width;
        }

        /// <inheritdoc />
        public void SetLineCap(int cap)
        {
            _stack.Current.LineCap = (LineCap)cap;
        }

        /// <inheritdoc />
        public void SetLineJoin(int join)
        {
            _stack.Current.LineJoin = (LineJoin)join;
        }

        /// <inheritdoc />
        public void SetMiterLimit(double limit)
        {
            _stack.Current.MiterLimit = limit;
        }

        /// <inheritdoc />
        /// <remarks>
        /// Consolidation note: the pre-2.8 parser kept only the first dash
        /// length and treated later array entries as the phase, so
        /// multi-element dash patterns rendered wrong on this path. The
        /// shared walker parses the full array.
        /// </remarks>
        public void SetDashPattern(double[] dashes, double phase)
        {
            BuilderState s = _stack.Current;
            s.DashArray = dashes.Length > 0 ? dashes : null;
            s.DashPhase = phase;
        }

        // ── IContentOperatorSink — colour ────────────────────────────────

        /// <inheritdoc />
        public void SetFillGray(double gray)
        {
            if (_suppressColorOps) { return; }
            _stack.Current.FillColor = PdfColor.Gray(gray);
            _stack.Current.FillColorSpace = null;
            _stack.Current.FillShadingPattern = null;
            _stack.Current.FillTilingPattern = null;
        }

        /// <inheritdoc />
        public void SetStrokeGray(double gray)
        {
            if (_suppressColorOps) { return; }
            _stack.Current.StrokeColor = PdfColor.Gray(gray);
            _stack.Current.StrokeColorSpace = null;
            _stack.Current.StrokeShadingPattern = null;
            _stack.Current.StrokeTilingPattern = null;
        }

        /// <inheritdoc />
        public void SetFillRgb(double r, double g, double b)
        {
            if (_suppressColorOps) { return; }
            _stack.Current.FillColor = PdfColor.Rgb(r, g, b);
            _stack.Current.FillColorSpace = null;
            _stack.Current.FillShadingPattern = null;
            _stack.Current.FillTilingPattern = null;
        }

        /// <inheritdoc />
        public void SetStrokeRgb(double r, double g, double b)
        {
            if (_suppressColorOps) { return; }
            _stack.Current.StrokeColor = PdfColor.Rgb(r, g, b);
            _stack.Current.StrokeColorSpace = null;
            _stack.Current.StrokeShadingPattern = null;
            _stack.Current.StrokeTilingPattern = null;
        }

        /// <inheritdoc />
        public void SetFillCmyk(double c, double m, double y, double k)
        {
            if (_suppressColorOps) { return; }
            _stack.Current.FillColor = CmykToPdfColor(c, m, y, k);
            _stack.Current.FillColorSpace = null;
            _stack.Current.FillShadingPattern = null;
            _stack.Current.FillTilingPattern = null;
        }

        /// <inheritdoc />
        public void SetStrokeCmyk(double c, double m, double y, double k)
        {
            if (_suppressColorOps) { return; }
            _stack.Current.StrokeColor = CmykToPdfColor(c, m, y, k);
            _stack.Current.StrokeColorSpace = null;
            _stack.Current.StrokeShadingPattern = null;
            _stack.Current.StrokeTilingPattern = null;
        }

        /// <inheritdoc />
        public void SetColorSpace(string name, bool stroke)
        {
            if (_suppressColorOps) { return; }
            // cs / CS selects the active colour space. Device families resolve by
            // name; other names key into /Resources /ColorSpace (Separation,
            // DeviceN, Indexed, ICCBased, Lab, Cal*). A resolved space is kept so
            // sc / scn can convert through it; an unresolved or Pattern space
            // leaves the previous colour in place.
            ResolvedColorSpace? space = ResolveColorSpace(name);

            if (stroke)
            {
                _stack.Current.StrokeColorSpace = space;
                _stack.Current.StrokeShadingPattern = null;
                _stack.Current.StrokeTilingPattern = null;
            }
            else
            {
                _stack.Current.FillColorSpace = space;
                _stack.Current.FillShadingPattern = null;
                _stack.Current.FillTilingPattern = null;
            }
        }

        /// <inheritdoc />
        public void SetColorN(double[] components, bool hasName, bool stroke)
        {
            if (_suppressColorOps) { return; }
            // sc / scn / SC / SCN sets colour in the current space. A trailing
            // name (pattern) has no directly representable colour, so the current
            // colour is left unchanged.
            if (hasName)
            {
                return;
            }

            ResolvedColorSpace? space = stroke
                ? _stack.Current.StrokeColorSpace
                : _stack.Current.FillColorSpace;

            PdfColor color;
            if (space is not null && !space.IsPattern)
            {
                if (space.Kind == ResolvedColorSpace.Family.DeviceCmyk && components.Length >= 4)
                {
                    // #61 cp3: DeviceCMYK converts through the output intent when the
                    // document declares one (parity with the raster path), else naive.
                    color = CmykToPdfColor(components[0], components[1], components[2], components[3]);
                }
                else
                {
                    // Convert through the resolved space (Separation/DeviceN tint
                    // transforms, Indexed lookup, ICCBased alternate, Lab, Cal*).
                    double[] rgb = space.ToRgb(components);
                    color = PdfColor.Rgb(rgb[0], rgb[1], rgb[2]);
                }
            }
            else
            {
                // No explicit space: fall back to the operand count.
                switch (components.Length)
                {
                    case 1:
                        color = PdfColor.Gray(components[0]);
                        break;
                    case 3:
                        color = PdfColor.Rgb(components[0], components[1], components[2]);
                        break;
                    case 4:
                        color = CmykToPdfColor(
                            components[0], components[1], components[2], components[3]);
                        break;
                    default:
                        return;
                }
            }

            if (stroke)
            {
                _stack.Current.StrokeColor = color;
                _stack.Current.StrokeShadingPattern = null;
                _stack.Current.StrokeTilingPattern = null;
            }
            else
            {
                _stack.Current.FillColor = color;
                _stack.Current.FillShadingPattern = null;
                _stack.Current.FillTilingPattern = null;
            }
        }

        /// <inheritdoc />
        public void SetPatternColor(string name, double[] components, bool stroke)
        {
            if (_suppressColorOps) { return; }

            // The flat colour is left unchanged (it stays the fallback for
            // anything a pattern cannot paint). The pattern is recorded for
            // the fill or the stroke: a fill paints it clipped to the path,
            // a stroke through the path's stroke outline.
            SetColorN(components, hasName: true, stroke);
            BuilderState current = _stack.Current;
            if (stroke)
            {
                current.StrokeShadingPattern = null;
                current.StrokePatternMatrix = AffineMatrix.Identity;
                current.StrokeTilingPattern = null;
                current.StrokeTilingMatrix = AffineMatrix.Identity;
                current.StrokeTilingColor = null;
            }
            else
            {
                current.FillShadingPattern = null;
                current.FillPatternMatrix = AffineMatrix.Identity;
                current.FillTilingPattern = null;
                current.FillTilingMatrix = AffineMatrix.Identity;
                current.FillTilingColor = null;
            }

            if (_resources is null
                || !_resources.TryGetValue(PdfName.Intern("Pattern"), out PdfPrimitive? pv))
            {
                return;
            }

            PdfDictionary? patterns = _doc.Objects.ResolveAs<PdfDictionary>(pv);
            if (patterns is null
                || !patterns.TryGetValue(PdfName.Intern(name), out PdfPrimitive? entry))
            {
                return;
            }

            PdfPrimitive resolved = _doc.Objects.Resolve(entry);
            PdfDictionary? dict = resolved as PdfDictionary ?? (resolved as PdfStream)?.Dictionary;
            if (dict is null)
            {
                return;
            }

            // Pattern space maps into the default space of the content stream
            // that uses it (the page, or the form at its Do).
            AffineMatrix matrix = AffineMatrix.Identity;
            if (dict.TryGetValue(PdfName.Intern("Matrix"), out PdfPrimitive? mPrim)
                && _doc.Objects.Resolve(mPrim) is PdfArray arr
                && arr.Count >= 6)
            {
                matrix = new AffineMatrix(
                    NumOf(arr[0]), NumOf(arr[1]), NumOf(arr[2]),
                    NumOf(arr[3]), NumOf(arr[4]), NumOf(arr[5]));
            }

            matrix = matrix.Multiply(_patternBaseCtm);
            int patternType = IntOf(dict, "PatternType", 0);

            if (patternType == 1 && resolved is PdfStream cell)
            {
                PdfColor? underlying = components.Length switch
                {
                    1 => PdfColor.Gray(components[0]),
                    3 => PdfColor.Rgb(components[0], components[1], components[2]),
                    4 => PdfColor.Cmyk(components[0], components[1], components[2], components[3]),
                    _ => null,
                };
                if (stroke)
                {
                    current.StrokeTilingPattern = cell;
                    current.StrokeTilingMatrix = matrix;
                    current.StrokeTilingColor = underlying;
                }
                else
                {
                    current.FillTilingPattern = cell;
                    current.FillTilingMatrix = matrix;
                    current.FillTilingColor = underlying;
                }

                return;
            }

            if (patternType != 2
                || !dict.TryGetValue(PdfName.Intern("Shading"), out PdfPrimitive? shadingRef))
            {
                return;
            }

            if (stroke)
            {
                current.StrokeShadingPattern = shadingRef;
                current.StrokePatternMatrix = matrix;
            }
            else
            {
                current.FillShadingPattern = shadingRef;
                current.FillPatternMatrix = matrix;
            }
        }

        private double NumOf(PdfPrimitive p)
        {
            return _doc.Objects.Resolve(p) switch
            {
                PdfInteger i => i.Value,
                PdfReal r => r.Value,
                _ => 0.0,
            };
        }

        private ResolvedColorSpace? ResolveColorSpace(string name)
        {
            // Device and Pattern names resolve directly.
            ResolvedColorSpace? direct = ResolvedColorSpace.Parse(PdfName.Intern(name), _doc.Objects);
            if (direct is not null)
            {
                return direct;
            }

            // Otherwise the name keys into /Resources /ColorSpace.
            if (_resources is null
                || !_resources.TryGetValue(PdfName.Intern("ColorSpace"), out PdfPrimitive? csv)
                || csv is null)
            {
                return null;
            }

            PdfDictionary? spaces = _doc.Objects.ResolveAs<PdfDictionary>(csv);
            if (spaces is null
                || !spaces.TryGetValue(PdfName.Intern(name), out PdfPrimitive? entry)
                || entry is null)
            {
                return null;
            }

            return ResolvedColorSpace.Parse(entry, _doc.Objects);
        }

        // ── IContentOperatorSink — path construction ─────────────────────

        /// <inheritdoc />
        public void MoveTo(double x, double y)
        {
            BuilderState s = _stack.Current;
            (double mx, double my) = s.Ctm.Apply(x, y);
            s.AppendMoveTo(mx, my);
            s.AppendRawMoveTo(x, y);
        }

        /// <inheritdoc />
        public void LineTo(double x, double y)
        {
            BuilderState s = _stack.Current;
            (double lx, double ly) = s.Ctm.Apply(x, y);
            s.AppendLineTo(lx, ly);
            s.AppendRawLineTo(x, y);
        }

        /// <inheritdoc />
        public void CurveTo(double x1, double y1, double x2, double y2, double x3, double y3)
        {
            BuilderState s = _stack.Current;
            (double cx1, double cy1) = s.Ctm.Apply(x1, y1);
            (double cx2, double cy2) = s.Ctm.Apply(x2, y2);
            (double cx3, double cy3) = s.Ctm.Apply(x3, y3);
            s.AppendCubicTo(cx1, cy1, cx2, cy2, cx3, cy3);
            s.AppendRawCubicTo(x1, y1, x2, y2, x3, y3);
        }

        /// <inheritdoc />
        public void CurveToV(double x2, double y2, double x3, double y3)
        {
            BuilderState s = _stack.Current;
            (double vx2, double vy2) = s.Ctm.Apply(x2, y2);
            (double vx3, double vy3) = s.Ctm.Apply(x3, y3);
            s.AppendCubicTo(s.CurX, s.CurY, vx2, vy2, vx3, vy3);
            s.AppendRawCubicTo(s.RawCurX, s.RawCurY, x2, y2, x3, y3);
        }

        /// <inheritdoc />
        public void CurveToY(double x1, double y1, double x3, double y3)
        {
            BuilderState s = _stack.Current;
            (double yx1, double yy1) = s.Ctm.Apply(x1, y1);
            (double yx3, double yy3) = s.Ctm.Apply(x3, y3);
            s.AppendCubicTo(yx1, yy1, yx3, yy3, yx3, yy3);
            s.AppendRawCubicTo(x1, y1, x3, y3, x3, y3);
        }

        /// <inheritdoc />
        public void ClosePath()
        {
            _stack.Current.AppendClose();
            _stack.Current.AppendRawClose();
        }

        /// <inheritdoc />
        public void AppendRectangle(double x, double y, double w, double h)
        {
            BuilderState s = _stack.Current;
            (double p0x, double p0y) = s.Ctm.Apply(x, y);
            (double p1x, double p1y) = s.Ctm.Apply(x + w, y);
            (double p2x, double p2y) = s.Ctm.Apply(x + w, y + h);
            (double p3x, double p3y) = s.Ctm.Apply(x, y + h);
            s.AppendMoveTo(p0x, p0y);
            s.AppendLineTo(p1x, p1y);
            s.AppendLineTo(p2x, p2y);
            s.AppendLineTo(p3x, p3y);
            s.AppendClose();
            s.AppendRawMoveTo(x, y);
            s.AppendRawLineTo(x + w, y);
            s.AppendRawLineTo(x + w, y + h);
            s.AppendRawLineTo(x, y + h);
            s.AppendRawClose();
        }

        // ── IContentOperatorSink — path painting and clipping ────────────

        /// <inheritdoc />
        public void FillPath(bool evenOdd)
        {
            EmitPath(_stack.Current, PaintMode.Fill, evenOdd ? FillRule.EvenOdd : FillRule.NonZero);
        }

        /// <inheritdoc />
        public void StrokePath(bool closeFirst)
        {
            BuilderState s = _stack.Current;
            if (closeFirst)
            {
                s.AppendClose();
                s.AppendRawClose();
            }
            EmitPath(s, PaintMode.Stroke, FillRule.NonZero);
        }

        /// <inheritdoc />
        public void FillAndStrokePath(bool evenOdd, bool closeFirst)
        {
            BuilderState s = _stack.Current;
            if (closeFirst)
            {
                s.AppendClose();
                s.AppendRawClose();
            }
            EmitPath(s, PaintMode.FillAndStroke, evenOdd ? FillRule.EvenOdd : FillRule.NonZero);
        }

        /// <inheritdoc />
        public void EndPath()
        {
            _stack.Current.ResetPath();
        }

        /// <inheritdoc />
        public void SetClip(bool evenOdd)
        {
            BuilderState s = _stack.Current;
            if (s.HasCurrentPath)
            {
                Add(new ClipOp
                {
                    Geometry = s.CurrentPath,
                    FillRule = evenOdd ? FillRule.EvenOdd : FillRule.NonZero,
                });
                s.Clips = AppendClip(s.Clips, s.CurrentPath);
            }
        }

        // Returns a new list = existing active clips plus one more, outermost-
        // first. A new list (rather than mutation) keeps clip sets shared by
        // q/Q-cloned states immutable, so an inner clip is dropped on Q.
        private static IReadOnlyList<PathGeometry> AppendClip(
            IReadOnlyList<PathGeometry> clips, PathGeometry clip)
        {
            List<PathGeometry> next = new List<PathGeometry>(clips.Count + 1);
            next.AddRange(clips);
            next.Add(clip);
            return next;
        }

        // ── IContentOperatorSink — text ──────────────────────────────────

        /// <inheritdoc />
        public void BeginText()
        {
            BuilderState s = _stack.Current;
            s.TextMatrix = AffineMatrix.Identity;
            s.TextLineMatrix = AffineMatrix.Identity;
            ResetGapTracking();
            _textClip = null;
        }

        /// <inheritdoc />
        public void EndText()
        {
            ResetGapTracking();

            // 3.35.0 (D-384 T3): glyphs shown in a clipping render mode (4 to
            // 7) become one clip at ET, the union of their outlines in page
            // space (PDF 32000-1:2008 §9.3.6), carried in later ops' Clips
            // until the matching Q, as the raster renderer applies it.
            if (_textClip is not null)
            {
                BuilderState s = _stack.Current;
                Add(new ClipOp
                {
                    Geometry = _textClip,
                    FillRule = FillRule.NonZero,
                });
                s.Clips = AppendClip(s.Clips, _textClip);
                _textClip = null;
            }
        }

        // The page-space glyph outlines shown in a clipping render mode since
        // BT, or null when no text was shown in such a mode.
        private PathGeometry? _textClip;

        private static bool StrokesText(TextRenderingMode mode) =>
            mode is TextRenderingMode.Stroke or TextRenderingMode.FillThenStroke
                or TextRenderingMode.StrokeAndClip or TextRenderingMode.FillStrokeAndClip;

        private void AddText(TextOp op)
        {
            op.ActualText = _currentActualText;
            Add(op);
            if (op.RenderingMode >= TextRenderingMode.FillAndClip)
            {
                _textClip ??= new PathGeometry();
                AppendGlyphOutlines(op, _textClip);
            }
        }

        // Adds each glyph's outline in page space: glyph space scaled to text
        // space by the font size and horizontal scaling, placed at the
        // glyph's position, then the op's transform. An embedded program's
        // outline is used when there is one, else the standard 14 substitute.
        private static void AppendGlyphOutlines(TextOp op, PathGeometry target)
        {
            DisplayListFont? font = op.Font;
            if (font is null)
            {
                return;
            }

            foreach (DisplayListGlyph glyph in op.Glyphs)
            {
                Chuvadi.Pdf.Graphics.Path? outline = null;
                double unitsPerEm = 1000.0;
                if (font.IsEmbedded)
                {
                    int glyphId = font.GetGlyphId(glyph.GlyphId);
                    if (glyphId >= 0)
                    {
                        outline = font.GetGlyphOutline(glyphId)?.Outline;
                        unitsPerEm = font.UnitsPerEm;
                    }
                }
                else
                {
                    outline = font.GetSubstituteGlyphOutline(glyph.Code);
                }

                if (outline is null || outline.IsEmpty || unitsPerEm <= 0)
                {
                    continue;
                }

                double sx = op.FontSize * op.HorizontalScaling / unitsPerEm;
                double sy = op.FontSize / unitsPerEm;
                AffineMatrix place = new AffineMatrix(sx, 0, 0, sy, glyph.X, glyph.Y).Multiply(op.Transform);
                foreach (Chuvadi.Pdf.Graphics.PathSegment seg in outline.Segments)
                {
                    switch (seg.Kind)
                    {
                        case Chuvadi.Pdf.Graphics.PathSegmentKind.MoveTo:
                            {
                                (double x, double y) = place.Apply(seg.P0.X, seg.P0.Y);
                                target.MoveTo(x, y);
                                break;
                            }

                        case Chuvadi.Pdf.Graphics.PathSegmentKind.LineTo:
                            {
                                (double x, double y) = place.Apply(seg.P0.X, seg.P0.Y);
                                target.LineTo(x, y);
                                break;
                            }

                        case Chuvadi.Pdf.Graphics.PathSegmentKind.CubicBezierTo:
                            {
                                (double x1, double y1) = place.Apply(seg.P0.X, seg.P0.Y);
                                (double x2, double y2) = place.Apply(seg.P1.X, seg.P1.Y);
                                (double x3, double y3) = place.Apply(seg.P2.X, seg.P2.Y);
                                target.CubicTo(x1, y1, x2, y2, x3, y3);
                                break;
                            }

                        case Chuvadi.Pdf.Graphics.PathSegmentKind.ClosePath:
                            target.Close();
                            break;
                    }
                }
            }
        }

        /// <inheritdoc />
        public void SetFont(string name, double size)
        {
            BuilderState s = _stack.Current;
            string key = ScopedFontKey(name);
            s.FontKey = key;
            s.Font = ResolveDisplayListFont(name);
            s.FontSize = size;
            s.BaseFont = ResolveBaseFont(key);
            s.Style = ResolveFontStyle(key, s.BaseFont);
            s.Type3 = GetType3Font(key, name);
        }

        // 3.31 bug fix (O9): the per-name font caches cover the whole page, so
        // a form XObject or annotation appearance that uses a page font's name
        // for a different font used to get the page's font. The cache key is
        // the name while it means one font on the page; a second font under
        // the same name gets the key "name#2" (then "#3", ...).
        private string ScopedFontKey(string name)
        {
            if (_resources is null
                || !_resources.TryGetValue(PdfName.Intern("Font"), out PdfPrimitive? fontsRef)
                || _doc.Objects.ResolveAs<PdfDictionary>(fontsRef ?? PdfNull.Value) is not PdfDictionary fonts
                || !fonts.TryGetValue(PdfName.Intern(name), out PdfPrimitive? fontRef)
                || _doc.Objects.ResolveAs<PdfDictionary>(fontRef ?? PdfNull.Value) is not PdfDictionary fontDict)
            {
                return name;
            }

            string key = name;
            for (int n = 2; n < 10000; n++)
            {
                if (!_fontDictsByKey.TryGetValue(key, out PdfDictionary? known))
                {
                    _fontDictsByKey[key] = fontDict;
                    return key;
                }

                if (ReferenceEquals(known, fontDict))
                {
                    return key;
                }

                key = name + "#" + n.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }

            return name;
        }

        // 3.31 (D-144): the font object for a resource name, looked up in the
        // CURRENT resources (page, form, annotation appearance, pattern or
        // Type 3 glyph) rather than the per-name caches, and shared per font
        // dictionary.
        private DisplayListFont? ResolveDisplayListFont(string name)
        {
            if (_resources is null
                || !_resources.TryGetValue(PdfName.Intern("Font"), out PdfPrimitive? fontsRef)
                || _doc.Objects.ResolveAs<PdfDictionary>(fontsRef ?? PdfNull.Value) is not PdfDictionary fonts
                || !fonts.TryGetValue(PdfName.Intern(name), out PdfPrimitive? fontRef)
                || _doc.Objects.ResolveAs<PdfDictionary>(fontRef ?? PdfNull.Value) is not PdfDictionary fontDict)
            {
                return null;
            }

            if (!_fontObjects.TryGetValue(fontDict, out DisplayListFont? font))
            {
                font = DisplayListFont.Create(fontDict, _doc.Objects);
                _fontObjects[fontDict] = font;
            }

            return font;
        }

        // Resolves and caches the Type 3 font for a resource name, or null.
        private Type3Font? GetType3Font(string key, string name)
        {
            if (string.IsNullOrEmpty(name) || _resources is null)
            {
                return null;
            }

            if (_type3FontCache.TryGetValue(key, out Type3Font? cached))
            {
                return cached;
            }

            Type3Font? font = null;
            if (_resources.TryGetValue(PdfName.Intern("Font"), out PdfPrimitive? fontsRef)
                && _doc.Objects.ResolveAs<PdfDictionary>(fontsRef ?? PdfNull.Value) is PdfDictionary fonts
                && fonts.TryGetValue(PdfName.Intern(name), out PdfPrimitive? fontRef)
                && _doc.Objects.ResolveAs<PdfDictionary>(fontRef ?? PdfNull.Value) is PdfDictionary fontDict)
            {
                font = Type3Font.FromDictionary(fontDict, _doc.Objects);
            }

            _type3FontCache[key] = font;
            return font;
        }

        /// <inheritdoc />
        public void SetGlyphWidth(double wx, double wy)
        {
            // d0 — coloured glyph; colour comes from the glyph itself.
        }

        /// <inheritdoc />
        public void SetGlyphWidthAndBBox(
            double wx, double wy, double llx, double lly, double urx, double ury)
        {
            // d1 — uncoloured glyph: ignore colour operators; paint with text colour.
            _suppressColorOps = true;
        }

        // Emits a run of single-byte codes in a Type 3 font. Each glyph's CharProc
        // is built once (cached) in glyph space, then placed via a Type3UseOp whose
        // composition maps glyph space to page space: FontMatrix · textScale ·
        // TextMatrix · CTM.
        private void EmitTextType3(byte[] bytes, BuilderState s, Type3Font type3)
        {
            if (s.FontSize <= 0) { return; }

            bool emit = s.RenderingMode != TextRenderingMode.Invisible;
            double th = s.HorizontalScaling / 100.0;

            AffineMatrix fontMatrix = new AffineMatrix(
                type3.FontMatrix[0], type3.FontMatrix[1], type3.FontMatrix[2],
                type3.FontMatrix[3], type3.FontMatrix[4], type3.FontMatrix[5]);

            foreach (byte b in bytes)
            {
                int code = b;
                double advance = 0.0;

                if (type3.TryGetGlyph(code, out Type3Glyph glyph))
                {
                    if (emit && glyph.Content.Length > 0)
                    {
                        PageDisplayList glyphList = GetOrBuildType3GlyphList(type3, code, glyph, s.FillColor);
                        if (glyphList.Count > 0)
                        {
                            AffineMatrix textScale = new AffineMatrix(
                                s.FontSize * th, 0, 0, s.FontSize, 0, s.TextRise);
                            AffineMatrix composition = fontMatrix
                                .Multiply(textScale)
                                .Multiply(s.TextMatrix)
                                .Multiply(s.Ctm);
                            Add(new Type3UseOp(glyphList, composition)
                            {
                                BlendMode = s.BlendMode,
                                SoftMask = s.SoftMask,
                            });
                        }
                    }

                    advance = glyph.Width * type3.FontMatrix[0] * s.FontSize;
                }

                double extra = s.CharSpacing + (code == 32 ? s.WordSpacing : 0.0);
                double tx = (advance + extra) * th;
                s.TextMatrix = new AffineMatrix(1, 0, 0, 1, tx, 0).Multiply(s.TextMatrix);
            }
        }

        // Builds (or returns a cached) glyph-space sub-display-list for one Type 3
        // glyph. Keyed by font, code, and fill colour (which an uncoloured d1 glyph
        // bakes in). Blend mode and soft mask are applied by the Type3UseOp, not the
        // cached list, so they are not part of the key.
        private PageDisplayList GetOrBuildType3GlyphList(
            Type3Font type3, int code, Type3Glyph glyph, PdfColor fill)
        {
            (string, int, PdfColor) key = (_stack.Current.FontKey ?? string.Empty, code, fill);
            if (_type3GlyphCache.TryGetValue(key, out PageDisplayList? cached))
            {
                return cached;
            }

            // c09: a Type 3 glyph whose procedure draws a Type 3 glyph can
            // recurse; beyond the depth cap an empty glyph is returned.
            if (_type3Depth >= MaxType3Depth)
            {
                return new PageDisplayList(new List<RenderOp>(), 0, 0, 0);
            }

            Builder sub = new Builder(_doc, _visibility, AnnotationMode.View, _warnOnGraphicsStateDepth);
            sub._warned = _warned;
            sub._pageNumber = _pageNumber;
            sub._resources = type3.Resources ?? _resources;
            sub._stack.Current.FillColor = fill;
            sub._type3Depth = _type3Depth + 1;
            sub._softMaskDepth = _softMaskDepth;

            ContentStreamWalker.Walk(glyph.Content, sub);

            PageDisplayList glyphList = new PageDisplayList(sub._ops, 0, 0, 0);
            _type3GlyphCache[key] = glyphList;
            return glyphList;
        }

        /// <inheritdoc />
        public void TextMove(double tx, double ty)
        {
            BuilderState s = _stack.Current;
            AffineMatrix t = new(1, 0, 0, 1, tx, ty);
            s.TextLineMatrix = t.Multiply(s.TextLineMatrix);
            s.TextMatrix = s.TextLineMatrix;
            // Line-changing op: don't track gap across this boundary.
            ResetGapTracking();
        }

        /// <inheritdoc />
        public void TextMoveWithLeading(double tx, double ty)
        {
            BuilderState s = _stack.Current;
            s.Leading = -ty;
            AffineMatrix t = new(1, 0, 0, 1, tx, ty);
            s.TextLineMatrix = t.Multiply(s.TextLineMatrix);
            s.TextMatrix = s.TextLineMatrix;
            ResetGapTracking();
        }

        /// <inheritdoc />
        public void SetTextMatrix(double a, double b, double c, double d, double e, double f)
        {
            BuilderState s = _stack.Current;
            AffineMatrix tm = new(a, b, c, d, e, f);
            s.TextMatrix = tm;
            s.TextLineMatrix = tm;
            ResetGapTracking();
        }

        /// <inheritdoc />
        public void TextNextLine()
        {
            BuilderState s = _stack.Current;
            AffineMatrix t = new(1, 0, 0, 1, 0, -s.Leading);
            s.TextLineMatrix = t.Multiply(s.TextLineMatrix);
            s.TextMatrix = s.TextLineMatrix;
            ResetGapTracking();
        }

        /// <inheritdoc />
        public void SetCharSpacing(double spacing)
        {
            _stack.Current.CharSpacing = spacing;
        }

        /// <inheritdoc />
        public void SetWordSpacing(double spacing)
        {
            _stack.Current.WordSpacing = spacing;
        }

        /// <inheritdoc />
        public void SetHorizontalScaling(double scale)
        {
            _stack.Current.HorizontalScaling = scale;
        }

        /// <inheritdoc />
        public void SetLeading(double leading)
        {
            _stack.Current.Leading = leading;
        }

        /// <inheritdoc />
        public void SetTextRenderingMode(int mode)
        {
            _stack.Current.RenderingMode = (TextRenderingMode)mode;
        }

        /// <inheritdoc />
        public void SetTextRise(double rise)
        {
            _stack.Current.TextRise = rise;
        }

        /// <inheritdoc />
        public void ShowText(byte[] text)
        {
            EmitText(text, _stack.Current);
        }

        /// <inheritdoc />
        public void MoveNextLineShowText(byte[] text)
        {
            TextNextLine();
            EmitText(text, _stack.Current);
        }

        /// <inheritdoc />
        public void SetSpacingMoveNextLineShowText(double wordSpacing, double charSpacing, byte[] text)
        {
            BuilderState s = _stack.Current;
            s.WordSpacing = wordSpacing;
            s.CharSpacing = charSpacing;
            TextNextLine();
            EmitText(text, s);
        }

        /// <inheritdoc />
        public void ShowTextArray(IReadOnlyList<TextArrayElement> elements)
        {
            BuilderState s = _stack.Current;
            if (s.FontKey is not null && s.Type3 is null && IsVerticalFont(s.FontKey))
            {
                // Vertical writing: a number moves the text down (§9.4.3).
                foreach (TextArrayElement element in elements)
                {
                    if (element.IsText)
                    {
                        EmitVerticalText(element.Text!, s);
                    }
                    else
                    {
                        s.TextMatrix = new AffineMatrix(1, 0, 0, 1, 0, -element.Adjustment / 1000.0 * s.FontSize).Multiply(s.TextMatrix);
                    }
                }

                return;
            }

            EmitTJ(elements, s);
        }

        // ── IContentOperatorSink — XObjects ────────────────────────────

        /// <inheritdoc />
        public void InvokeXObject(string name)
        {
            EmitXObject(name, _stack.Current);
        }

        // ── IContentOperatorSink — ExtGState ───────────────────────────

        /// <inheritdoc />
        public void ApplyExtGState(string name)
        {
            if (_resources is null) { return; }
            if (!_resources.TryGetValue(PdfName.Intern("ExtGState"), out PdfPrimitive? egv)) { return; }
            PdfDictionary? extGStates = _doc.Objects.ResolveAs<PdfDictionary>(egv);
            if (extGStates is null) { return; }
            if (!extGStates.TryGetValue(PdfName.Intern(name), out PdfPrimitive? gsRef)) { return; }
            if (_doc.Objects.Resolve(gsRef) is not PdfDictionary gs) { return; }

            BuilderState s = _stack.Current;

            // /ca — constant non-stroking (fill) alpha; /CA — constant stroking
            // alpha. PDF 32000-1:2008 §8.4.5, Table 58. Values outside 0..1 are
            // clamped. Other ExtGState entries are not interpreted here.
            if (TryReadAlpha(gs, "ca", out double fillAlpha)) { s.FillAlpha = fillAlpha; s.LocalFillAlpha = fillAlpha; }
            if (TryReadAlpha(gs, "CA", out double strokeAlpha)) { s.StrokeAlpha = strokeAlpha; s.LocalStrokeAlpha = strokeAlpha; }

            // /BM — blend mode (PDF §11.3.5). A name, or an array of names whose
            // first supported entry wins. Unsupported/non-separable names map to
            // Normal (source-over).
            if (TryReadBlendMode(gs, out PdfBlendMode blendMode))
            {
                s.BlendMode = blendMode;
                s.LocalBlendMode = blendMode;
            }

            // /SMask — soft mask (PDF §11.6.5.2). /None clears; a dictionary
            // installs a luminosity or alpha masking group.
            ReadSoftMask(gs);
        }

        private void ReadSoftMask(PdfDictionary gs)
        {
            if (!gs.TryGetValue(PdfName.Intern("SMask"), out PdfPrimitive? smv))
            {
                return;
            }

            // c08: a soft mask whose group sets another soft mask can cycle;
            // beyond the depth cap the mask is dropped rather than recursed.
            if (_softMaskDepth >= MaxSoftMaskDepth)
            {
                return;
            }

            PdfPrimitive sm = _doc.Objects.Resolve(smv);
            if (sm is PdfName nm)
            {
                if (nm.Value == "None")
                {
                    _stack.Current.SoftMask = null;
                    _stack.Current.LocalSoftMask = null;
                }

                return;
            }

            if (sm is not PdfDictionary smDict)
            {
                return;
            }

            if (!smDict.TryGetValue(PdfName.Intern("G"), out PdfPrimitive? gp)
                || _doc.Objects.Resolve(gp) is not PdfStream groupStream)
            {
                return;
            }

            bool isLuminosity = smDict.GetName(PdfName.Intern("S"))?.Value != "Alpha";

            double backdrop = 0.0;
            PdfArray? bc = smDict.GetArray(PdfName.Intern("BC"));
            if (bc is not null && bc.Count > 0)
            {
                backdrop = NumberOf(bc[0]);
            }

            PageDisplayList group = BuildSoftMaskGroup(groupStream, out AffineMatrix groupMatrix);
            _stack.Current.SoftMask = new SoftMaskInfo(
                group, groupMatrix.Multiply(_stack.Current.Ctm), isLuminosity, backdrop);
            _stack.Current.LocalSoftMask = _stack.Current.SoftMask;
        }

        private PageDisplayList BuildSoftMaskGroup(
            PdfStream groupStream, out AffineMatrix groupMatrix)
        {
            groupMatrix = AffineMatrix.Identity;
            if (groupStream.Dictionary.TryGetValue(PdfName.Intern("Matrix"), out PdfPrimitive? mp)
                && _doc.Objects.ResolveAs<PdfArray>(mp) is PdfArray arr && arr.Count >= 6)
            {
                groupMatrix = new AffineMatrix(
                    NumberOf(arr[0]), NumberOf(arr[1]),
                    NumberOf(arr[2]), NumberOf(arr[3]),
                    NumberOf(arr[4]), NumberOf(arr[5]));
            }

            PdfDictionary? groupResources = _resources;
            if (groupStream.Dictionary.TryGetValue(PdfName.Intern("Resources"), out PdfPrimitive? rp)
                && _doc.Objects.ResolveAs<PdfDictionary>(rp) is PdfDictionary r)
            {
                groupResources = r;
            }

            Builder sub = new Builder(_doc, _visibility, AnnotationMode.View, _warnOnGraphicsStateDepth);
            sub._warned = _warned;
            sub._pageNumber = _pageNumber;
            sub._softMaskDepth = _softMaskDepth + 1;
            sub._type3Depth = _type3Depth;
            byte[] content;
            try
            {
                content = ContentStreamLoader.Decode(groupStream);
            }
            catch (Exception abortCheck) when (!Chuvadi.Pdf.Primitives.PdfWorkScope.IsAbort(abortCheck))
            {
                return new PageDisplayList(sub._ops, 0, 0, 0);
            }

            if (content.Length > 0)
            {
                sub._resources = groupResources;
                ContentStreamWalker.Walk(content, sub);
            }

            return new PageDisplayList(sub._ops, 0, 0, 0);
        }

        private bool TryReadBlendMode(PdfDictionary extGState, out PdfBlendMode mode)
        {
            mode = PdfBlendMode.Normal;
            if (!extGState.TryGetValue(PdfName.Intern("BM"), out PdfPrimitive? bmValue))
            {
                return false;
            }

            PdfPrimitive resolved = _doc.Objects.Resolve(bmValue);
            if (resolved is PdfName single)
            {
                mode = BlendModes.FromName(single.Value);
                return true;
            }

            if (resolved is PdfArray array)
            {
                for (int i = 0; i < array.Count; i++)
                {
                    if (_doc.Objects.Resolve(array[i]) is PdfName candidate
                        && BlendModes.TryFromName(candidate.Value, out PdfBlendMode m))
                    {
                        mode = m;
                        return true;
                    }
                }

                // No supported name in the array — fall back to Normal.
                mode = PdfBlendMode.Normal;
                return true;
            }

            return false;
        }

        // ── IContentOperatorSink — Shading ─────────────────────────────────

        /// <inheritdoc />
        public void PaintShading(string name)
        {
            if (_resources is null) { return; }
            if (!_resources.TryGetValue(PdfName.Intern("Shading"), out PdfPrimitive? shv)) { return; }
            PdfDictionary? shadings = _doc.Objects.ResolveAs<PdfDictionary>(shv);
            if (shadings is null) { return; }
            if (!shadings.TryGetValue(PdfName.Intern(name), out PdfPrimitive? shadingRef)) { return; }

            // The CTM at the sh operator maps shading space to page space. Path
            // coordinates in this builder are already baked to page space, so
            // the gradient geometry must be too.
            EmitShadingOp(shadingRef, _stack.Current.Ctm, _stack.Current.FillAlpha);
        }

        // True when the transform keeps circles circular (rotation, uniform
        // scale, reflection and translation only).
        private static bool IsConformal(AffineMatrix m)
        {
            double l1 = (m.A * m.A) + (m.B * m.B);
            double l2 = (m.C * m.C) + (m.D * m.D);
            double dot = (m.A * m.C) + (m.B * m.D);
            double tol = 1e-6 * Math.Max(l1, l2);
            return Math.Abs(l1 - l2) <= tol && Math.Abs(dot) <= tol;
        }

        // Emits a ShadingOp for a shading dictionary under the given
        // shading-space-to-page transform, with the constant alpha of the
        // paint (fill for sh and fill patterns, stroke for stroke patterns). An unsupported shading type (e.g.
        // mesh shadings 4-7) skips the paint rather than failing the page.
        private void EmitShadingOp(PdfPrimitive shadingRef, AffineMatrix ctm, double opacity)
        {
            PdfShading shading;
            try
            {
                shading = PdfShading.Parse(shadingRef, _doc.Objects, CmykOutputIntent);
            }
            catch (ContentException ex)
            {
                // 3.31 (Print item g): a valid shading of a type this list
                // cannot express (function-based 1, meshes 4 to 7) still appears
                // as an op, marked not expressible, so a printer can pass it on
                // or rasterise the region. SVG and WPF skip such ops.
                PdfPrimitive raw = _doc.Objects.Resolve(shadingRef);
                PdfDictionary? rawDict = raw is PdfStream rs ? rs.Dictionary : raw as PdfDictionary;
                int type = rawDict is not null && rawDict.TryGetValue(PdfName.Intern("ShadingType"), out PdfPrimitive? tp)
                    && _doc.Objects.Resolve(tp ?? PdfNull.Value) is PdfInteger ti ? ti.Value : 0;
                if (type is 1 or 4 or 5 or 6 or 7)
                {
                    IReadOnlyList<MeshTriangle>? meshTriangles =
                        type is 4 or 5 or 6 or 7 && raw is PdfStream meshStream
                            ? TessellateMesh(meshStream, ctm)
                            : null;
                    Add(new ShadingOp
                    {
                        BlendMode = _stack.Current.BlendMode,
                        SoftMask = _stack.Current.SoftMask,
                        Opacity = opacity,
                        IsRadial = false,
                        ShadingToPage = ctm,
                        ShadingType = type,
                        Shading = raw,
                        IsExpressible = false,
                        MeshTriangles = meshTriangles,
                    });
                }

                string subject = shadingRef is PdfReference r
                    ? "shading " + r.ObjectNumber.ToString(System.Globalization.CultureInfo.InvariantCulture) + " " + r.Generation.ToString(System.Globalization.CultureInfo.InvariantCulture) + " R"
                    : "shading (direct)";
                if (_doc.Objects.OnWarning is Action<PdfWarning> warn && _warned.Add(subject))
                {
                    warn(new PdfWarning(PdfWarningKind.ShadingSkipped, _pageNumber, subject, ex.Message + " The paint is skipped."));
                }

                return;
            }

            (double ox, double oy) = ctm.Apply(0.0, 0.0);
            (double ux, double uy) = ctm.Apply(1.0, 0.0);
            double scale = Math.Sqrt(((ux - ox) * (ux - ox)) + ((uy - oy) * (uy - oy)));

            double[] coords = shading.Coords;
            (double x0, double y0) = ctm.Apply(coords[0], coords[1]);

            const int sampleCount = 16;
            List<ShadingStop> stops = new(sampleCount + 1);
            for (int i = 0; i <= sampleCount; i++)
            {
                double t = (double)i / sampleCount;
                (double r, double g, double b) = shading.EvaluateRgb(t);
                stops.Add(new ShadingStop(t, r, g, b));
            }

            if (shading.IsRadial && !IsConformal(ctm))
            {
                // Circles become ellipses on the page: keep them in shading
                // space and carry the transform.
                Add(new ShadingOp
                {
                    BlendMode = _stack.Current.BlendMode,
                    SoftMask = _stack.Current.SoftMask,
                    Opacity = opacity,
                    IsRadial = true,
                    X0 = coords[0],
                    Y0 = coords[1],
                    R0 = coords[2],
                    X1 = coords[3],
                    Y1 = coords[4],
                    R1 = coords[5],
                    ExtendStart = shading.ExtendStart,
                    ExtendEnd = shading.ExtendEnd,
                    Stops = stops,
                    ShadingType = shading.IsRadial ? 3 : 2,
                    Shading = _doc.Objects.Resolve(shadingRef),
                    ShadingToPage = ctm,
                });
            }
            else if (shading.IsRadial)
            {
                (double rx1, double ry1) = ctm.Apply(coords[3], coords[4]);
                Add(new ShadingOp
                {
                    BlendMode = _stack.Current.BlendMode,
                    SoftMask = _stack.Current.SoftMask,
                    Opacity = opacity,
                    IsRadial = true,
                    X0 = x0,
                    Y0 = y0,
                    R0 = coords[2] * scale,
                    X1 = rx1,
                    Y1 = ry1,
                    R1 = coords[5] * scale,
                    ExtendStart = shading.ExtendStart,
                    ExtendEnd = shading.ExtendEnd,
                    Stops = stops,
                    ShadingType = shading.IsRadial ? 3 : 2,
                    Shading = _doc.Objects.Resolve(shadingRef),
                });
            }
            else
            {
                (double ax1, double ay1) = ctm.Apply(coords[2], coords[3]);
                Add(new ShadingOp
                {
                    BlendMode = _stack.Current.BlendMode,
                    SoftMask = _stack.Current.SoftMask,
                    Opacity = opacity,
                    IsRadial = false,
                    X0 = x0,
                    Y0 = y0,
                    X1 = ax1,
                    Y1 = ay1,
                    ExtendStart = shading.ExtendStart,
                    ExtendEnd = shading.ExtendEnd,
                    Stops = stops,
                    ShadingType = shading.IsRadial ? 3 : 2,
                    Shading = _doc.Objects.Resolve(shadingRef),
                });
            }
        }

        // 3.37.0 (SH-A): tessellates a mesh shading (types 4 to 7) into page-space
        // triangles with flat vertex-averaged colours, via the shared PdfMeshShading
        // parser, so SVG can draw it as filled polygons. Returns null when the mesh
        // cannot be decoded (the op then stays a bare not-expressible shading).
        private IReadOnlyList<MeshTriangle>? TessellateMesh(PdfStream stream, AffineMatrix ctm)
        {
            try
            {
                byte[] data = Chuvadi.Pdf.Rendering.Walking.ContentStreamLoader.Decode(stream);
                PdfMeshShading? mesh = PdfMeshShading.Parse(stream.Dictionary, data, _doc.Objects, CmykOutputIntent);
                if (mesh is null || mesh.Triangles.Count == 0)
                {
                    return null;
                }

                List<MeshTriangle> triangles = new List<MeshTriangle>(mesh.Triangles.Count);
                foreach (PdfMeshShading.Triangle t in mesh.Triangles)
                {
                    (double ax, double ay) = ctm.Apply(t.A.X, t.A.Y);
                    (double bx, double by) = ctm.Apply(t.B.X, t.B.Y);
                    (double cx, double cy) = ctm.Apply(t.C.X, t.C.Y);
                    (double ra, double ga, double ba) = mesh.VertexRgb(t.A.Components);
                    (double rb, double gb, double bb) = mesh.VertexRgb(t.B.Components);
                    (double rc, double gc, double bc) = mesh.VertexRgb(t.C.Components);
                    triangles.Add(new MeshTriangle(
                        ax, ay, bx, by, cx, cy,
                        (ra + rb + rc) / 3.0, (ga + gb + gc) / 3.0, (ba + bb + bc) / 3.0));
                }

                return triangles;
            }
            catch (Exception ex) when (!PdfWorkScope.IsAbort(ex))
            {
                return null;
            }
        }

        private static bool TryReadAlpha(PdfDictionary extGState, string key, out double value)
        {
            value = 1.0;
            if (!extGState.TryGetValue(PdfName.Intern(key), out PdfPrimitive? prim)) { return false; }

            double raw;
            if (prim is PdfReal r) { raw = r.Value; }
            else if (prim is PdfInteger i) { raw = i.Value; }
            else { return false; }

            value = raw < 0.0 ? 0.0 : (raw > 1.0 ? 1.0 : raw);
            return true;
        }

        private void EmitPath(BuilderState s, PaintMode mode, FillRule rule)
        {
            if (!s.HasCurrentPath) { return; }

            // A fill or stroke whose colour is a pattern paints the pattern
            // through the path: a PatternType 1 (tiling) pattern replays its
            // cell, a PatternType 2 (shading) pattern paints its gradient. A
            // fill is clipped to the path's interior, a stroke to its stroke
            // outline. PDF 32000-1:2008 §8.7.3.
            bool fillPattern = mode != PaintMode.Stroke
                && (s.FillTilingPattern is not null || s.FillShadingPattern is not null);
            bool strokePattern = mode != PaintMode.Fill
                && (s.StrokeTilingPattern is not null || s.StrokeShadingPattern is not null);
            if (!fillPattern && !strokePattern)
            {
                EmitPathCore(s, mode, rule);
                s.ResetPath();
                return;
            }

            if (mode != PaintMode.Stroke)
            {
                if (fillPattern)
                {
                    Add(new TransformOp { Push = true, Ctm = s.Ctm });
                    Add(new ClipOp
                    {
                        Geometry = s.CurrentPath,
                        FillRule = rule,
                    });
                    if (s.FillTilingPattern is not null)
                    {
                        EmitTilingPattern(s, s.FillTilingPattern, s.FillTilingMatrix, s.FillTilingColor ?? s.FillColor, 0);
                    }
                    else
                    {
                        EmitShadingOp(s.FillShadingPattern!, s.FillPatternMatrix, s.FillAlpha);
                    }

                    Add(new TransformOp { Push = false, Ctm = s.Ctm });
                }
                else
                {
                    EmitPathCore(s, PaintMode.Fill, rule);
                }
            }

            if (mode != PaintMode.Fill)
            {
                if (strokePattern)
                {
                    StrokeStyle style = StrokeStyleOf(s);
                    Add(new TransformOp { Push = true, Ctm = s.Ctm });
                    Add(new ClipOp
                    {
                        Geometry = s.CurrentPath,
                        FillRule = rule,
                        Stroke = style,
                    });
                    if (s.StrokeTilingPattern is not null)
                    {
                        EmitTilingPattern(
                            s, s.StrokeTilingPattern, s.StrokeTilingMatrix, s.StrokeTilingColor ?? s.StrokeColor,
                            ClipOp.StrokeReach(style));
                    }
                    else
                    {
                        EmitShadingOp(s.StrokeShadingPattern!, s.StrokePatternMatrix, s.StrokeAlpha);
                    }

                    Add(new TransformOp { Push = false, Ctm = s.Ctm });
                }
                else
                {
                    EmitPathCore(s, PaintMode.Stroke, rule);
                }
            }

            s.ResetPath();
        }

        // Builds the tile placements covering the current path and emits one
        // TilingPatternOp. Cells are built once per (cell, underlying colour).
        // The tiles cover the path's bounds grown by reach (a stroke's half
        // width and joins); underlyingColor colours an uncoloured cell.
        private void EmitTilingPattern(
            BuilderState s, PdfStream cell, AffineMatrix patternToPage, PdfColor underlyingColor, double reach)
        {
            PdfDictionary dict = cell.Dictionary;
            if (_patternDepth >= MaxPatternDepth
                || !dict.TryGetValue(PdfName.Intern("BBox"), out PdfPrimitive? bboxPrim)
                || _doc.Objects.Resolve(bboxPrim) is not PdfArray bboxArr
                || bboxArr.Count < 4)
            {
                return;
            }

            double bx0 = NumOf(bboxArr[0]);
            double by0 = NumOf(bboxArr[1]);
            double cellWidth = Math.Abs(NumOf(bboxArr[2]) - bx0);
            double cellHeight = Math.Abs(NumOf(bboxArr[3]) - by0);
            double xStep = Math.Abs(StepOf(dict, "XStep", cellWidth));
            double yStep = Math.Abs(StepOf(dict, "YStep", cellHeight));
            if (xStep < 1e-6) { xStep = cellWidth; }
            if (yStep < 1e-6) { yStep = cellHeight; }
            if (xStep < 1e-6 || yStep < 1e-6)
            {
                return;
            }

            if (!TryInvert(patternToPage, out AffineMatrix pageToPattern)
                || !TryPathBounds(s.CurrentPath, out double minPx, out double minPy, out double maxPx, out double maxPy))
            {
                return;
            }

            minPx -= reach;
            minPy -= reach;
            maxPx += reach;
            maxPy += reach;

            double minX = double.PositiveInfinity, minY = double.PositiveInfinity;
            double maxX = double.NegativeInfinity, maxY = double.NegativeInfinity;
            foreach ((double cx, double cy) in new[] { (minPx, minPy), (maxPx, minPy), (maxPx, maxPy), (minPx, maxPy) })
            {
                (double px, double py) = pageToPattern.Apply(cx, cy);
                minX = Math.Min(minX, px);
                minY = Math.Min(minY, py);
                maxX = Math.Max(maxX, px);
                maxY = Math.Max(maxY, py);
            }

            // Tile count estimated in floating point first, so absurd step /
            // region ratios cannot overflow the integer ranges below.
            double estimate =
                (Math.Ceiling((maxX - bx0) / xStep) - Math.Floor((minX - bx0 - cellWidth) / xStep))
                * (Math.Ceiling((maxY - by0) / yStep) - Math.Floor((minY - by0 - cellHeight) / yStep));
            if (!double.IsFinite(estimate) || estimate <= 0)
            {
                return;
            }

            bool uncoloured = IntOf(dict, "PaintType", 1) == 2;
            PdfColor? underlying = uncoloured ? underlyingColor : null;
            PageDisplayList? cellList = GetOrBuildTilingCell(cell, underlying);
            if (cellList is null || cellList.Count == 0)
            {
                return;
            }

            if (estimate > MaxTilingTiles)
            {
                // Too many tiles to list (3.21): describe the repetition and
                // let the consumer repeat the cell (SVG <pattern>), at a cost
                // independent of the tile count.
                Add(new TilingPatternOp(
                    cellList, patternToPage, xStep, yStep, bx0, by0,
                    new Rect(minPx, minPy, maxPx - minPx, maxPy - minPy))
                {
                    BlendMode = s.BlendMode,
                    SoftMask = s.SoftMask,
                });
                return;
            }

            int i0 = (int)Math.Floor((minX - bx0 - cellWidth) / xStep) + 1;
            int i1 = (int)Math.Ceiling((maxX - bx0) / xStep);
            int j0 = (int)Math.Floor((minY - by0 - cellHeight) / yStep) + 1;
            int j1 = (int)Math.Ceiling((maxY - by0) / yStep);
            long tileCount = (long)(i1 - i0 + 1) * (j1 - j0 + 1);
            if (tileCount <= 0)
            {
                return;
            }

            List<AffineMatrix> tiles = new List<AffineMatrix>((int)tileCount);
            for (int j = j0; j <= j1; j++)
            {
                for (int i = i0; i <= i1; i++)
                {
                    tiles.Add(new AffineMatrix(1, 0, 0, 1, i * xStep, j * yStep).Multiply(patternToPage));
                }
            }

            Add(new TilingPatternOp(cellList, tiles)
            {
                BlendMode = s.BlendMode,
                SoftMask = s.SoftMask,
            });
        }

        private PageDisplayList? GetOrBuildTilingCell(PdfStream cell, PdfColor? underlying)
        {
            if (_tilingCellCache.TryGetValue((cell, underlying), out PageDisplayList? cached))
            {
                return cached;
            }

            byte[] content;
            try
            {
                content = ContentStreamLoader.Decode(cell);
            }
            catch (Exception abortCheck) when (!Chuvadi.Pdf.Primitives.PdfWorkScope.IsAbort(abortCheck))
            {
                return null;
            }

            Builder sub = new Builder(_doc, _visibility, AnnotationMode.View, _warnOnGraphicsStateDepth);
            sub._warned = _warned;
            sub._pageNumber = _pageNumber;
            sub._patternDepth = _patternDepth + 1;
            sub._resources = _resources;
            if (cell.Dictionary.TryGetValue(PdfName.Intern("Resources"), out PdfPrimitive? rp)
                && _doc.Objects.ResolveAs<PdfDictionary>(rp) is PdfDictionary cellResources)
            {
                sub._resources = cellResources;
            }

            if (underlying is PdfColor colour)
            {
                // Uncoloured (PaintType 2): the cell paints in the colour given
                // with scn; its own colour operators are ignored (§8.7.3.3).
                sub._stack.Current.FillColor = colour;
                sub._stack.Current.StrokeColor = colour;
                sub._suppressColorOps = true;
            }

            if (content.Length > 0)
            {
                ContentStreamWalker.Walk(content, sub);
            }

            PageDisplayList list = new PageDisplayList(sub._ops, 0, 0, 0);
            _tilingCellCache[(cell, underlying)] = list;
            return list;
        }

        private double StepOf(PdfDictionary dict, string key, double fallback)
        {
            if (dict.TryGetValue(PdfName.Intern(key), out PdfPrimitive? v)
                && _doc.Objects.Resolve(v) is PdfInteger or PdfReal)
            {
                return NumOf(v);
            }

            return fallback;
        }

        private static bool TryInvert(AffineMatrix m, out AffineMatrix inverse)
        {
            // Row-vector convention: x' = A x + C y + E, y' = B x + D y + F.
            double det = (m.A * m.D) - (m.B * m.C);
            if (Math.Abs(det) < 1e-12 || double.IsNaN(det))
            {
                inverse = AffineMatrix.Identity;
                return false;
            }

            inverse = new AffineMatrix(
                m.D / det,
                -m.B / det,
                -m.C / det,
                m.A / det,
                ((m.C * m.F) - (m.D * m.E)) / det,
                ((m.B * m.E) - (m.A * m.F)) / det);
            return true;
        }

        // Bounds of every point in the path (curve control points included, a
        // conservative superset of the curve itself).
        private static bool TryPathBounds(
            PathGeometry path, out double minX, out double minY, out double maxX, out double maxY)
        {
            minX = double.PositiveInfinity;
            minY = double.PositiveInfinity;
            maxX = double.NegativeInfinity;
            maxY = double.NegativeInfinity;
            foreach (PathSegment seg in path.Segments)
            {
                switch (seg.Command)
                {
                    case PathCommand.CubicTo:
                        Include(seg.X1, seg.Y1, ref minX, ref minY, ref maxX, ref maxY);
                        Include(seg.X2, seg.Y2, ref minX, ref minY, ref maxX, ref maxY);
                        Include(seg.X3, seg.Y3, ref minX, ref minY, ref maxX, ref maxY);
                        break;
                    case PathCommand.MoveTo:
                    case PathCommand.LineTo:
                        Include(seg.X1, seg.Y1, ref minX, ref minY, ref maxX, ref maxY);
                        break;
                }
            }

            return minX <= maxX && minY <= maxY;
        }

        private static void Include(
            double x, double y, ref double minX, ref double minY, ref double maxX, ref double maxY)
        {
            minX = Math.Min(minX, x);
            minY = Math.Min(minY, y);
            maxX = Math.Max(maxX, x);
            maxY = Math.Max(maxY, y);
        }

        // The stroke style a path is painted with, its width and dash lengths
        // in page space: scaled by the CTM's linear scale, sqrt(|det|) (exact
        // for uniform scales and rotations; a 90° rotation used to give width 0).
        private static StrokeStyle StrokeStyleOf(BuilderState s)
        {
            double scale = Math.Sqrt(Math.Abs((s.Ctm.A * s.Ctm.D) - (s.Ctm.B * s.Ctm.C)));
            if (!double.IsFinite(scale))
            {
                scale = 1.0;
            }

            double[]? dashes = s.DashArray;
            if (dashes is { Length: > 0 } && scale != 1.0)
            {
                double[] scaled = new double[dashes.Length];
                for (int i = 0; i < dashes.Length; i++)
                {
                    scaled[i] = dashes[i] * scale;
                }

                dashes = scaled;
            }

            return new StrokeStyle(
                LineWidth: s.LineWidth * scale,
                Cap: s.LineCap,
                Join: s.LineJoin,
                MiterLimit: s.MiterLimit,
                DashArray: dashes,
                DashPhase: s.DashPhase * scale);
        }

        private void EmitPathCore(BuilderState s, PaintMode mode, FillRule rule)
        {
            StrokeStyle? stroke = mode != PaintMode.Fill ? StrokeStyleOf(s) : null;
            Add(new PathOp
            {
                BlendMode = _stack.Current.BlendMode,
                SoftMask = _stack.Current.SoftMask,
                Geometry = s.CurrentPath,
                RawGeometry = s.CurrentRawPath,
                Ctm = s.Ctm,
                Mode = mode,
                FillRule = rule,
                FillColor = s.FillColor,
                StrokeColor = s.StrokeColor,
                Stroke = stroke,
                FillOpacity = s.FillAlpha,
                StrokeOpacity = s.StrokeAlpha,
            });
        }

        private void ResetGapTracking()
        {
            _hasPrevRunOnLine = false;
            _prevRunEndedWithSpace = false;
        }

        /// <summary>
        /// v2.1.2 helper (Bug 2): returns the synthetic glyph for a leading
        /// space to prepend to a run when the gap from the previous run on
        /// the same line exceeds the word-boundary threshold. Returns null
        /// when no space should be inserted (no previous run, line changed,
        /// gap below threshold, or the previous run already ended in space).
        /// </summary>
        private DisplayListGlyph? MaybeBuildLeadingSpace(BuilderState s, FontWidths widths)
        {
            // Search judges the gaps itself, by one rule (SearchPageText).
            if (ForSearch || !_hasPrevRunOnLine) { return null; }
            // v2.1.2 (issue B): if the previous run on this line ended with
            // a space character, the word boundary is already represented
            // in the extracted text. Inserting another space here produces
            // the double-space symptom ("Current  Job").
            if (_prevRunEndedWithSpace) { return null; }

            double curX = s.TextMatrix.E;
            double curY = s.TextMatrix.F;

            // If the line changed (Y differs significantly), gap tracking would
            // have been reset by Td/TD/Tm/T*/'. Belt-and-braces: also check Y.
            if (Math.Abs(curY - _prevRunEndY) > 0.01) { return null; }

            double gap = curX - _prevRunEndX;
            if (gap <= 0) { return null; }

            // Compute space-width in user-space points. Use the font's space
            // glyph width if available; otherwise fall back to 0.25 × FontSize.
            double spaceWidth1000 = widths.GetWidth(0x20);
            double spaceWidth = spaceWidth1000 > 0
                ? (spaceWidth1000 / 1000.0) * s.FontSize
                : 0.25 * s.FontSize;
            spaceWidth *= s.HorizontalScaling / 100.0;

            if (gap < spaceWidth * GapToleranceFraction) { return null; }

            // X=0, Advance=0: the synthetic space adds the character for
            // text extraction without affecting downstream glyph positioning.
            return new DisplayListGlyph(
                GlyphId: 0x20,
                Unicode: " ",
                X: 0,
                Y: 0,
                Advance: 0);
        }

        // Text rise (Ts) shifts glyphs up in text space before the text
        // matrix applies (PDF 9.4.4: Trm = [Tfs·Th 0 0 Tfs 0 Trise] · Tm · CTM).
        private static AffineMatrix RiseMatrix(BuilderState s) =>
            s.TextRise == 0 ? AffineMatrix.Identity : new AffineMatrix(1, 0, 0, 1, 0, s.TextRise);

        private void EmitText(byte[] bytes, BuilderState s)
        {
            if (s.FontKey is null) { return; }
            if (bytes.Length == 0) { return; }

            if (s.Type3 is null && IsVerticalFont(s.FontKey))
            {
                EmitVerticalText(bytes, s);
                return;
            }

            if (s.Type3 is Type3Font type3)
            {
                EmitTextType3(bytes, s, type3);
                return;
            }

            FontWidths widths = GetWidths(s.FontKey);
            bool composite = _compositeByKey.GetValueOrDefault(s.FontKey, false);

            // Decode all glyphs first so we can inspect the first character
            // before deciding whether to prepend a synthetic leading space.
            List<DisplayListGlyph> glyphs = new();
            double xAdvance = 0;
            int codeStep = composite ? 2 : 1;

            foreach ((int code, int glyphCode, int i, int codeLength) in Codes(bytes, codeStep, composite, s.FontKey))
            {
                string unicode = DecodeSingleCode(bytes, i, codeLength, s.FontKey);

                double rawWidth = widths.GetWidth(glyphCode);   // font units (1000ths em)
                double advance = (rawWidth / 1000.0) * s.FontSize
                                 + s.CharSpacing
                                 + (unicode == " " ? s.WordSpacing : 0.0);
                advance *= s.HorizontalScaling / 100.0;

                glyphs.Add(new DisplayListGlyph(
                    GlyphId: glyphCode,
                    Unicode: unicode,
                    X: xAdvance,
                    Y: 0,
                    Advance: advance)
                {
                    Code = code,
                    CodeLength = codeLength,
                });

                xAdvance += advance;
            }

            if (glyphs.Count == 0) { return; }

            // v2.1.2 (Bug 2): if the previous run on this line ended far
            // enough away to constitute a word break, AND the new run does
            // not already begin with a literal space character, prepend a
            // synthetic space so the extracted text has the word boundary.
            // The "already has space" guard prevents double-spacing when
            // the PDF supplied an explicit space at the start of the run.
            bool firstIsAlreadySpace = glyphs[0].Unicode == " ";
            if (!firstIsAlreadySpace)
            {
                DisplayListGlyph? leading = MaybeBuildLeadingSpace(s, widths);
                if (leading is not null)
                {
                    glyphs.Insert(0, leading.Value);
                }
            }

            AffineMatrix combined = RiseMatrix(s).Multiply(s.TextMatrix).Multiply(s.Ctm);
            AddText(new TextOp
            {
                BlendMode = _stack.Current.BlendMode,
                SoftMask = _stack.Current.SoftMask,
                FontKey = s.FontKey,
                BaseFont = s.BaseFont ?? "Helvetica",
                Font = s.Font,
                FontSize = s.FontSize,
                Glyphs = glyphs,
                Transform = combined,
                Ctm = s.Ctm,
                RenderingMode = s.RenderingMode,
                FillColor = s.FillColor,
                StrokeColor = s.StrokeColor,
                Style = s.Style,
                FillOpacity = s.FillAlpha,
                StrokeOpacity = s.StrokeAlpha,
                HorizontalScaling = s.HorizontalScaling / 100.0,
                Stroke = StrokesText(s.RenderingMode) ? StrokeStyleOf(s) : null,
            });

            // Advance text matrix by the total advance of this run.
            AffineMatrix step = new(1, 0, 0, 1, xAdvance, 0);
            s.TextMatrix = step.Multiply(s.TextMatrix);

            // v2.1.2 (Bug 2): record the end position so we can detect a gap
            // before the next emit on the same line. Also record whether this
            // run ended with a space — used to suppress double-space insertion
            // ("Current  Job") on the next run.
            _hasPrevRunOnLine = true;
            _prevRunEndX = s.TextMatrix.E;
            _prevRunEndY = s.TextMatrix.F;
            _prevRunEndedWithSpace = glyphs[glyphs.Count - 1].Unicode == " ";
        }

        /// <summary>
        /// v2.1.3 — TJ-array handler with sub-space-width kerning fold.
        /// </summary>
        /// <remarks>
        /// <para>
        /// PDF §9.4.3: a TJ array alternates between string literals (which
        /// show glyphs) and numeric kerns (which translate the text matrix
        /// horizontally). Word emits TJ arrays where one logical word becomes
        /// many tiny string literals separated by sub-point typographic kerns
        /// like <c>-8</c> or <c>-6</c>. Treating every literal as its own
        /// <see cref="TextOp"/> means downstream renderers see word fragments
        /// at independent anchor positions, and when the SVG renderer trusts
        /// an embedded font's hmtx instead of PDF <c>/Widths</c>, the
        /// fragment anchors and the font's glyph extents disagree by a
        /// fraction of an em — producing visible intra-word gaps.
        /// </para>
        /// <para>
        /// The fold buffers consecutive same-state string literals into a
        /// single <see cref="TextOp"/>. Small kerns (below
        /// <see cref="GapToleranceFraction"/> of the space width) are absorbed
        /// into the running cursor position so per-glyph X offsets within
        /// the fold include them; the renderer is then free to honour or
        /// ignore those offsets depending on whether the font is embedded.
        /// Large kerns flush the fold and start a fresh <see cref="TextOp"/>
        /// after the kern, so real word spaces remain encoded as TextOp
        /// boundaries.
        /// </para>
        /// </remarks>
        private void EmitTJ(IReadOnlyList<TextArrayElement> elements, BuilderState s)
        {
            if (s.FontKey is null) { return; }

            FontWidths widths = GetWidths(s.FontKey);
            bool composite = _compositeByKey.GetValueOrDefault(s.FontKey, false);
            int codeStep = composite ? 2 : 1;

            // Break-the-fold threshold: a kern whose magnitude exceeds this
            // many user-space points starts a new TextOp after the kern.
            // Mirrors the word-boundary heuristic in MaybeBuildLeadingSpace.
            double spaceWidth1000 = widths.GetWidth(0x20);
            double spaceWidthPoints = spaceWidth1000 > 0
                ? (spaceWidth1000 / 1000.0) * s.FontSize
                : 0.25 * s.FontSize;
            spaceWidthPoints *= s.HorizontalScaling / 100.0;
            double breakThreshold = spaceWidthPoints * GapToleranceFraction;

            // Pending fold state.
            List<DisplayListGlyph> pending = new();
            AffineMatrix pendingTransform = AffineMatrix.Identity;
            double cursorX = 0;

            for (int idx = 0; idx < elements.Count; idx++)
            {
                TextArrayElement element = elements[idx];
                if (element.IsText)
                {
                    byte[] bytes = element.Text!;
                    if (bytes.Length == 0) { continue; }

                    bool startingNewFold = pending.Count == 0;
                    if (startingNewFold)
                    {
                        pendingTransform = RiseMatrix(s).Multiply(s.TextMatrix).Multiply(s.Ctm);
                        cursorX = 0;
                    }

                    // Decode glyphs and accumulate into the pending fold.
                    List<DisplayListGlyph> decoded = new();
                    foreach ((int code, int glyphCode, int i, int codeLength) in Codes(bytes, codeStep, composite, s.FontKey))
                    {
                        string unicode = DecodeSingleCode(bytes, i, codeLength, s.FontKey);
                        double rawWidth = widths.GetWidth(glyphCode);
                        double advance = (rawWidth / 1000.0) * s.FontSize
                                         + s.CharSpacing
                                         + (unicode == " " ? s.WordSpacing : 0.0);
                        advance *= s.HorizontalScaling / 100.0;

                        decoded.Add(new DisplayListGlyph(
                            GlyphId: glyphCode,
                            Unicode: unicode,
                            X: cursorX,
                            Y: 0,
                            Advance: advance)
                        {
                            Code = code,
                            CodeLength = codeLength,
                        });
                        cursorX += advance;
                    }

                    // On a fold START, optionally prepend a synthetic leading
                    // space for text-extraction word boundaries. The same
                    // logic as EmitText's leading-space prepend, but applied
                    // exactly once per fold rather than once per literal.
                    if (startingNewFold && decoded.Count > 0)
                    {
                        bool firstIsAlreadySpace = decoded[0].Unicode == " ";
                        if (!firstIsAlreadySpace)
                        {
                            DisplayListGlyph? leading = MaybeBuildLeadingSpace(s, widths);
                            if (leading is not null)
                            {
                                pending.Add(leading.Value);
                            }
                        }
                    }

                    pending.AddRange(decoded);
                }
                else
                {
                    double n = element.Adjustment;
                    // Negative n shifts text forward (right) in LTR per §9.4.3.
                    double tx = -(n / 1000.0) * s.FontSize * (s.HorizontalScaling / 100.0);

                    // v2.1.3 — lookahead: if this kern is immediately followed
                    // by a string literal whose first character is " ", treat
                    // the kern as small regardless of magnitude. Word emits
                    // a large positive shift before the space glyph to widen
                    // inter-word gaps; combined with the explicit space char
                    // that follows, the visible word break is doubled. By
                    // absorbing the kern, the embedded font's own space-glyph
                    // advance alone provides the visible word break. Without
                    // this rule the kern would flush the fold and produce
                    // either a missing space (when the snap shrink fires and
                    // over-corrects) or a too-wide space (when it doesn't).
                    bool nextIsLeadingSpace = false;
                    if (idx + 1 < elements.Count && elements[idx + 1].IsText)
                    {
                        byte[] nextBytes = elements[idx + 1].Text!;
                        if (nextBytes.Length >= codeStep)
                        {
                            string firstUnicode = DecodeSingleCode(
                                nextBytes, 0, codeStep, s.FontKey);
                            nextIsLeadingSpace = firstUnicode == " ";
                        }
                    }

                    if (pending.Count == 0)
                    {
                        // No fold in progress — apply kern directly to text
                        // matrix, matching the pre-fold behaviour for leading
                        // or post-flush kerns.
                        AffineMatrix step = new(1, 0, 0, 1, tx, 0);
                        s.TextMatrix = step.Multiply(s.TextMatrix);
                    }
                    else if (Math.Abs(tx) >= breakThreshold && !nextIsLeadingSpace)
                    {
                        // Large kern that's NOT Word's kern-before-space
                        // idiom: flush, apply the kern, start a new fold.
                        FlushFold(pending, pendingTransform, cursorX, s);
                        pending = new List<DisplayListGlyph>();
                        AffineMatrix step = new(1, 0, 0, 1, tx, 0);
                        s.TextMatrix = step.Multiply(s.TextMatrix);
                        cursorX = 0;
                    }
                    else
                    {
                        // Small kern, or kern-before-space: absorb into
                        // the cursor so the following glyph(s) sit at the
                        // kerned position within the same fold.
                        cursorX += tx;
                    }
                }
            }

            // Final flush at end of TJ. If pending is empty, any trailing
            // kerns have already been applied directly to the text matrix.
            if (pending.Count > 0)
            {
                FlushFold(pending, pendingTransform, cursorX, s);
            }
        }

        /// <summary>
        /// v2.1.3 — emit a folded TextOp and update gap-tracking state.
        /// Advances <see cref="BuilderState.TextMatrix"/> by
        /// <paramref name="cursorX"/> (the total run width including any
        /// absorbed small kerns).
        /// </summary>
        private void FlushFold(List<DisplayListGlyph> pending,
            AffineMatrix transform, double cursorX, BuilderState s)
        {
            if (pending.Count == 0) { return; }

            AddText(new TextOp
            {
                BlendMode = _stack.Current.BlendMode,
                SoftMask = _stack.Current.SoftMask,
                FontKey = s.FontKey!,
                BaseFont = s.BaseFont ?? "Helvetica",
                Font = s.Font,
                FontSize = s.FontSize,
                Glyphs = pending,
                Transform = transform,
                Ctm = s.Ctm,
                RenderingMode = s.RenderingMode,
                FillColor = s.FillColor,
                StrokeColor = s.StrokeColor,
                Style = s.Style,
                FillOpacity = s.FillAlpha,
                StrokeOpacity = s.StrokeAlpha,
                HorizontalScaling = s.HorizontalScaling / 100.0,
                Stroke = StrokesText(s.RenderingMode) ? StrokeStyleOf(s) : null,
            });

            AffineMatrix step = new(1, 0, 0, 1, cursorX, 0);
            s.TextMatrix = step.Multiply(s.TextMatrix);

            _hasPrevRunOnLine = true;
            _prevRunEndX = s.TextMatrix.E;
            _prevRunEndY = s.TextMatrix.F;
            _prevRunEndedWithSpace = pending[pending.Count - 1].Unicode == " ";
        }

        // A string's codes: one byte each for a simple font; for a Type 0
        // font two-byte codes that are CIDs (Identity, an embedded CMap), or
        // since 3.35.0 (E1) the codes of its predefined CMap with their CIDs.
        // Each is (code, CID or code, start, length).
        private IEnumerable<(int Code, int GlyphCode, int Start, int Length)> Codes(byte[] bytes, int codeStep, bool composite, string fontKey)
        {
            Chuvadi.Pdf.Fonts.PredefinedCMap? cmap = composite ? EncodingCMap(fontKey) : null;
            if (cmap is null || cmap.Name.StartsWith("Identity-", StringComparison.Ordinal))
            {
                for (int i = 0; i + codeStep <= bytes.Length; i += codeStep)
                {
                    int code = composite ? ((bytes[i] << 8) | bytes[i + 1]) : bytes[i];
                    yield return (code, code, i, codeStep);
                }

                yield break;
            }

            int at = 0;
            while (at < bytes.Length)
            {
                int length = cmap.Next(bytes.AsSpan(at), out int code, out int cid);
                yield return (code, cid, at, length);
                at += length;
            }
        }

        // 3.35.0 (E2): vertical writing (a -V CMap). Each glyph is its own
        // text op, placed at the text origin less its position vector
        // (§9.7.4.3, /W2 /DW2), so every output draws it where it belongs;
        // the text then moves down by the glyph's vertical advance.
        private void EmitVerticalText(byte[] bytes, BuilderState s)
        {
            string fontKey = s.FontKey!;
            FontWidths widths = GetWidths(fontKey);
            foreach ((int code, int cid, int start, int length) in Codes(bytes, 2, true, fontKey))
            {
                string unicode = DecodeSingleCode(bytes, start, length, fontKey);
                (double w1, double vx, double vy) = VerticalMetrics(fontKey, cid, widths.GetWidth(cid));
                AffineMatrix origin = new AffineMatrix(1, 0, 0, 1, -vx / 1000.0 * s.FontSize, -vy / 1000.0 * s.FontSize);
                AffineMatrix combined = origin.Multiply(RiseMatrix(s)).Multiply(s.TextMatrix).Multiply(s.Ctm);
                double ty = (w1 / 1000.0 * s.FontSize) + s.CharSpacing + (length == 1 && code == 32 ? s.WordSpacing : 0.0);
                AddText(new TextOp
                {
                    BlendMode = _stack.Current.BlendMode,
                    SoftMask = _stack.Current.SoftMask,
                    FontKey = fontKey,
                    BaseFont = s.BaseFont ?? "Helvetica",
                    Font = s.Font,
                    FontSize = s.FontSize,
                    Glyphs = new[]
                    {
                        new DisplayListGlyph(GlyphId: cid, Unicode: unicode, X: 0, Y: 0, Advance: Math.Abs(ty))
                        {
                            Code = code,
                            CodeLength = length,
                        },
                    },
                    Transform = combined,
                    Ctm = s.Ctm,
                    RenderingMode = s.RenderingMode,
                    FillColor = s.FillColor,
                    StrokeColor = s.StrokeColor,
                    Style = s.Style,
                    FillOpacity = s.FillAlpha,
                    StrokeOpacity = s.StrokeAlpha,
                    HorizontalScaling = s.HorizontalScaling / 100.0,
                    Stroke = StrokesText(s.RenderingMode) ? StrokeStyleOf(s) : null,
                });
                s.TextMatrix = new AffineMatrix(1, 0, 0, 1, 0, ty).Multiply(s.TextMatrix);
            }

            _hasPrevRunOnLine = false;
        }

        // A CID's vertical metrics (§9.7.4.3): (w1, vx, vy) from the
        // descendant font's /W2, else /DW2 (default [880 -1000]) with vx half
        // the horizontal width.
        private (double W1, double Vx, double Vy) VerticalMetrics(string fontKey, int cid, double horizontalWidth)
        {
            if (!_verticalByKey.TryGetValue(fontKey, out (Dictionary<int, (double, double, double)> Map, double Vy, double W1) table))
            {
                Dictionary<int, (double, double, double)> map = new Dictionary<int, (double, double, double)>();
                double dvy = 880;
                double dw1 = -1000;
                if (ResolveFontDict(fontKey) is PdfDictionary font
                    && font.TryGetValue(PdfName.Intern("DescendantFonts"), out PdfPrimitive? dfs)
                    && _doc.Objects.Resolve(dfs) is PdfArray { Count: > 0 } descendants
                    && _doc.Objects.Resolve(descendants[0]) is PdfDictionary cidFont)
                {
                    if (cidFont.TryGetValue(PdfName.Intern("DW2"), out PdfPrimitive? dw2Value)
                        && _doc.Objects.Resolve(dw2Value) is PdfArray { Count: >= 2 } dw2)
                    {
                        dvy = NumberOf(_doc.Objects.Resolve(dw2[0]));
                        dw1 = NumberOf(_doc.Objects.Resolve(dw2[1]));
                    }

                    if (cidFont.TryGetValue(PdfName.Intern("W2"), out PdfPrimitive? w2Value)
                        && _doc.Objects.Resolve(w2Value) is PdfArray w2)
                    {
                        int i = 0;
                        while (i + 1 < w2.Count && _doc.Objects.Resolve(w2[i]) is PdfInteger first)
                        {
                            PdfPrimitive next = _doc.Objects.Resolve(w2[i + 1]);
                            if (next is PdfArray list)
                            {
                                for (int k = 0; k + 2 < list.Count; k += 3)
                                {
                                    map[first.Value + (k / 3)] = (NumberOf(_doc.Objects.Resolve(list[k])), NumberOf(_doc.Objects.Resolve(list[k + 1])), NumberOf(_doc.Objects.Resolve(list[k + 2])));
                                }

                                i += 2;
                            }
                            else if (next is PdfInteger last && i + 4 < w2.Count)
                            {
                                (double, double, double) value = (NumberOf(_doc.Objects.Resolve(w2[i + 2])), NumberOf(_doc.Objects.Resolve(w2[i + 3])), NumberOf(_doc.Objects.Resolve(w2[i + 4])));
                                for (int c = first.Value; c <= last.Value && c - first.Value < 65536; c++)
                                {
                                    map[c] = value;
                                }

                                i += 5;
                            }
                            else
                            {
                                break;
                            }
                        }
                    }
                }

                table = (map, dvy, dw1);
                _verticalByKey[fontKey] = table;
            }

            return table.Map.TryGetValue(cid, out (double W1, double Vx, double Vy) entry)
                ? entry
                : (table.W1, horizontalWidth / 2.0, table.Vy);
        }

        private readonly Dictionary<string, (Dictionary<int, (double, double, double)> Map, double Vy, double W1)> _verticalByKey =
            new Dictionary<string, (Dictionary<int, (double, double, double)> Map, double Vy, double W1)>(StringComparer.Ordinal);

        private Chuvadi.Pdf.Fonts.PredefinedCMap? EncodingCMap(string fontKey)
        {
            if (_encodingCMapByKey.TryGetValue(fontKey, out Chuvadi.Pdf.Fonts.PredefinedCMap? cached))
            {
                return cached;
            }

            Chuvadi.Pdf.Fonts.PredefinedCMap? cmap = ResolveFontDict(fontKey) is PdfDictionary font
                && font.TryGetValue(PdfName.Intern("Encoding"), out PdfPrimitive? encoding)
                && _doc.Objects.Resolve(encoding) is PdfName name
                    ? Chuvadi.Pdf.Fonts.PredefinedCMap.Get(name.Value)
                    : null;
            _encodingCMapByKey[fontKey] = cmap;
            return cmap;
        }

        private readonly Dictionary<string, Chuvadi.Pdf.Fonts.PredefinedCMap?> _encodingCMapByKey = new Dictionary<string, Chuvadi.Pdf.Fonts.PredefinedCMap?>(StringComparer.Ordinal);

        // Whether the font writes vertically (3.37.0, D-496 N-1a): a predefined
        // vertical /Encoding CMap (Identity-V, UniJIS-UTF16-V and so on), OR an
        // EMBEDDED CMap stream whose /WMode is 1. EncodingCMap only recognises
        // the predefined case (a /Encoding name resolves to a PdfName); an
        // embedded CMap stream resolves to a PdfStream and was missed, so the
        // display list — and the RedactionVerifier that walks it — laid a
        // vertical embedded-CMap run out horizontally, marched the surviving
        // glyphs clear of the redaction box, and reported a real leak as clean.
        // The embedded case is detected through the Fonts-layer PdfFont, whose
        // IsVertical consults the embedded CMap's /WMode (D-496 N-1a).
        private bool IsVerticalFont(string fontKey)
        {
            if (_verticalFontByKey.TryGetValue(fontKey, out bool cached))
            {
                return cached;
            }

            bool vertical = EncodingCMap(fontKey) is { IsVertical: true };
            if (!vertical && ResolveFontDict(fontKey) is PdfDictionary font)
            {
                try
                {
                    vertical = GetOrBuildPdfFont(fontKey, font).IsVertical;
                }
                catch (System.Exception ex) when (!Chuvadi.Pdf.Primitives.PdfWorkScope.IsAbort(ex))
                {
                    vertical = false;
                }
            }

            _verticalFontByKey[fontKey] = vertical;
            return vertical;
        }

        private readonly Dictionary<string, bool> _verticalFontByKey = new Dictionary<string, bool>(StringComparer.Ordinal);

        private FontWidths GetWidths(string fontKey)
        {
            if (_widthsByKey.TryGetValue(fontKey, out FontWidths? cached)) { return cached; }
            PdfDictionary? fontDict = ResolveFontDict(fontKey);
            if (fontDict is null)
            {
                FontWidths fallback = FontWidthsFallback();
                _widthsByKey[fontKey] = fallback;
                _compositeByKey[fontKey] = false;
                return fallback;
            }
            FontWidths fw = FontWidths.FromDictionary(fontDict, _doc.Objects);
            // Enable Standard 14 fallback if BaseFont is one of them — many PDFs
            // (and Chuvadi's Authoring module) omit /Widths for Standard 14 fonts.
            string? baseFont = ResolveBaseFont(fontKey);
            if (baseFont is not null) { fw.EnableStandard14Fallback(baseFont); }
            _widthsByKey[fontKey] = fw;
            _compositeByKey[fontKey] = fw.IsComposite;
            return fw;
        }

        private PdfDictionary? ResolveFontDict(string fontKey)
        {
            if (_fontDictsByKey.TryGetValue(fontKey, out PdfDictionary? cached))
            {
                return cached;
            }
            if (_resources is null) { return null; }
            if (!_resources.TryGetValue(PdfName.Intern("Font"), out PdfPrimitive? fonts))
            {
                return null;
            }
            PdfDictionary? fd = _doc.Objects.ResolveAs<PdfDictionary>(fonts);
            if (fd is null) { return null; }
            if (!fd.TryGetValue(PdfName.Intern(fontKey), out PdfPrimitive? fv)) { return null; }
            PdfDictionary? resolved = _doc.Objects.ResolveAs<PdfDictionary>(fv);
            if (resolved is not null)
            {
                _fontDictsByKey[fontKey] = resolved;
            }
            return resolved;
        }

        // Resolve (and cache) the presentation style for a font resource key,
        // combining the base name with the FontDescriptor /Flags, /ItalicAngle,
        // and /StemV when present.
        private FontStyle ResolveFontStyle(string fontKey, string? baseFont)
        {
            if (_styleByKey.TryGetValue(fontKey, out FontStyle cached))
            {
                return cached;
            }

            int? flags = null;
            double? italicAngle = null;
            int? stemV = null;

            PdfDictionary? font = ResolveFontDict(fontKey);
            PdfDictionary? descriptor = font is null ? null : ResolveFontDescriptor(font);
            if (descriptor is not null)
            {
                if (descriptor.TryGetValue(PdfName.Intern("Flags"), out PdfPrimitive? fv)
                    && _doc.Objects.Resolve(fv) is PdfInteger fi)
                {
                    flags = fi.Value;
                }

                if (descriptor.TryGetValue(PdfName.Intern("ItalicAngle"), out PdfPrimitive? iv))
                {
                    italicAngle = AsDouble(_doc.Objects.Resolve(iv));
                }

                if (descriptor.TryGetValue(PdfName.Intern("StemV"), out PdfPrimitive? sv)
                    && AsDouble(_doc.Objects.Resolve(sv)) is double stem)
                {
                    stemV = (int)stem;
                }
            }

            FontStyle style = FontStyleClassifier.Classify(baseFont ?? string.Empty, flags, italicAngle, stemV);
            _styleByKey[fontKey] = style;
            return style;
        }

        private PdfDictionary? ResolveFontDescriptor(PdfDictionary font)
        {
            // Type0 fonts carry the descriptor on their descendant CIDFont.
            if (font.TryGetValue(PdfName.Intern("Subtype"), out PdfPrimitive? st)
                && st is PdfName stn && stn.Value == "Type0"
                && font.TryGetValue(PdfName.Intern("DescendantFonts"), out PdfPrimitive? dfv)
                && _doc.Objects.ResolveAs<PdfArray>(dfv) is PdfArray descendants
                && descendants.Count > 0
                && _doc.Objects.ResolveAs<PdfDictionary>(descendants[0]) is PdfDictionary cidFont)
            {
                font = cidFont;
            }

            return font.TryGetValue(PdfName.Intern("FontDescriptor"), out PdfPrimitive? fdv)
                ? _doc.Objects.ResolveAs<PdfDictionary>(fdv)
                : null;
        }

        private static double? AsDouble(PdfPrimitive? primitive) => primitive switch
        {
            PdfInteger i => i.Value,
            PdfReal r => r.Value,
            _ => null,
        };

        private static FontWidths FontWidthsFallback()
        {
            // Build a stub FontWidths via reflection-free constructor proxy:
            // a synthetic font dict with no /Widths gives the default 500 width.
            PdfDictionary empty = new();
            return FontWidths.FromDictionary(empty, NullResolver.Instance);
        }

        private string DecodeSingleCode(byte[] bytes, int offset, int codeStep, string fontKey)
        {
            // Decode just the bytes [offset, offset+codeStep) through PdfFont.
            byte[] slice = new byte[codeStep];
            System.Array.Copy(bytes, offset, slice, 0, codeStep);
            return DecodeText(slice, fontKey);
        }

        // Follow-up item 2: build the PdfFont for a resource key once and reuse
        // it on subsequent character decodes. The five resolution guards and
        // their diagnostics remain inline in DecodeText; only the expensive
        // PdfFont.FromDictionary (ToUnicode CMap parse) is memoised here. A
        // throw propagates intentionally — DecodeText's try/catch around the
        // call records the diagnostic and falls back to Latin-1.
        private PdfFont GetOrBuildPdfFont(string fontKey, PdfDictionary font)
        {
            if (_pdfFontByKey.TryGetValue(fontKey, out PdfFont? cached))
            {
                return cached;
            }
            PdfFont pf = PdfFont.FromDictionary(font, _doc.Objects);
            _pdfFontByKey[fontKey] = pf;
            return pf;
        }

        private string DecodeText(byte[] bytes, string fontKey)
        {
            // 3.31 (O9): a key SetFont registered for the current resources
            // ("F1", or "F1#2" for a second font under that name).
            if (_fontDictsByKey.TryGetValue(fontKey, out PdfDictionary? registered))
            {
                try
                {
                    return GetOrBuildPdfFont(fontKey, registered).Decode(bytes);
                }
                catch (Exception ex) when (!Chuvadi.Pdf.Primitives.PdfWorkScope.IsAbort(ex))
                {
                    AddDiagnostic(DiagnosticKind.DecodeFallback,
                        $"Font '{fontKey}' could not be resolved: PdfFont.FromDictionary threw {ex.GetType().Name}: {ex.Message}. Falling back to Latin-1 decoding.");
                    return TryLatin(bytes);
                }
            }

            if (_resources is null)
            {
                AddDiagnostic(DiagnosticKind.DecodeFallback,
                    $"Font '{fontKey}' could not be resolved: page has no /Resources. Falling back to Latin-1 decoding.");
                return TryLatin(bytes);
            }
            if (!_resources.TryGetValue(PdfName.Intern("Font"), out PdfPrimitive? fonts))
            {
                AddDiagnostic(DiagnosticKind.DecodeFallback,
                    $"Font '{fontKey}' could not be resolved: /Resources has no /Font entry. Falling back to Latin-1 decoding.");
                return TryLatin(bytes);
            }
            PdfDictionary? fd = _doc.Objects.ResolveAs<PdfDictionary>(fonts);
            if (fd is null)
            {
                AddDiagnostic(DiagnosticKind.DecodeFallback,
                    $"Font '{fontKey}' could not be resolved: /Resources/Font reference did not resolve to a dictionary. Falling back to Latin-1 decoding.");
                return TryLatin(bytes);
            }
            if (!fd.TryGetValue(PdfName.Intern(fontKey), out PdfPrimitive? fv))
            {
                AddDiagnostic(DiagnosticKind.DecodeFallback,
                    $"Font '{fontKey}' could not be resolved: /Font sub-dictionary has no entry for this key. Falling back to Latin-1 decoding.");
                return TryLatin(bytes);
            }
            PdfDictionary? font = _doc.Objects.ResolveAs<PdfDictionary>(fv);
            if (font is null)
            {
                AddDiagnostic(DiagnosticKind.DecodeFallback,
                    $"Font '{fontKey}' could not be resolved: the font reference did not resolve to a dictionary. Falling back to Latin-1 decoding.");
                return TryLatin(bytes);
            }
            try
            {
                PdfFont pf = GetOrBuildPdfFont(fontKey, font);
                return pf.Decode(bytes);
            }
            catch (Exception ex) when (!Chuvadi.Pdf.Primitives.PdfWorkScope.IsAbort(ex))
            {
                AddDiagnostic(DiagnosticKind.DecodeFallback,
                    $"Font '{fontKey}' could not be resolved: PdfFont.FromDictionary threw {ex.GetType().Name}: {ex.Message}. Falling back to Latin-1 decoding.");
                return TryLatin(bytes);
            }
        }

        // v2.1.8: record a graceful-degradation event for downstream consumers.
        // Dedupes by (kind, message) so a per-character DecodeText fallback
        // emits one diagnostic per page, not one per glyph.
        private void AddDiagnostic(DiagnosticKind kind, string message)
        {
            if (_diagnosticKeys.Add((kind, message)))
            {
                _diagnostics.Add(new RenderingDiagnostic(kind, message));
            }
        }

        private static string TryLatin(byte[] bytes)
            => System.Text.Encoding.Latin1.GetString(bytes);

        private string? ResolveBaseFont(string fontKey)
        {
            // 3.31 (O9): a registered key ("F1#2") names its own font dictionary.
            if (_fontDictsByKey.TryGetValue(fontKey, out PdfDictionary? registered))
            {
                return registered.TryGetValue(PdfName.Intern("BaseFont"), out PdfPrimitive? rb) && rb is PdfName rn
                    ? (rn.Value.IndexOf('+') is int p && p >= 0 && p < rn.Value.Length - 1 ? rn.Value[(p + 1)..] : rn.Value)
                    : null;
            }

            if (_resources is null) { return null; }
            if (!_resources.TryGetValue(PdfName.Intern("Font"), out PdfPrimitive? fonts))
            {
                return null;
            }
            PdfDictionary? fd = _doc.Objects.ResolveAs<PdfDictionary>(fonts);
            if (fd is null) { return null; }
            if (!fd.TryGetValue(PdfName.Intern(fontKey), out PdfPrimitive? fv)) { return null; }
            PdfDictionary? font = _doc.Objects.ResolveAs<PdfDictionary>(fv);
            if (font is null) { return null; }
            if (font.TryGetValue(PdfName.Intern("BaseFont"), out PdfPrimitive? bv)
                && bv is PdfName bn)
            {
                string s = bn.Value;
                int plus = s.IndexOf('+');
                if (plus >= 0 && plus < s.Length - 1) { return s[(plus + 1)..]; }
                return s;
            }
            return null;
        }

        // Renders a form XObject by walking its content stream through this
        // builder with the form's /Matrix concatenated onto the CTM and its
        // own /Resources in scope (falling back to the page's when absent).
        // A depth guard stops cyclic references from recursing without bound.
        private void EmitFormXObject(PdfStream formStream)
        {
            if (_formDepth >= MaxFormDepth)
            {
                // H-9 (D-495): a form nested past the limit is not drawn; warn
                // rather than drop it silently, as the raster sink already does.
                // The SVG, text, text-run and search sinks all read this builder.
                if (_doc.Objects.OnWarning is Action<PdfWarning> warn && _warned.Add("form depth"))
                {
                    warn(new PdfWarning(
                        PdfWarningKind.ContentOperatorSkipped,
                        _pageNumber,
                        "form XObject",
                        "a form XObject nested deeper than " + MaxFormDepth.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + " levels is not drawn."));
                }

                return;
            }

            if (IsHiddenByEntry(formStream.Dictionary)) { return; }

            byte[] formContent;
            try
            {
                formContent = ContentStreamLoader.Decode(formStream);
            }
            catch (Exception ex) when (!Chuvadi.Pdf.Primitives.PdfWorkScope.IsAbort(ex))
            {
                // H-10 (D-490): a form whose content stream cannot be decoded is
                // dropped, but no longer silently — the SVG and text sinks (which
                // read this builder) now report it, as the raster sink already did.
                if (_doc.Objects.OnWarning is Action<PdfWarning> warn && _warned.Add("form damaged"))
                {
                    warn(new PdfWarning(
                        PdfWarningKind.StreamDamaged,
                        _pageNumber,
                        "form XObject",
                        "a form XObject's content stream could not be decoded (" + ex.Message + "); the form is not drawn."));
                }

                return;
            }

            if (formContent.Length == 0) { return; }

            double a = 1.0, b = 0.0, c = 0.0, d = 1.0, e = 0.0, f = 0.0;
            if (formStream.Dictionary.TryGetValue(PdfName.Intern("Matrix"), out PdfPrimitive? mp)
                && _doc.Objects.ResolveAs<PdfArray>(mp) is PdfArray arr && arr.Count >= 6)
            {
                a = NumberOf(arr[0]);
                b = NumberOf(arr[1]);
                c = NumberOf(arr[2]);
                d = NumberOf(arr[3]);
                e = NumberOf(arr[4]);
                f = NumberOf(arr[5]);
            }

            PdfDictionary? formResources = _resources;
            if (formStream.Dictionary.TryGetValue(PdfName.Intern("Resources"), out PdfPrimitive? rp)
                && _doc.Objects.ResolveAs<PdfDictionary>(rp) is PdfDictionary resolved)
            {
                formResources = resolved;
            }

            PdfDictionary? savedResources = _resources;
            AffineMatrix savedPatternBase = _patternBaseCtm;
            SaveState();
            ConcatMatrix(a, b, c, d, e, f);
            _patternBaseCtm = _stack.Current.Ctm;
            _resources = formResources;
            int[] savedGroupIds = _currentGroupIds;
            bool isGroup = BeginTransparencyGroup(formStream);
            _formDepth++;

            // Marked content begins and ends in one content stream (§14.6.1), so
            // an unbalanced form cannot end or extend its page's /ActualText.
            Stack<ActualTextSpan?> savedActualTexts = _actualTexts;
            ActualTextSpan? savedActualText = _currentActualText;
            _actualTexts = new Stack<ActualTextSpan?>();
            ContentStreamWalker.Walk(formContent, this);
            _actualTexts = savedActualTexts;
            _currentActualText = savedActualText;
            _formDepth--;
            if (isGroup)
            {
                _openGroups.RemoveAt(_openGroups.Count - 1);
            }

            _currentGroupIds = savedGroupIds;
            _resources = savedResources;
            _patternBaseCtm = savedPatternBase;
            RestoreState();
        }

        // 3.31 (Print item i, D-173): a form XObject with /Group /S
        // /Transparency starts a group: its table entry takes the /I, /K and
        // /CS entries, the transformed /BBox, and the opacity, blend mode and
        // soft mask in effect inside the parent group; inside the group those
        // start again at their defaults. Called after the form's /Matrix is
        // applied.
        private bool BeginTransparencyGroup(PdfStream formStream)
        {
            PdfDictionary form = formStream.Dictionary;
            if (!form.TryGetValue(PdfName.Intern("Group"), out PdfPrimitive? gp)
                || _doc.Objects.ResolveAs<PdfDictionary>(gp ?? PdfNull.Value) is not PdfDictionary group
                || _doc.Objects.ResolveAs<PdfName>(group.TryGetValue(PdfName.Intern("S"), out PdfPrimitive? sp) ? sp ?? PdfNull.Value : PdfNull.Value)?.Value != "Transparency")
            {
                return false;
            }

            bool Flag(string key) => group.TryGetValue(PdfName.Intern(key), out PdfPrimitive? v) && _doc.Objects.Resolve(v ?? PdfNull.Value) is PdfBoolean { Value: true };
            PdfPrimitive cs = group.TryGetValue(PdfName.Intern("CS"), out PdfPrimitive? c) ? _doc.Objects.Resolve(c ?? PdfNull.Value) : PdfNull.Value;
            string? colorSpace = cs switch
            {
                PdfName n => n.Value,
                PdfArray { Count: > 0 } arr when _doc.Objects.Resolve(arr[0]) is PdfName first => first.Value,
                _ => null,
            };
            BuilderState s = _stack.Current;
            int id = _groups.Count + 1;
            _groups.Add(new TransparencyGroup
            {
                Id = id,
                ParentId = _openGroups.Count > 0 ? _openGroups[^1] : null,
                Depth = _openGroups.Count + 1,
                Isolated = Flag("I"),
                Knockout = Flag("K"),
                ColorSpace = colorSpace,
                Box = TransformedBox(form, s.Ctm),
                Matrix = s.Ctm,
                Opacity = s.LocalFillAlpha,
                StrokeOpacity = s.LocalStrokeAlpha,
                BlendMode = s.LocalBlendMode,
                SoftMask = s.LocalSoftMask,
                Form = formStream,
            });
            _openGroups.Add(id);
            _currentGroupIds = _openGroups.ToArray();
            s.LocalFillAlpha = 1.0;
            s.LocalStrokeAlpha = 1.0;
            s.LocalBlendMode = PdfBlendMode.Normal;
            s.LocalSoftMask = null;
            return true;
        }

        private PdfRectangle TransformedBox(PdfDictionary form, AffineMatrix ctm)
        {
            if (_doc.Objects.ResolveAs<PdfArray>(form.TryGetValue(PdfName.Intern("BBox"), out PdfPrimitive? bp) ? bp ?? PdfNull.Value : PdfNull.Value) is not PdfArray { Count: >= 4 } bb)
            {
                return default;
            }

            double x0 = NumberOf(bb[0]);
            double y0 = NumberOf(bb[1]);
            double x1 = NumberOf(bb[2]);
            double y1 = NumberOf(bb[3]);
            (double X, double Y)[] corners = { ctm.Apply(x0, y0), ctm.Apply(x1, y0), ctm.Apply(x0, y1), ctm.Apply(x1, y1) };
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            foreach ((double x, double y) in corners)
            {
                minX = Math.Min(minX, x);
                minY = Math.Min(minY, y);
                maxX = Math.Max(maxX, x);
                maxY = Math.Max(maxY, y);
            }

            return new PdfRectangle(minX, minY, maxX, maxY);
        }

        private void EmitXObject(string name, BuilderState s)
        {
            if (_resources is null) { return; }
            if (!_resources.TryGetValue(PdfName.Intern("XObject"), out PdfPrimitive? xv))
            {
                return;
            }
            PdfDictionary? xobjects = _doc.Objects.ResolveAs<PdfDictionary>(xv);
            if (xobjects is null) { return; }
            if (!xobjects.TryGetValue(PdfName.Intern(name), out PdfPrimitive? imgRef)) { return; }
            if (_doc.Objects.Resolve(imgRef) is not PdfStream stream) { return; }
            if (IsHiddenByEntry(stream.Dictionary)) { return; }
            if (!stream.Dictionary.TryGetValue(PdfName.Intern("Subtype"), out PdfPrimitive? sub)
                || sub is not PdfName subName)
            {
                return;
            }

            if (subName.Value == "Form")
            {
                EmitFormXObject(stream);
                return;
            }

            if (subName.Value != "Image")
            {
                return;
            }

            EmitImage(stream, s);
        }

        /// <inheritdoc />
        public void InlineImage(PdfDictionary dictionary, byte[] data)
        {
            // 3.34.0 (Phase B N4): inline images are drawn through the image
            // XObject path. Before, they were not drawn at all.
            // ImageOp.Source stays null for an inline image, as documented.
            _drawingInlineImage = true;
            try
            {
                EmitImage(new PdfStream(WithResourceColorSpace(dictionary), data), _stack.Current);
            }
            finally
            {
                _drawingInlineImage = false;
            }
        }

        // An inline image may name its colour space in the resources'
        // /ColorSpace (§8.9.7); the named entry is put in its place.
        private PdfDictionary WithResourceColorSpace(PdfDictionary image)
        {
            if (!image.TryGetValue(PdfName.Intern("ColorSpace"), out PdfPrimitive? cs)
                || cs is not PdfName name
                || ResolvedColorSpace.Parse(name, _doc.Objects) is not null
                || _resources is null
                || !_resources.TryGetValue(PdfName.Intern("ColorSpace"), out PdfPrimitive? spacesRef)
                || _doc.Objects.ResolveAs<PdfDictionary>(spacesRef ?? PdfNull.Value) is not PdfDictionary spaces
                || !spaces.TryGetValue(name, out PdfPrimitive? entry)
                || entry is null)
            {
                return image;
            }

            PdfDictionary copy = new PdfDictionary();
            foreach (KeyValuePair<PdfName, PdfPrimitive> pair in image)
            {
                copy.Set(pair.Key, pair.Value);
            }

            copy.Set(PdfName.Intern("ColorSpace"), _doc.Objects.Resolve(entry));
            return copy;
        }

        // Expands a packed single-channel soft mask (1/2/4/16 bpc, rows
        // byte-aligned, MSB first) to one alpha byte per sample, scaled to
        // 0..255 (H-3, D-490). Null when the packed data is too short.
        private static byte[]? ExpandGrayMaskTo8(byte[] packed, int width, int height, int bpc)
        {
            int stride = bpc == 16 ? width * 2 : (((width * bpc) + 7) / 8);
            if ((long)stride * height > packed.Length)
            {
                return null;
            }

            int max = bpc == 16 ? 65535 : (1 << bpc) - 1;
            byte[] result = new byte[width * height];
            for (int y = 0; y < height; y++)
            {
                long rowBit = (long)y * stride * 8;
                for (int x = 0; x < width; x++)
                {
                    long bitPos = rowBit + ((long)x * bpc);
                    int sample;
                    if (bpc == 16)
                    {
                        int bi = (int)(bitPos >> 3);
                        sample = (bi + 1) < packed.Length ? (packed[bi] << 8) | packed[bi + 1] : 0;
                    }
                    else if (bpc == 8)
                    {
                        int bi = (int)(bitPos >> 3);
                        sample = bi < packed.Length ? packed[bi] : 0;
                    }
                    else
                    {
                        sample = 0;
                        for (int i = 0; i < bpc; i++)
                        {
                            long p = bitPos + i;
                            int byteIndex = (int)(p >> 3);
                            int bit = byteIndex < packed.Length ? (packed[byteIndex] >> (7 - (int)(p & 7))) & 1 : 0;
                            sample = (sample << 1) | bit;
                        }
                    }

                    result[(y * width) + x] = (byte)(max > 0 ? sample * 255 / max : 0);
                }
            }

            return result;
        }

        private void EmitImage(PdfStream stream, BuilderState s)
        {
            int width = IntOf(stream.Dictionary, "Width", 0);
            int height = IntOf(stream.Dictionary, "Height", 0);
            int bpc = IntOf(stream.Dictionary, "BitsPerComponent", 8);
            if (width <= 0 || height <= 0) { return; }

            // Stencil mask (/ImageMask true, PDF 32000-1:2008 §8.9.6.2): the
            // 1-bit samples select where the CURRENT FILL COLOUR paints and
            // where nothing paints. Emitted as an 8-bpc RGB image with a
            // per-pixel alpha channel so the existing RGBA machinery (the
            // /SMask path) renders it.
            if (BoolOf(stream.Dictionary, "ImageMask"))
            {
                EmitStencilImage(stream, s, width, height);
                return;
            }

            string? filterName = ExtractLastFilterName(stream.Dictionary);
            ImageFormat format;
            byte[] pixelData;
            PdfColorSpace cs = ExtractColorSpace(stream.Dictionary);

            if (filterName == "DCTDecode")
            {
                // 3.35.0 (backlog 62): the codec is the LAST filter. Filters
                // before it ([/FlateDecode /DCTDecode]) are decoded first;
                // before, such an image was taken as raw data and left out.
                format = ImageFormat.Jpeg;
                try { pixelData = CodecBytes(stream); }
                catch (Exception abortCheck) when (!Chuvadi.Pdf.Primitives.PdfWorkScope.IsAbort(abortCheck)) { return; }
            }
            else if (filterName == "JPXDecode")
            {
                // H-1 (D-490) / N-2 (D-495): a JPEG 2000 image. The shared raster
                // decoder (ImageDecoding, used by the SVG, WPF and print/vector
                // sinks) decodes it from DecodeSource. The op carries the codec
                // bytes but is tagged ImageFormat.Jpx — NOT Raw — so no sink's fast
                // path can mistake the codestream for raw samples and paint colour
                // noise (the D-490 re-issue did, because the JPX bytes were labelled
                // Raw and only short buffers were rejected).
                format = ImageFormat.Jpx;
                try { pixelData = CodecBytes(stream); }
                catch (Exception abortCheck) when (!Chuvadi.Pdf.Primitives.PdfWorkScope.IsAbort(abortCheck)) { return; }
            }
            else
            {
                format = ImageFormat.Raw;
                try { pixelData = ContentStreamLoader.Decode(stream, _doc.Objects); }
                catch (Exception abortCheck) when (!Chuvadi.Pdf.Primitives.PdfWorkScope.IsAbort(abortCheck)) { return; }
            }

            // Indexed (palette) images decode to one index byte per pixel; the
            // colour-space enum cannot represent a palette, so without expansion
            // the index bytes would be misread as direct DeviceRGB samples (a
            // third of the data the encoder expects). Expand 8-bit indices to
            // DeviceRGB here so soft-mask compositing and the SVG PNG encoder see
            // real colour. 3.32.0 (D-268): 1, 2 and 4 bits per sample too
            // (unpacked to one index per pixel first, honouring /Decode);
            // before, those images were misread. The expanded image is 8-bit.
            byte[]? indexSamples = null;
            if (format == ImageFormat.Raw && bpc is 1 or 2 or 4 or 8
                && TryExpandIndexed(stream.Dictionary, pixelData, width, height, bpc, out byte[] expandedRgb, out byte[] indices))
            {
                indexSamples = indices;
                pixelData = expandedRgb;
                cs = PdfColorSpace.DeviceRgb;
                bpc = 8;
            }

            byte[]? softMaskAlpha = null;
            int softMaskWidth = 0;
            int softMaskHeight = 0;

            // /SMask: a DeviceGray image whose samples are the base image's alpha
            // channel. 3.35.0 (backlog 62): a JPEG base carries it too (the
            // SVG and WPF outputs decode the JPEG to attach it), and a soft
            // mask stored as a JPEG is decoded; before, both were dropped.
            if ((format == ImageFormat.Raw || format == ImageFormat.Jpeg)
                && stream.Dictionary.TryGetValue(PdfName.Intern("SMask"), out PdfPrimitive? smRef)
                && _doc.Objects.Resolve(smRef) is PdfStream smStream)
            {
                int smWidth = IntOf(smStream.Dictionary, "Width", 0);
                int smHeight = IntOf(smStream.Dictionary, "Height", 0);
                int smBpc = IntOf(smStream.Dictionary, "BitsPerComponent", 8);

                if (smWidth > 0 && smHeight > 0 && smBpc is 1 or 2 or 4 or 8 or 16)
                {
                    try
                    {
                        bool smJpeg = ExtractLastFilterName(smStream.Dictionary) == "DCTDecode";
                        byte[] smPixels = smJpeg
                            ? JpegRgbSamples.Gray(CodecBytes(smStream), smWidth, smHeight) ?? Array.Empty<byte>()
                            : ContentStreamLoader.Decode(smStream, _doc.Objects);

                        // H-3 (D-490): expand a 1/2/4/16-bpc raw mask to one alpha
                        // byte per sample so the SVG/WPF fast paths carry it; a
                        // JPEG-decoded mask is already 8-bit. Before, a non-8-bpc
                        // soft mask was ignored and the image drew opaque.
                        if (!smJpeg && smBpc != 8)
                        {
                            smPixels = ExpandGrayMaskTo8(smPixels, smWidth, smHeight, smBpc) ?? Array.Empty<byte>();
                        }

                        if (smPixels.Length >= smWidth * smHeight)
                        {
                            if (IsDecodeInverted(smStream.Dictionary))
                            {
                                for (int i = 0; i < smPixels.Length; i++)
                                {
                                    smPixels[i] = (byte)(255 - smPixels[i]);
                                }
                            }

                            softMaskAlpha = smPixels;
                            softMaskWidth = smWidth;
                            softMaskHeight = smHeight;

                            // /Matte: the base image's colour samples are
                            // pre-blended (pre-multiplied) against this matte
                            // colour (PDF 32000-1:2008 §11.6.5.3). Recover the
                            // true colour c = (c' - m)/alpha + m before the
                            // straight-alpha PNG is built, or colours render
                            // wrong (washed/shifted toward the matte).
                            double[]? matte = ReadMatte(smStream.Dictionary);
                            if (matte is not null && format == ImageFormat.Raw)
                            {
                                UnpremultiplyMatte(
                                    pixelData, width, height,
                                    softMaskAlpha, smWidth, smHeight, matte);
                            }
                        }
                    }
                    catch (Exception abortCheck) when (!Chuvadi.Pdf.Primitives.PdfWorkScope.IsAbort(abortCheck))
                    {
                        softMaskAlpha = null;
                    }
                }
            }

            // /Mask (when there is no /SMask, which takes precedence): a
            // stencil image or colour-key ranges, carried as the alpha the
            // outputs already apply. 3.35.0 (backlog 60): before, the mask was
            // ignored and the whole image painted.
            if (softMaskAlpha is null
                && stream.Dictionary.TryGetValue(PdfName.Intern("Mask"), out PdfPrimitive? maskValue))
            {
                if (!ReadExplicitMask(stream.Dictionary, _doc.Objects.Resolve(maskValue), format, pixelData, indexSamples, width, height, cs,
                        out softMaskAlpha, out softMaskWidth, out softMaskHeight))
                {
                    return;
                }
            }

            double[]? decodeArray = ReadDecodeArray(stream.Dictionary);

            // N-2 (D-495): a sink may interpret PixelData as raw samples ONLY when
            // they are genuine 8-bit device samples. An Indexed image has already
            // been expanded to DeviceRGB (honouring /Decode on the indices); a
            // direct DeviceGray/RGB/CMYK image with no /Decode is raw device data.
            // Everything else — a non-device space collapsed to DeviceRgb by
            // ExtractColorSpace, a /Decode array, or a codec — must be decoded
            // through ImageDecoding, so the fast path is marked unsafe here.
            bool rawFastPathSafe = format == ImageFormat.Raw && bpc == 8
                && (indexSamples is not null
                    || (decodeArray is null && IsDirectDeviceColorSpace(stream.Dictionary)));

            Add(new ImageOp
            {
                BlendMode = _stack.Current.BlendMode,
                SoftMask = _stack.Current.SoftMask,
                PixelData = pixelData,
                IndexSamples = indexSamples,
                Format = format,
                Width = width,
                Height = height,
                BitsPerComponent = bpc,
                ColorSpace = cs,
                SoftMaskAlpha = softMaskAlpha,
                SoftMaskWidth = softMaskWidth,
                SoftMaskHeight = softMaskHeight,
                Alpha = s.FillAlpha,
                Transform = s.Ctm,
                Source = _drawingInlineImage ? null : stream,
                DecodeSource = stream,
                DecodeObjects = _doc.Objects,
                Decode = decodeArray,
                RawFastPathSafe = rawFastPathSafe,
                IccProfileStream = FindIccProfile(stream.Dictionary),
                JpegColorTransform = format == ImageFormat.Jpeg ? JpegInfo.ReadTransform(pixelData) : JpegColorTransform.None,
                JpegComponents = format == ImageFormat.Jpeg ? JpegInfo.ReadComponents(pixelData) : 0,
            });
        }

        // Reads a soft mask's /Matte colour (the premultiply background) as
        // components in [0, 1], or null when absent.
        private static double[]? ReadMatte(PdfDictionary smDict)
        {
            if (!smDict.TryGetValue(PdfName.Intern("Matte"), out PdfPrimitive? value)
                || value is not PdfArray array || array.Count == 0)
            {
                return null;
            }

            double[] matte = new double[array.Count];
            for (int i = 0; i < array.Count; i++)
            {
                matte[i] = NumberOf(array[i]);
            }
            return matte;
        }

        // Un-premultiplies matte-blended colour samples in place: recovers
        // c = (c' - m)/alpha + m per channel, using the soft-mask alpha
        // (nearest-sampled when its resolution differs from the base image).
        private static void UnpremultiplyMatte(
            byte[] pixelData, int width, int height,
            byte[] alpha, int alphaWidth, int alphaHeight, double[] matte)
        {
            if (width <= 0 || height <= 0 || alphaWidth <= 0 || alphaHeight <= 0)
            {
                return;
            }

            long pixels = (long)width * height;
            int components = (int)(pixelData.Length / pixels);
            if (components <= 0 || matte.Length < components)
            {
                return;
            }

            for (int y = 0; y < height; y++)
            {
                int ay = (int)((long)y * alphaHeight / height);
                for (int x = 0; x < width; x++)
                {
                    int ax = (int)((long)x * alphaWidth / width);
                    int aIndex = (ay * alphaWidth) + ax;
                    if (aIndex < 0 || aIndex >= alpha.Length)
                    {
                        continue;
                    }

                    double a = alpha[aIndex] / 255.0;
                    if (a <= 0.0)
                    {
                        continue;
                    }

                    int baseIndex = (int)(((long)y * width + x) * components);
                    for (int c = 0; c < components; c++)
                    {
                        int idx = baseIndex + c;
                        if (idx >= pixelData.Length)
                        {
                            break;
                        }

                        double cprime = pixelData[idx] / 255.0;
                        double m = matte[c];
                        double recovered = ((cprime - m) / a) + m;
                        if (recovered < 0.0) { recovered = 0.0; }
                        if (recovered > 1.0) { recovered = 1.0; }
                        pixelData[idx] = (byte)Math.Round(recovered * 255.0);
                    }
                }
            }
        }

        // True when /Decode is [1 0] for a single-component image (inverts samples).
        // Emits a stencil mask (/ImageMask true) as a fill-coloured RGB image
        // with a 0/255 alpha channel built from the 1-bit samples. Default
        // /Decode [0 1] paints sample 0; [1 0] flips.
        private void EmitStencilImage(PdfStream stream, BuilderState s, int width, int height)
        {
            byte[] bits;
            try
            {
                bits = ContentStreamLoader.Decode(stream, _doc.Objects);
            }
            catch (Exception abortCheck) when (!Chuvadi.Pdf.Primitives.PdfWorkScope.IsAbort(abortCheck))
            {
                return;
            }

            int stride = (width + 7) / 8;
            if ((long)bits.Length < (long)stride * height)
            {
                return;
            }

            bool onePaints = IsDecodeInverted(stream.Dictionary);
            (double fr, double fg, double fb) = s.FillColor.ToSrgb();

            // H-7 (D-495): an image mask filled with a shading pattern is composited
            // PER PIXEL — each painted pixel takes the shading's colour at that
            // pixel's position, so an axial gradient shows through the mask (not a
            // single representative colour). A radial or other shading still uses
            // its mid-axis colour (bounded), and a tiling pattern is warned.
            byte[]? axialSamples = null; // 256 pre-sampled RGB triples along the axis
            double axOx = 0, axOy = 0, axVx = 0, axVy = 0, axLenSq = 1;
            if (s.FillShadingPattern is not null)
            {
                try
                {
                    PdfShading shadingFill = PdfShading.Parse(s.FillShadingPattern, _doc.Objects, CmykOutputIntent);
                    if (shadingFill.IsAxial && shadingFill.Coords.Length >= 4)
                    {
                        (axOx, axOy) = s.FillPatternMatrix.Apply(shadingFill.Coords[0], shadingFill.Coords[1]);
                        (double ax1, double ay1) = s.FillPatternMatrix.Apply(shadingFill.Coords[2], shadingFill.Coords[3]);
                        axVx = ax1 - axOx;
                        axVy = ay1 - axOy;
                        axLenSq = (axVx * axVx) + (axVy * axVy);
                        if (axLenSq > 1e-9)
                        {
                            axialSamples = new byte[256 * 3];
                            for (int i = 0; i < 256; i++)
                            {
                                double t = i / 255.0;
                                double sd = shadingFill.DomainStart + (t * (shadingFill.DomainEnd - shadingFill.DomainStart));
                                (double cr, double cg, double cb) = shadingFill.EvaluateRgb(sd);
                                axialSamples[i * 3] = (byte)Math.Round(Math.Clamp(cr, 0, 1) * 255);
                                axialSamples[(i * 3) + 1] = (byte)Math.Round(Math.Clamp(cg, 0, 1) * 255);
                                axialSamples[(i * 3) + 2] = (byte)Math.Round(Math.Clamp(cb, 0, 1) * 255);
                            }
                        }
                        else
                        {
                            (fr, fg, fb) = shadingFill.EvaluateRgb(0.5);
                        }
                    }
                    else
                    {
                        (fr, fg, fb) = shadingFill.EvaluateRgb(0.5);
                    }
                }
                catch (Exception ex) when (!Chuvadi.Pdf.Primitives.PdfWorkScope.IsAbort(ex))
                {
                    // Keep the solid fill colour when the shading cannot be read.
                }
            }
            else if (s.FillTilingPattern is not null
                && _doc.Objects.OnWarning is Action<PdfWarning> warn
                && _warned.Add("stencil tiling pattern"))
            {
                warn(new PdfWarning(
                    PdfWarningKind.ContentOperatorSkipped,
                    _pageNumber,
                    "image mask",
                    "an image mask filled with a tiling pattern is drawn in a flat colour, not the pattern."));
            }

            byte r = (byte)Math.Round(Math.Clamp(fr, 0, 1) * 255);
            byte g = (byte)Math.Round(Math.Clamp(fg, 0, 1) * 255);
            byte b = (byte)Math.Round(Math.Clamp(fb, 0, 1) * 255);

            byte[] rgb = new byte[width * height * 3];
            byte[] alpha = new byte[width * height];
            for (int y = 0; y < height; y++)
            {
                int rowStart = y * stride;
                for (int x = 0; x < width; x++)
                {
                    int bit = (bits[rowStart + (x >> 3)] >> (7 - (x & 7))) & 1;
                    bool paint = onePaints ? bit == 1 : bit == 0;
                    int p = (y * width) + x;
                    if (axialSamples is not null)
                    {
                        // The pixel's page-space position: the unit square (row 0
                        // top) through the image CTM; project it onto the gradient
                        // axis (both in page space) to get the shading parameter.
                        double u = (x + 0.5) / width;
                        double v = 1.0 - ((y + 0.5) / height);
                        (double pxg, double pyg) = s.Ctm.Apply(u, v);
                        double t = (((pxg - axOx) * axVx) + ((pyg - axOy) * axVy)) / axLenSq;
                        int idx = (int)Math.Round(Math.Clamp(t, 0, 1) * 255);
                        rgb[p * 3] = axialSamples[idx * 3];
                        rgb[(p * 3) + 1] = axialSamples[(idx * 3) + 1];
                        rgb[(p * 3) + 2] = axialSamples[(idx * 3) + 2];
                    }
                    else
                    {
                        rgb[p * 3] = r;
                        rgb[(p * 3) + 1] = g;
                        rgb[(p * 3) + 2] = b;
                    }

                    alpha[p] = paint ? (byte)255 : (byte)0;
                }
            }

            Add(new ImageOp
            {
                BlendMode = _stack.Current.BlendMode,
                SoftMask = _stack.Current.SoftMask,
                PixelData = rgb,
                Format = ImageFormat.Raw,
                Width = width,
                Height = height,
                BitsPerComponent = 8,
                ColorSpace = PdfColorSpace.DeviceRgb,
                SoftMaskAlpha = alpha,
                SoftMaskWidth = width,
                SoftMaskHeight = height,
                Alpha = s.FillAlpha,
                Transform = s.Ctm,
                Source = _drawingInlineImage ? null : stream,
                DecodeSource = stream,
                DecodeObjects = _doc.Objects,
                Decode = ReadDecodeArray(stream.Dictionary),
                IsStencilMask = true,
                StencilColor = s.FillColor,
                RawFastPathSafe = true,
            });
        }

        // 3.31 (Print item f): the image's /Decode array, or null.
        private double[]? ReadDecodeArray(PdfDictionary dict)
        {
            if (!dict.TryGetValue(PdfName.Intern("Decode"), out PdfPrimitive? d) || _doc.Objects.ResolveAs<PdfArray>(d ?? PdfNull.Value) is not PdfArray arr)
            {
                return null;
            }

            double[] values = new double[arr.Count];
            for (int i = 0; i < values.Length; i++)
            {
                values[i] = NumberOf(arr[i]);
            }

            return values;
        }

        // 3.31 (Print item f): the ICC profile stream of an [/ICCBased stream]
        // colour space (directly, or as the base of /Indexed), or null.
        private PdfStream? FindIccProfile(PdfDictionary dict)
        {
            if (!dict.TryGetValue(PdfName.Intern("ColorSpace"), out PdfPrimitive? csRef))
            {
                return null;
            }

            PdfPrimitive cs = _doc.Objects.Resolve(csRef ?? PdfNull.Value);
            for (int depth = 0; depth < 4 && cs is PdfArray arr && arr.Count >= 2; depth++)
            {
                string? family = _doc.Objects.ResolveAs<PdfName>(arr[0])?.Value;
                if (family == "ICCBased")
                {
                    return _doc.Objects.ResolveAs<PdfStream>(arr[1]);
                }

                if (family != "Indexed")
                {
                    return null;
                }

                cs = _doc.Objects.Resolve(arr[1]);
            }

            return null;
        }

        // Reads an image's /Mask into alpha. Returns false when a stencil mask
        // cannot be decoded: the image is then skipped (with a warning) rather
        // than painted unmasked, as the raster renderer does. Colour-key ranges
        // apply to 8-bit samples (palette indices for an Indexed image) and to
        // gray or RGB JPEGs; other images are drawn without them.
        private bool ReadExplicitMask(
            PdfDictionary dict, PdfPrimitive mask, ImageFormat format, byte[] pixelData, byte[]? indexSamples,
            int width, int height, PdfColorSpace cs,
            out byte[]? alpha, out int alphaWidth, out int alphaHeight)
        {
            alpha = null;
            alphaWidth = 0;
            alphaHeight = 0;
            if (mask is PdfStream maskStream)
            {
                int mw = IntOf(maskStream.Dictionary, "Width", 0);
                int mh = IntOf(maskStream.Dictionary, "Height", 0);
                byte[]? bits = null;
                if (mw > 0 && mh > 0)
                {
                    try { bits = ContentStreamLoader.Decode(maskStream, _doc.Objects); }
                    catch (Exception abortCheck) when (!Chuvadi.Pdf.Primitives.PdfWorkScope.IsAbort(abortCheck)) { bits = null; }
                }

                // A mask not marked /ImageMask (an ordinary 1-bit gray image)
                // shows the image where it is white, as Poppler and MuPDF read it.
                bool zeroMasks = IsDecodeInverted(maskStream.Dictionary) != !BoolOf(maskStream.Dictionary, "ImageMask");
                alpha = bits is null ? null : ExplicitMask.StencilAlpha(bits, mw, mh, zeroMasks);
                if (alpha is null)
                {
                    if (_doc.Objects.OnWarning is Action<PdfWarning> warn && _warned.Add("image mask"))
                    {
                        warn(new PdfWarning(PdfWarningKind.ImageSkipped, _pageNumber, "image", "The image's /Mask could not be read; the image is skipped rather than drawn unmasked."));
                    }

                    return false;
                }

                alphaWidth = mw;
                alphaHeight = mh;
                return true;
            }

            if (mask is not PdfArray ranges)
            {
                return true;
            }

            byte[]? samples;
            int components;
            if (indexSamples is not null)
            {
                samples = indexSamples;
                components = 1;
            }
            else if (format == ImageFormat.Jpeg)
            {
                samples = ExplicitMask.JpegSamples(pixelData, width, height, out components);
            }
            else
            {
                samples = IntOf(dict, "BitsPerComponent", 8) == 8 ? pixelData : null;
                components = cs switch { PdfColorSpace.DeviceGray => 1, PdfColorSpace.DeviceRgb => 3, _ => 4 };
            }

            if (samples is null || ranges.Count < components * 2)
            {
                return true;
            }

            int[] lo = new int[components];
            int[] hi = new int[components];
            for (int c = 0; c < components; c++)
            {
                lo[c] = (int)Math.Round(NumberOf(ranges[2 * c]));
                hi[c] = (int)Math.Round(NumberOf(ranges[(2 * c) + 1]));
            }

            alpha = ExplicitMask.ColorKeyAlpha(samples, width, height, components, lo, hi);
            if (alpha is not null)
            {
                alphaWidth = width;
                alphaHeight = height;
            }

            return true;
        }

        private static bool BoolOf(PdfDictionary dict, string key)
        {
            return dict.TryGetValue(PdfName.Intern(key), out PdfPrimitive? value)
                && value is PdfBoolean b
                && b.Value;
        }

        private static bool IsDecodeInverted(PdfDictionary dict)
        {
            if (dict.TryGetValue(PdfName.Intern("Decode"), out PdfPrimitive? d)
                && d is PdfArray arr && arr.Count >= 2
                && arr[0] is PdfReal or PdfInteger && arr[1] is PdfReal or PdfInteger)
            {
                double d0 = NumberOf(arr[0]);
                double d1 = NumberOf(arr[1]);
                return d0 == 1.0 && d1 == 0.0;
            }

            // 3.35.0: a one-element /Decode ([1]) is read as [1 0], as the
            // raster renderer, Poppler and MuPDF read it.
            if (d is PdfArray single && single.Count == 1 && single[0] is PdfReal or PdfInteger)
            {
                return NumberOf(single[0]) >= 0.5;
            }

            return false;
        }

        private static double NumberOf(PdfPrimitive p) => p switch
        {
            PdfInteger i => i.Value,
            PdfReal r => r.Value,
            _ => 0.0,
        };

        private static int IntOf(PdfDictionary d, string key, int fallback)
        {
            if (d.TryGetValue(PdfName.Intern(key), out PdfPrimitive? v) && v is PdfInteger i)
            {
                return i.Value;
            }
            return fallback;
        }

        // The last filter of a stream's /Filter (the codec of an image), or
        // null when there is none.
        private static string? ExtractLastFilterName(PdfDictionary d)
        {
            if (!d.TryGetValue(PdfName.Intern("Filter"), out PdfPrimitive? f)) { return null; }
            return f switch
            {
                PdfName n => n.Value,
                PdfArray arr when arr.Count > 0 && arr[arr.Count - 1] is PdfName last => last.Value,
                _ => null,
            };
        }

        // The encoded bytes of a codec stream: filters before the last one
        // in a chain are decoded, the last (the codec) is not.
        private byte[] CodecBytes(PdfStream stream)
        {
            if (stream.Filter is not PdfArray { Count: > 1 } filters)
            {
                return stream.RawBytes;
            }

            PdfDictionary outer = new PdfDictionary();
            foreach (KeyValuePair<PdfName, PdfPrimitive> pair in stream.Dictionary)
            {
                outer.Set(pair.Key, pair.Value);
            }

            outer.Set(PdfName.Filter, new PdfArray(AllButLast(filters)));
            if (stream.Dictionary.TryGetValue(PdfName.Intern("DecodeParms"), out PdfPrimitive? parms)
                && _doc.Objects.Resolve(parms) is PdfArray { Count: > 1 } parmList)
            {
                outer.Set(PdfName.Intern("DecodeParms"), new PdfArray(AllButLast(parmList)));
            }

            return ContentStreamLoader.Decode(new PdfStream(outer, stream.RawBytes), _doc.Objects);
        }

        private static PdfPrimitive[] AllButLast(PdfArray array)
        {
            PdfPrimitive[] items = new PdfPrimitive[array.Count - 1];
            for (int i = 0; i < items.Length; i++)
            {
                items[i] = array[i];
            }

            return items;
        }

        // N-2 (D-495): whether /ColorSpace is a direct DeviceGray/RGB/CMYK name
        // (or its inline-image abbreviation). Only then are an image's raw samples
        // genuine device data a sink may fast-path; an array space (ICCBased, Lab,
        // Cal*, Separation, DeviceN, Indexed) is not — ExtractColorSpace collapses
        // those to DeviceRgb, which a fast path would then misread.
        private bool IsDirectDeviceColorSpace(PdfDictionary d)
        {
            if (!d.TryGetValue(PdfName.Intern("ColorSpace"), out PdfPrimitive? cs))
            {
                return false;
            }

            return _doc.Objects.Resolve(cs) is PdfName n && n.Value switch
            {
                "DeviceGray" or "G" => true,
                "DeviceRGB" or "RGB" => true,
                "DeviceCMYK" or "CMYK" => true,
                _ => false,
            };
        }

        private static PdfColorSpace ExtractColorSpace(PdfDictionary d)
        {
            if (!d.TryGetValue(PdfName.Intern("ColorSpace"), out PdfPrimitive? cs)) { return PdfColorSpace.DeviceRgb; }
            if (cs is PdfName n)
            {
                return n.Value switch
                {
                    "DeviceGray" => PdfColorSpace.DeviceGray,
                    "DeviceRGB" => PdfColorSpace.DeviceRgb,
                    "DeviceCMYK" => PdfColorSpace.DeviceCmyk,
                    _ => PdfColorSpace.DeviceRgb,
                };
            }
            return PdfColorSpace.DeviceRgb;
        }

        // Expands an 8-bit Indexed (palette) image to DeviceRGB. Returns false
        // (leaving the caller's data unchanged) when the image is not Indexed,
        // the palette cannot be parsed, or there are too few index bytes. Each
        // index byte is looked up through the palette's base space and written
        // as a DeviceRGB triple, so the result is width*height*3 bytes.
        private bool TryExpandIndexed(
            PdfDictionary dict, byte[] samples, int width, int height, int bpc, out byte[] rgb, out byte[] indices)
        {
            rgb = Array.Empty<byte>();
            indices = Array.Empty<byte>();

            if (!dict.TryGetValue(PdfName.Intern("ColorSpace"), out PdfPrimitive? csValue))
            {
                return false;
            }

            PdfPrimitive resolved = _doc.Objects.Resolve(csValue);
            if (resolved is not PdfArray array || array.Count == 0)
            {
                return false;
            }
            if (_doc.Objects.Resolve(array[0]) is not PdfName family || family.Value != "Indexed")
            {
                return false;
            }

            ResolvedColorSpace? space = ResolvedColorSpace.Parse(resolved, _doc.Objects);
            if (space is null || space.Kind != ResolvedColorSpace.Family.Indexed)
            {
                return false;
            }

            long pixelCount = (long)width * height;
            if (pixelCount <= 0)
            {
                return false;
            }

            // 8-bit samples without /Decode are the indices themselves (as
            // before 3.32.0); otherwise unpack and apply /Decode.
            if (bpc == 8 && !dict.ContainsKey(PdfName.Intern("Decode")))
            {
                if (samples.Length < pixelCount)
                {
                    return false;
                }

                indices = samples;
            }
            else
            {
                int hival = array.Count >= 3 && _doc.Objects.Resolve(array[2]) is PdfInteger hi ? hi.Value : 255;
                dict.TryGetValue(PdfName.Intern("Decode"), out PdfPrimitive? decode);
                byte[]? unpacked = IndexedSamples.ToIndices(samples, width, height, bpc, decode, _doc.Objects, hival);
                if (unpacked is null)
                {
                    return false;
                }

                indices = unpacked;
            }

            byte[] outRgb = new byte[pixelCount * 3];
            double[] component = new double[1];
            for (long i = 0; i < pixelCount; i++)
            {
                component[0] = indices[i];
                double[] c = space.ToRgb(component);
                outRgb[(i * 3) + 0] = ClampByte(c.Length > 0 ? c[0] : 0.0);
                outRgb[(i * 3) + 1] = ClampByte(c.Length > 1 ? c[1] : (c.Length > 0 ? c[0] : 0.0));
                outRgb[(i * 3) + 2] = ClampByte(c.Length > 2 ? c[2] : (c.Length > 0 ? c[0] : 0.0));
            }

            rgb = outRgb;
            return true;
        }

        // Maps a colour component in [0, 1] to a byte in [0, 255].
        private static byte ClampByte(double value)
        {
            int scaled = (int)Math.Round(value * 255.0);
            return (byte)Math.Clamp(scaled, 0, 255);
        }


    }
}

