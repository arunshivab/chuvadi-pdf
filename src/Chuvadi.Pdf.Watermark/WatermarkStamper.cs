// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §11.6.4 — Transparency groups and opacity
//        PDF 32000-1:2008 §8.4.5 — Graphics state parameter dictionaries
//        PDF 32000-1:2008 §7.8.2 — Content streams
//        PDF 32000-1:2008 §9.7 — Composite (Type0) fonts
// PHASE: Phase 2 — Chuvadi.Pdf.Watermark
// Applies text and image watermarks to PDF pages.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Chuvadi.Pdf.Authoring;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Encryption;
using Chuvadi.Pdf.Graphics;
using Chuvadi.Pdf.Images;
using Chuvadi.Pdf.IO;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;

namespace Chuvadi.Pdf.Watermark;

/// <summary>
/// Stamps text or image watermarks onto PDF pages by appending new content
/// streams, preserving the original page content.
/// </summary>
/// <remarks>
/// Watermarks are applied as additional content streams appended to each
/// targeted page. The original content is untouched. Opacity is implemented
/// via PDF ExtGState (/ca fill opacity, PDF 32000-1:2008 §11.6.4.4).
///
/// Since 3.36.0 (D-412) text watermarks are shaped and subset-embedded through
/// the shared mark-text composer: the text is segmented by script, shaped with
/// the LiPi Sans face for each script (or a caller-supplied font), with a
/// monochrome Noto Emoji fallback for code points the primary face lacks, and
/// every face is embedded as a composite Type0/Identity-H font. The watermark
/// is therefore always embedded and is no longer restricted to the Helvetica
/// WinAnsi repertoire.
/// </remarks>
public static class WatermarkStamper
{
    // ── 3.36.0 binary-compatibility overloads (D-535, P-1) ──────────────
    /// <summary>Binary-compatibility overload for 3.36.0 callers; forwards to the 3.37.0 signature with its defaults (D-535, P-1).</summary>
    public static void ApplyImage(Stream output, PdfDocument document, ImageFrame frame, ImageWatermarkOptions options) => ApplyImage(output, document, frame, options, null, false);

    /// <summary>Binary-compatibility overload for 3.36.0 callers; forwards to the 3.37.0 signature with its defaults (D-535, P-1).</summary>
    public static void ApplyText(Stream output, PdfDocument document, TextWatermarkOptions options) => ApplyText(output, document, options, null, false);

    // ── Public API ────────────────────────────────────────────────────────

    /// <summary>
    /// Applies a text watermark to all (or specified) pages of a document
    /// and writes the result to <paramref name="output"/>.
    /// </summary>
    /// <param name="output">The stream to write the watermarked PDF to.</param>
    /// <param name="document">The source document.</param>
    /// <param name="options">Watermark configuration.</param>
    /// <param name="preserveEncryption">
    /// A lock captured from an encrypted source
    /// (<see cref="PdfDocument.CaptureEncryptionLock"/>) to keep its encryption on
    /// the output (3.37.0, D-421); null writes the output unencrypted, as before.
    /// </param>
    /// <remarks>
    /// (Since 3.36.0, D-412) The text is shaped and subset-embedded through the
    /// shared mark-text composer. When <see cref="TextWatermarkOptions.FontData"/>
    /// is supplied it is the primary face for every code point it covers;
    /// otherwise the LiPi Sans face for each script is used, with a Noto Emoji
    /// fallback. The watermark is always embedded.
    /// </remarks>
    /// <param name="allowSignatureInvalidation">When <see langword="false"/> (the default) and the source carries a digital signature, the write is refused with a <c>SignedDocumentModificationException</c>, because rewriting the file invalidates the signature; pass <see langword="true"/> to rewrite anyway, reporting the voided signature through <c>OnWarning</c> (3.37.0, D-530).</param>
    public static void ApplyText(
        Stream output,
        PdfDocument document,
        TextWatermarkOptions options,
        SourceEncryptionLock? preserveEncryption = null,
        bool allowSignatureInvalidation = false)
    {
        PdfWriteGuard.Run(document, "watermarked", () =>
        {
            if (output is null)
            {
                throw new ArgumentNullException(nameof(output));
            }

            if (document is null)
            {
                throw new ArgumentNullException(nameof(document));
            }

            if (options is null)
            {
                throw new ArgumentNullException(nameof(options));
            }

            if (string.IsNullOrWhiteSpace(options.Text))
            {
                throw new WatermarkException("Watermark text cannot be empty.");
            }

            HashSet<int> pageSet = BuildPageSet(options.PageIndices, document.PageCount);
            WatermarkDocument doc = new WatermarkDocument(document);

            // Shape and subset-embed the watermark text once (the text is the
            // same on every page); the face objects are added to the document a
            // single time and every page's content stream references them, so the
            // only per-page work is the centring content stream.
            MarkTextComposer composer = new MarkTextComposer(options.FontData);
            double textWidth = composer.Measure(options.Text, options.FontSize);
            ComposedMarkText composed = composer.Compose(
                options.Text, options.FontSize, options.Color, doc.AllocateId, "WmF");

            foreach (PdfIndirectObject fontObject in composed.FontObjects)
            {
                doc.AddExtraObject(fontObject);
            }

            for (int i = 0; i < document.PageCount; i++)
            {
                if (!pageSet.Contains(i))
                {
                    continue;
                }

                PdfPage page = document.Pages[i];
                (double frameW, double frameH, string toUser) = Frame(page, options.PlaceInDisplaySpace);
                byte[] wmStream = BuildTextStream(frameW, frameH, toUser, options, composed, textWidth);
                doc.AppendContentStream(i, wmStream, options.Opacity, "WMTextGS", composed.FontResources);
            }

            doc.Write(output, preserveEncryption);
        }, allowSignatureInvalidation: allowSignatureInvalidation);
    }

    /// <summary>
    /// Applies an image watermark to all (or specified) pages of a document
    /// and writes the result to <paramref name="output"/>.
    /// </summary>
    /// <param name="output">The stream to write the watermarked PDF to.</param>
    /// <param name="document">The source document.</param>
    /// <param name="frame">The image to use as the watermark.</param>
    /// <param name="options">Watermark configuration.</param>
    /// <param name="preserveEncryption">
    /// A lock captured from an encrypted source
    /// (<see cref="PdfDocument.CaptureEncryptionLock"/>) to keep its encryption on
    /// the output (3.37.0, D-421); null writes the output unencrypted, as before.
    /// </param>
    /// <param name="allowSignatureInvalidation">When <see langword="false"/> (the default) and the source carries a digital signature, the write is refused with a <c>SignedDocumentModificationException</c>, because rewriting the file invalidates the signature; pass <see langword="true"/> to rewrite anyway, reporting the voided signature through <c>OnWarning</c> (3.37.0, D-530).</param>
    public static void ApplyImage(
        Stream output,
        PdfDocument document,
        ImageFrame frame,
        ImageWatermarkOptions options,
        SourceEncryptionLock? preserveEncryption = null,
        bool allowSignatureInvalidation = false)
    {
        PdfWriteGuard.Run(document, "watermarked", () =>
        {
            if (output is null)
            {
                throw new ArgumentNullException(nameof(output));
            }

            if (document is null)
            {
                throw new ArgumentNullException(nameof(document));
            }

            if (frame is null)
            {
                throw new ArgumentNullException(nameof(frame));
            }

            if (options is null)
            {
                throw new ArgumentNullException(nameof(options));
            }

            HashSet<int> pageSet = BuildPageSet(options.PageIndices, document.PageCount);
            WatermarkDocument doc = new WatermarkDocument(document);

            // 3.34.0: the image is embedded as Flate-compressed samples, with its
            // alpha as a soft mask. Before, the bytes of a whole PNG file were
            // written as raw DeviceRGB samples, so viewers drew noise.
            EmbeddedImage image = ImageEmbedder.BuildFromFrame(frame);

            for (int i = 0; i < document.PageCount; i++)
            {
                if (!pageSet.Contains(i))
                {
                    continue;
                }

                PdfPage page = document.Pages[i];
                (double frameW, double frameH, string toUser) = Frame(page, options.PlaceInDisplaySpace);
                byte[] wmStream = BuildImageStream(
                    frameW, frameH, toUser, frame.Width, frame.Height, options);
                doc.AppendImageStream(i, wmStream, image, options.Opacity);
            }

            doc.Write(output, preserveEncryption);
        }, allowSignatureInvalidation: allowSignatureInvalidation);
    }

    // ── Text stream builder ───────────────────────────────────────────────

    // The page frame the watermark is centred in: the unrotated MediaBox
    // (historical), or with PlaceInDisplaySpace (3.34.0) the shown page, with
    // the `cm` that maps it to user space.
    private static (double Width, double Height, string ToUserCm) Frame(PdfPage page, bool placeInDisplaySpace)
    {
        if (!placeInDisplaySpace)
        {
            return (page.Width, page.Height, string.Empty);
        }

        PdfRectangle shown = page.GetDisplayBox(PdfDisplayBox.CropBox);
        int rotation = (((page.Rotate - (page.Rotate % 90)) % 360) + 360) % 360;
        (double w, double h) = rotation is 90 or 270 ? (shown.Height, shown.Width) : (shown.Width, shown.Height);
        Transform t = page.GetDisplayTransform(PdfDisplayBox.CropBox);
        return (w, h, $"{Fmt(t.A)} {Fmt(t.B)} {Fmt(t.C)} {Fmt(t.D)} {Fmt(t.E)} {Fmt(t.F)} cm");
    }

    // 3.36.0 (D-412): centres and rotates the composed (shaped, embedded) mark
    // text on the page. The composer draws the text from a local baseline origin
    // advancing in +x and carries its own colour and per-glyph positioning, so
    // this only places it: opacity gs, a rotate+translate CTM, then the fragment.
    private static byte[] BuildTextStream(
        double pageW, double pageH, string toUserCm, TextWatermarkOptions options,
        ComposedMarkText composed, double textWidth)
    {
        double textHeight = options.FontSize;

        // Centre of page
        double cx = pageW / 2.0;
        double cy = pageH / 2.0;

        // Rotation angle in radians (PDF: counter-clockwise)
        double rad = options.RotationDegrees * Math.PI / 180.0;
        double cosA = Math.Cos(rad);
        double sinA = Math.Sin(rad);

        // Translation to centre text: place text origin at (-width/2, -height/4)
        // in rotated space, then transform to page space.
        double tx = cx - (textWidth / 2.0 * cosA) + (textHeight / 4.0 * sinA);
        double ty = cy - (textWidth / 2.0 * sinA) - (textHeight / 4.0 * cosA);

        StringBuilder sb = new StringBuilder();
        sb.AppendLine("q");
        if (toUserCm.Length > 0)
        {
            sb.AppendLine(toUserCm);
        }

        sb.AppendLine("/WMTextGS gs");
        sb.AppendLine($"{Fmt(cosA)} {Fmt(sinA)} {Fmt(-sinA)} {Fmt(cosA)} {Fmt(tx)} {Fmt(ty)} cm");
        sb.Append(composed.ContentFragment);
        sb.AppendLine("Q");

        return Encoding.Latin1.GetBytes(sb.ToString());
    }

    // ── Image stream builder ──────────────────────────────────────────────

    private static byte[] BuildImageStream(
        double pageW, double pageH, string toUserCm,
        int imgW, int imgH,
        ImageWatermarkOptions options)
    {
        // Scale image to fraction of page width, maintain aspect ratio
        double destW = pageW * options.ScaleFraction;
        double destH = imgH > 0 ? destW * imgH / imgW : destW;

        // Centre position
        double cx = (pageW - destW) / 2.0;
        double cy = (pageH - destH) / 2.0;

        double rad = options.RotationDegrees * Math.PI / 180.0;
        double cosA = Math.Cos(rad);
        double sinA = Math.Sin(rad);

        StringBuilder sb = new StringBuilder();
        sb.AppendLine("q");
        if (toUserCm.Length > 0)
        {
            sb.AppendLine(toUserCm);
        }

        sb.AppendLine("/WMImageGS gs");
        // Scale matrix for image: [w 0 0 h x y]
        sb.AppendLine($"{Fmt(destW * cosA)} {Fmt(destW * sinA)} {Fmt(-destH * sinA)} {Fmt(destH * cosA)} {Fmt(cx)} {Fmt(cy)} cm");
        sb.AppendLine("/WMImage Do");
        sb.AppendLine("Q");

        return Encoding.Latin1.GetBytes(sb.ToString());
    }

    // ── Helpers ───────────────────────────────────────────────────────────

    private static HashSet<int> BuildPageSet(int[]? pageIndices, int pageCount)
    {
        if (pageIndices is null)
        {
            HashSet<int> all = new HashSet<int>();

            for (int i = 0; i < pageCount; i++)
            {
                all.Add(i);
            }

            return all;
        }

        return new HashSet<int>(pageIndices);
    }

    private static string Fmt(double v)
    {
        return v.ToString("F6", CultureInfo.InvariantCulture);
    }
}

// ── WatermarkDocument — internal helper for building the output PDF ────────

internal sealed class WatermarkDocument
{
    private readonly PdfDocument _source;
    private readonly List<PdfIndirectObject> _extraObjects;
    private PdfObjectId? _imageId;

    // Tracks per-page watermark stream IDs and resource additions
    private readonly Dictionary<int, List<WatermarkEntry>> _pageWatermarks;
    private int _nextObjectNumber;

    internal WatermarkDocument(PdfDocument source)
    {
        _source = source;
        _extraObjects = new List<PdfIndirectObject>();
        _pageWatermarks = new Dictionary<int, List<WatermarkEntry>>();

        // The object store loads lazily, so force the full graph reachable from
        // the trailer into memory before numbering. Without this a freshly
        // opened document exposes only a partial object set, which breaks the
        // rewrite two ways: the next object number is computed too low (new
        // watermark streams collide with existing pages/fonts), and objects that
        // were never loaded — outlines, /Names, attachments, metadata, the
        // structure tree — are silently dropped when the originals are copied in
        // Write.
        ForceLoadAll(source);

        // Start numbering above existing objects.
        _nextObjectNumber = 1;
        foreach (PdfIndirectObject obj in source.Objects.Objects)
        {
            if (obj.Id.ObjectNumber >= _nextObjectNumber)
            {
                _nextObjectNumber = obj.Id.ObjectNumber + 1;
            }
        }

        // Floor at the trailer /Size (highest number + 1) as a safety net.
        if (source.Trailer.TryGetValue(PdfName.Size, out PdfPrimitive? sizePrim)
            && sizePrim is PdfInteger size && size.Value >= _nextObjectNumber)
        {
            _nextObjectNumber = (int)size.Value;
        }
    }

    /// <summary>
    /// Resolves every object reachable from the document trailer, forcing the
    /// lazily-loaded store to materialise the complete object graph. This makes
    /// the store's loaded set complete for both object-number allocation and the
    /// original-object copy performed in <c>Write</c>.
    /// </summary>
    private static void ForceLoadAll(PdfDocument source)
    {
        HashSet<int> visited = new HashSet<int>();
        Queue<PdfPrimitive> pending = new Queue<PdfPrimitive>();
        pending.Enqueue(source.Trailer);

        while (pending.Count > 0)
        {
            PdfPrimitive current = pending.Dequeue();
            switch (current)
            {
                case PdfReference reference:
                    if (visited.Add(reference.ObjectId.ObjectNumber))
                    {
                        pending.Enqueue(source.Objects.ResolveById(reference.ObjectId));
                    }
                    break;
                case PdfStream stream:
                    pending.Enqueue(stream.Dictionary);
                    break;
                case PdfDictionary dictionary:
                    foreach (KeyValuePair<PdfName, PdfPrimitive> entry in dictionary)
                    {
                        pending.Enqueue(entry.Value);
                    }
                    break;
                case PdfArray array:
                    foreach (PdfPrimitive item in array)
                    {
                        pending.Enqueue(item);
                    }
                    break;
            }
        }
    }

    /// <summary>Allocates a fresh object id above the existing document objects.</summary>
    internal PdfObjectId AllocateId() => NextId();

    /// <summary>
    /// Adds an already-built indirect object (e.g. a subset-embedded font object
    /// produced by the mark-text composer) to the output document.
    /// </summary>
    internal void AddExtraObject(PdfIndirectObject obj) => _extraObjects.Add(obj);

    // 3.36.0 (D-412): appends one watermark content stream to a page and records
    // the composite (Type0) font resources it references; the font objects
    // themselves are added once via AddExtraObject and shared by every page.
    internal void AppendContentStream(
        int pageIndex, byte[] content, float opacity, string gsName,
        IReadOnlyDictionary<string, PdfObjectId> fontResources)
    {
        PdfObjectId streamId = NextId();
        PdfDictionary dict = new PdfDictionary();
        dict.Set(PdfName.Length, content.Length);
        _extraObjects.Add(new PdfIndirectObject(streamId, new PdfStream(dict, content)));

        if (!_pageWatermarks.ContainsKey(pageIndex))
        {
            _pageWatermarks[pageIndex] = new List<WatermarkEntry>();
        }

        _pageWatermarks[pageIndex].Add(new WatermarkEntry(
            streamId, opacity, gsName, null, null, fontResources));
    }

    internal void AppendImageStream(
        int pageIndex, byte[] content, EmbeddedImage image, float opacity)
    {
        // Image XObject stream, shared by every stamped page, and its soft
        // mask when the image has an alpha channel.
        if (_imageId is not PdfObjectId imageId)
        {
            imageId = NextId();
            PdfDictionary imageDict = image.ImageDictionary;
            if (image.MaskDictionary is not null)
            {
                PdfObjectId maskId = NextId();
                _extraObjects.Add(new PdfIndirectObject(maskId, new PdfStream(image.MaskDictionary, image.MaskData)));
                imageDict.Set(PdfName.Intern("SMask"), new PdfReference(maskId));
            }

            _extraObjects.Add(new PdfIndirectObject(imageId, new PdfStream(imageDict, image.ImageData)));
            _imageId = imageId;
        }

        // Content stream
        PdfObjectId streamId = NextId();
        PdfDictionary dict = new PdfDictionary();
        dict.Set(PdfName.Length, content.Length);
        _extraObjects.Add(new PdfIndirectObject(streamId, new PdfStream(dict, content)));

        if (!_pageWatermarks.ContainsKey(pageIndex))
        {
            _pageWatermarks[pageIndex] = new List<WatermarkEntry>();
        }

        _pageWatermarks[pageIndex].Add(new WatermarkEntry(
            streamId, opacity, "WMImageGS", imageId, "WMImage", null));
    }

    internal void Write(System.IO.Stream output, SourceEncryptionLock? preserveEncryption)
    {
        // Collect all objects: original + modified pages + extras
        List<PdfIndirectObject> allObjects = new List<PdfIndirectObject>();
        HashSet<int> modifiedPageIds = new HashSet<int>();

        // Map page index → original page object ID
        Dictionary<int, PdfObjectId> pageIds = BuildPageIdMap();

        // Build modified page objects
        foreach (KeyValuePair<int, List<WatermarkEntry>> kvp in _pageWatermarks)
        {
            int pageIndex = kvp.Key;
            List<WatermarkEntry> entries = kvp.Value;

            if (!pageIds.TryGetValue(pageIndex, out PdfObjectId pageId))
            {
                continue;
            }

            PdfPage page = _source.Pages[pageIndex];
            PdfDictionary modifiedPage = BuildModifiedPage(page, entries);
            allObjects.Add(new PdfIndirectObject(pageId, modifiedPage));
            modifiedPageIds.Add(pageId.ObjectNumber);
        }

        // Add all original objects (excluding modified pages)
        foreach (PdfIndirectObject obj in _source.Objects.Objects)
        {
            if (!modifiedPageIds.Contains(obj.Id.ObjectNumber))
            {
                allObjects.Add(obj);
            }
        }

        // Add extra objects (watermark streams, image XObjects, embedded fonts)
        allObjects.AddRange(_extraObjects);

        // Build trailer from source
        PdfDictionary trailer = BuildTrailer();
        PdfWriter.Write(output, allObjects, trailer, null, preserveEncryption: preserveEncryption);
    }

    private PdfDictionary BuildModifiedPage(
        PdfPage page,
        List<WatermarkEntry> entries)
    {
        PdfDictionary pageDict = CopyDictionary(page.Dictionary);

        // Build /Contents array: original stream(s) + watermark streams
        PdfArray contentsArray = new PdfArray([]);

        PdfPrimitive? existing = page.Contents;

        if (existing is not null && existing is not PdfNull)
        {
            PdfPrimitive resolved = _source.Objects.Resolve(existing);

            if (resolved is PdfStream)
            {
                // Wrap single stream in array (need its reference)
                if (existing is PdfReference existRef)
                {
                    contentsArray.Add(existRef);
                }
            }
            else if (resolved is PdfArray existArray)
            {
                for (int i = 0; i < existArray.Count; i++)
                {
                    contentsArray.Add(existArray[i]);
                }
            }
        }

        foreach (WatermarkEntry entry in entries)
        {
            contentsArray.Add(new PdfReference(entry.StreamId));
        }

        pageDict.Set(PdfName.Contents, contentsArray);

        // Build /Resources with font and ExtGState additions
        PdfDictionary resources = BuildModifiedResources(page, entries);
        pageDict.Set(PdfName.Resources, resources);

        return pageDict;
    }

    private PdfDictionary BuildModifiedResources(
        PdfPage page, List<WatermarkEntry> entries)
    {
        PdfDictionary resources = page.Resources is not null
            ? CopyDictionary(page.Resources)
            : new PdfDictionary();

        // Add ExtGState entries for opacity
        PdfDictionary extGState = GetOrCreateSubdict(resources, "ExtGState");

        foreach (WatermarkEntry entry in entries)
        {
            PdfDictionary gs = new PdfDictionary();
            gs.Set(PdfName.Type, PdfName.Intern("ExtGState"));
            gs.Set(PdfName.Intern("ca"), new PdfReal(entry.Opacity)); // fill opacity
            gs.Set(PdfName.Intern("CA"), new PdfReal(entry.Opacity)); // stroke opacity
            extGState.Set(PdfName.Intern(entry.GsName), gs);
        }

        resources.Set(PdfName.Intern("ExtGState"), extGState);

        // Add Font entries for text watermarks. Each text entry references the
        // composite (Type0) faces the mark-text composer subset-embedded, by
        // resource name; the font objects themselves live in _extraObjects.
        bool hasTextEntry = false;
        PdfDictionary? fonts = null;

        foreach (WatermarkEntry entry in entries)
        {
            if (entry.ImageId is not null || entry.FontRefs is null)
            {
                continue;
            }

            hasTextEntry = true;
            fonts ??= GetOrCreateSubdict(resources, "Font");

            foreach (KeyValuePair<string, PdfObjectId> font in entry.FontRefs)
            {
                fonts.Set(PdfName.Intern(font.Key), new PdfReference(font.Value));
            }
        }

        if (hasTextEntry)
        {
            resources.Set(PdfName.Intern("Font"), fonts!);
        }

        // Add XObject entries for image watermarks
        bool hasImageEntry = false;

        foreach (WatermarkEntry entry in entries)
        {
            if (entry.ImageId is not null)
            {
                hasImageEntry = true;
                break;
            }
        }

        if (hasImageEntry)
        {
            PdfDictionary xObjects = GetOrCreateSubdict(resources, "XObject");

            foreach (WatermarkEntry entry in entries)
            {
                if (entry.ImageId is not null && entry.XObjectName is not null)
                {
                    xObjects.Set(PdfName.Intern(entry.XObjectName),
                        new PdfReference(entry.ImageId.Value));
                }
            }

            resources.Set(PdfName.Intern("XObject"), xObjects);
        }

        return resources;
    }

    private PdfDictionary GetOrCreateSubdict(PdfDictionary parent, string key)
    {
        if (parent.TryGetValue(PdfName.Intern(key), out PdfPrimitive? existing))
        {
            PdfDictionary? resolved =
                _source.Objects.ResolveAs<PdfDictionary>(existing ?? PdfNull.Value);

            if (resolved is not null)
            {
                return CopyDictionary(resolved);
            }
        }

        return new PdfDictionary();
    }

    private Dictionary<int, PdfObjectId> BuildPageIdMap()
    {
        Dictionary<int, PdfObjectId> map = new Dictionary<int, PdfObjectId>();

        // Walk the page tree to collect page IDs in order
        // Simple approach: find pages that match page content
        int idx = 0;

        foreach (PdfIndirectObject obj in _source.Objects.Objects)
        {
            if (obj.Value is not PdfDictionary dict)
            {
                continue;
            }

            if (!dict.TryGetValue(PdfName.Type, out PdfPrimitive? typePrim))
            {
                continue;
            }

            if (typePrim is PdfName typeName && typeName.Value == "Page")
            {
                map[idx++] = obj.Id;
            }
        }

        return map;
    }

    private PdfDictionary BuildTrailer()
    {
        PdfDictionary trailer = new PdfDictionary();

        // Find catalog reference
        foreach (PdfIndirectObject obj in _source.Objects.Objects)
        {
            if (obj.Value is PdfDictionary dict &&
                dict.TryGetValue(PdfName.Type, out PdfPrimitive? t) &&
                t is PdfName tn && tn.Value == "Catalog")
            {
                trailer.Set(PdfName.Root, new PdfReference(obj.Id));
                break;
            }
        }

        // Carry the document information dictionary forward. Without this the
        // writer synthesises a generic /Info and the original Title, Author,
        // Subject, Keywords and dates are lost. The referenced object is kept
        // alive by the full-graph force-load in the constructor.
        if (_source.Trailer.TryGetValue(PdfName.Intern("Info"), out PdfPrimitive? info))
        {
            trailer.Set(PdfName.Intern("Info"), info);
        }

        return trailer;
    }

    private static PdfDictionary CopyDictionary(PdfDictionary source)
    {
        PdfDictionary copy = new PdfDictionary();

        foreach (KeyValuePair<PdfName, PdfPrimitive> entry in source)
        {
            copy.Set(entry.Key, entry.Value);
        }

        return copy;
    }

    private PdfObjectId NextId()
    {
        return new PdfObjectId(_nextObjectNumber++, 0);
    }

    // ── Entry record ──────────────────────────────────────────────────────

    private sealed class WatermarkEntry
    {
        internal WatermarkEntry(
            PdfObjectId streamId, float opacity, string gsName,
            PdfObjectId? imageId, string? xObjectName,
            IReadOnlyDictionary<string, PdfObjectId>? fontRefs)
        {
            StreamId = streamId;
            Opacity = opacity;
            GsName = gsName;
            ImageId = imageId;
            XObjectName = xObjectName;
            FontRefs = fontRefs;
        }

        internal PdfObjectId StreamId { get; }
        internal float Opacity { get; }
        internal string GsName { get; }
        internal PdfObjectId? ImageId { get; }
        internal string? XObjectName { get; }

        /// <summary>
        /// Composite (Type0) font resource names to object ids the text stream
        /// references, or null for image entries.
        /// </summary>
        internal IReadOnlyDictionary<string, PdfObjectId>? FontRefs { get; }
    }
}
