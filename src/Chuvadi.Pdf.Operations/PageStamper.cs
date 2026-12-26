// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §8.10.1 (form XObjects), §7.8.2 (content streams)
// PHASE: Page composition — stamp a source page onto existing pages.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Encryption;
using Chuvadi.Pdf.Graphics;
using Chuvadi.Pdf.IO;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;

namespace Chuvadi.Pdf.Operations;

/// <summary>Whether a stamp is drawn over or under the existing page content.</summary>
public enum StampPlacement
{
    /// <summary>Drawn on top of the existing content.</summary>
    Overlay,

    /// <summary>Drawn behind the existing content.</summary>
    Underlay,
}

/// <summary>
/// Stamps a source page onto one or more existing pages of a target document
/// under an affine transform, preserving the rest of the document. The source
/// page is imported once as a form XObject and reused across target pages, so
/// stamping a logo or letterhead onto every page is cheap. Existing content is
/// isolated in its own graphics-state scope so stamps are unaffected by it.
/// </summary>
public static class PageStamper
{
    // ── 3.36.0 binary-compatibility overloads (D-535, P-1) ──────────────
    /// <summary>Binary-compatibility overload for 3.36.0 callers; forwards to the 3.37.0 signature with its defaults (D-535, P-1).</summary>
    public static void Place(Stream output, PdfDocument target, int targetPageIndex, PdfDocument source, int sourcePageIndex, Transform transform, StampPlacement placement) => Place(output, target, targetPageIndex, source, sourcePageIndex, transform, placement, null, false);

    /// <summary>Binary-compatibility overload for 3.36.0 callers; forwards to the 3.37.0 signature with its defaults (D-535, P-1).</summary>
    public static void Place(Stream output, PdfDocument target, IReadOnlyList<int> targetPageIndices, PdfDocument source, int sourcePageIndex, Transform transform, StampPlacement placement) => Place(output, target, targetPageIndices, source, sourcePageIndex, transform, placement, null, false);

    /// <summary>Binary-compatibility overload for 3.36.0 callers; forwards to the 3.37.0 signature with its defaults (D-535, P-1).</summary>
    public static void PlaceMany(Stream output, PdfDocument target, IReadOnlyList<StampRequest> stamps) => PlaceMany(output, target, stamps, null, false);

    /// <summary>Binary-compatibility overload for 3.36.0 callers; forwards to the 3.37.0 signature with its defaults (D-535, P-1).</summary>
    public static void PlaceOnAll(Stream output, PdfDocument target, PdfDocument source, int sourcePageIndex, Transform transform, StampPlacement placement) => PlaceOnAll(output, target, source, sourcePageIndex, transform, placement, null, false);

    /// <summary>Binary-compatibility overload for 3.36.0 callers; forwards to the 3.37.0 signature with its defaults (D-535, P-1).</summary>
    public static void RemoveStamp(Stream output, PdfDocument target, int targetPageIndex, string stampName) => RemoveStamp(output, target, targetPageIndex, stampName, null, false);

    /// <summary>Binary-compatibility overload for 3.36.0 callers; forwards to the 3.37.0 signature with its defaults (D-535, P-1).</summary>
    public static void ReplaceStamp(Stream output, PdfDocument target, int targetPageIndex, string stampName, PdfDocument source, int sourcePageIndex, Transform transform, StampPlacement placement) => ReplaceStamp(output, target, targetPageIndex, stampName, source, sourcePageIndex, transform, placement, null, false);

    /// <summary>Stamps a source page onto a single target page.</summary>
    public static void Place(
        Stream output,
        PdfDocument target,
        int targetPageIndex,
        PdfDocument source,
        int sourcePageIndex,
        Transform transform,
        StampPlacement placement = StampPlacement.Overlay,
        SourceEncryptionLock? preserveEncryption = null,
        bool allowSignatureInvalidation = false)
    {
        GuardStamp(target, new[] { source }, allowSignatureInvalidation, () =>
        {
            PlaceCore(output, target, new[] { targetPageIndex }, source, sourcePageIndex, transform, placement, preserveEncryption);
        });
    }

    /// <summary>Stamps a source page onto every page of the target document.</summary>
    public static void PlaceOnAll(
        Stream output,
        PdfDocument target,
        PdfDocument source,
        int sourcePageIndex,
        Transform transform,
        StampPlacement placement = StampPlacement.Overlay,
        SourceEncryptionLock? preserveEncryption = null,
        bool allowSignatureInvalidation = false)
    {
        GuardStamp(target, new[] { source }, allowSignatureInvalidation, () =>
        {
            ArgumentNullException.ThrowIfNull(target);

            int count = target.PageCount;
            List<int> all = new List<int>(count);
            for (int i = 0; i < count; i++)
            {
                all.Add(i);
            }

            PlaceCore(output, target, all, source, sourcePageIndex, transform, placement, preserveEncryption);
        });
    }

    /// <summary>
    /// Removes a previously placed stamp from a target page by its resource
    /// name (for example "CvStamp0"), dropping both the stamp's content-stream
    /// invocation and its XObject resource entry. Original page content and any
    /// other stamps are preserved. The now-orphaned form object is left in the
    /// file; it is collected if the document is later optimized.
    /// </summary>
    public static void RemoveStamp(
        Stream output,
        PdfDocument target,
        int targetPageIndex,
        string stampName,
        SourceEncryptionLock? preserveEncryption = null,
        bool allowSignatureInvalidation = false)
    {
        GuardStamp(target, Array.Empty<PdfDocument>(), allowSignatureInvalidation, () =>
        {
            ArgumentNullException.ThrowIfNull(output);
            ArgumentNullException.ThrowIfNull(target);
            ArgumentNullException.ThrowIfNull(stampName);

            StampDocument document = new StampDocument(target);
            document.AddRemoval(targetPageIndex, stampName);
            document.Write(output, preserveEncryption);
        });
    }

    /// <summary>
    /// Replaces a stamp on a target page in a single pass: removes the stamp
    /// named <paramref name="stampName"/> and places <paramref name="source"/>
    /// in its stead. The replacement receives a fresh, non-colliding name.
    /// </summary>
    public static void ReplaceStamp(
        Stream output,
        PdfDocument target,
        int targetPageIndex,
        string stampName,
        PdfDocument source,
        int sourcePageIndex,
        Transform transform,
        StampPlacement placement = StampPlacement.Overlay,
        SourceEncryptionLock? preserveEncryption = null,
        bool allowSignatureInvalidation = false)
    {
        GuardStamp(target, new[] { source }, allowSignatureInvalidation, () =>
        {
            ArgumentNullException.ThrowIfNull(output);
            ArgumentNullException.ThrowIfNull(target);
            ArgumentNullException.ThrowIfNull(stampName);
            ArgumentNullException.ThrowIfNull(source);

            StampDocument document = new StampDocument(target);
            document.AddRemoval(targetPageIndex, stampName);
            document.AddStamp(targetPageIndex, source, sourcePageIndex, transform, placement);
            document.Write(output, preserveEncryption);
        });
    }

    /// <summary>Stamps a source page onto a set of target pages.</summary>
    public static void Place(
        Stream output,
        PdfDocument target,
        IReadOnlyList<int> targetPageIndices,
        PdfDocument source,
        int sourcePageIndex,
        Transform transform,
        StampPlacement placement = StampPlacement.Overlay,
        SourceEncryptionLock? preserveEncryption = null,
        bool allowSignatureInvalidation = false)
    {
        GuardStamp(target, new[] { source }, allowSignatureInvalidation, () =>
            PlaceCore(output, target, targetPageIndices, source, sourcePageIndex, transform, placement, preserveEncryption));
    }

    // Does the actual stamp-and-write for the page-list, single-page and
    // place-on-all overloads, with no signature guard of its own: the public
    // overload wraps this in exactly one GuardStamp so the opt-in flag and the
    // signed-target refusal are applied once (D-632, F-1 — the single-page and
    // place-on-all overloads previously re-entered the guarded page-list overload
    // without forwarding the flag, so the opt-in could not be used on them).
    private static void PlaceCore(
        Stream output,
        PdfDocument target,
        IReadOnlyList<int> targetPageIndices,
        PdfDocument source,
        int sourcePageIndex,
        Transform transform,
        StampPlacement placement,
        SourceEncryptionLock? preserveEncryption)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(targetPageIndices);

        StampDocument document = new StampDocument(target);

        foreach (int pageIndex in targetPageIndices)
        {
            document.AddStamp(pageIndex, source, sourcePageIndex, transform, placement);
        }

        document.Write(output, preserveEncryption);
    }

    /// <summary>
    /// Places any number of stamps — on any mix of target pages, from any mix
    /// of source documents and pages, each with its own transform, placement
    /// and opacity — in a single pass, writing the document once. Stamps on the
    /// same page are drawn in list order (later stamps paint over earlier ones
    /// within the same <see cref="StampPlacement"/>). Each distinct source page
    /// is imported once as a form XObject and shared across every stamp that
    /// uses it.
    /// </summary>
    /// <param name="output">The stream to write the stamped PDF to.</param>
    /// <param name="target">The document to stamp.</param>
    /// <param name="stamps">The stamps to place.</param>
    /// <param name="preserveEncryption">
    /// A lock captured from an encrypted source
    /// (<see cref="PdfDocument.CaptureEncryptionLock"/>) to keep its encryption on
    /// the output (3.37.0, D-421); null writes the output unencrypted, as before.
    /// </param>
    /// <exception cref="ArgumentNullException">
    /// Thrown when an argument or any stamp's source is null.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when a stamp's target page index is outside the document, its
    /// source page index is outside the source document, or its opacity is
    /// outside [0, 1].
    /// </exception>
    /// <param name="allowSignatureInvalidation">When <see langword="false"/> (the default) and the <em>target</em> carries a digital signature, the write is refused with a <c>SignedDocumentModificationException</c>, because rewriting the file invalidates the signature; pass <see langword="true"/> to rewrite anyway, reporting the voided signature through <c>OnWarning</c> (3.37.0, D-530). A signed stamp <em>source</em> is read only and does not refuse the write; a <c>StampSourceSignatureNotCarried</c> warning notes that its signed appearance is not carried into the output (3.37.0, D-632, N-1).</param>
    public static void PlaceMany(Stream output, PdfDocument target, IReadOnlyList<StampRequest> stamps, SourceEncryptionLock? preserveEncryption = null, bool allowSignatureInvalidation = false)
    {
        GuardStamp(target, CollectStampSources(stamps), allowSignatureInvalidation, () =>
        {
            ArgumentNullException.ThrowIfNull(output);
            ArgumentNullException.ThrowIfNull(target);
            ArgumentNullException.ThrowIfNull(stamps);

            // Validate everything before writing anything.
            foreach (StampRequest request in stamps)
            {
                ArgumentNullException.ThrowIfNull(request);
                ArgumentNullException.ThrowIfNull(request.Source, nameof(stamps));

                if (request.TargetPageIndex < 0 || request.TargetPageIndex >= target.PageCount)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(stamps), request.TargetPageIndex, "Target page index is outside the document.");
                }

                if (request.SourcePageIndex < 0 || request.SourcePageIndex >= request.Source.PageCount)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(stamps), request.SourcePageIndex, "Source page index is outside the source document.");
                }

                if (!(request.Opacity >= 0.0 && request.Opacity <= 1.0))
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(stamps), request.Opacity, "Opacity must be in [0, 1].");
                }
            }

            StampDocument document = new StampDocument(target);
            foreach (StampRequest request in stamps)
            {
                document.AddStamp(
                    request.TargetPageIndex,
                    request.Source,
                    request.SourcePageIndex,
                    request.Transform,
                    request.Placement,
                    request.Opacity);
            }

            document.Write(output, preserveEncryption);
        });
    }

    // ── Signature guard for stamping (D-632, F-1 + N-1) ─────────────────────
    //
    // Every public stamp overload routes through GuardStamp exactly once, so the
    // opt-in flag and the signed-TARGET refusal are applied a single time (F-1).
    //
    // N-1: a stamp SOURCE is only read — its page is imported as a form XObject
    // and its bytes are never rewritten — so a signed source does not have its
    // own signature invalidated by stamping. It is therefore allowed by default,
    // with a StampSourceSignatureNotCarried warning noting that the signed
    // appearance is not carried into the output as a valid signature. Only the
    // TARGET (which is rewritten) is guarded for invalidation. Flip
    // RefuseSignedStampSource to true to refuse a signed source as well, matching
    // the merge-join rule.
    private static readonly bool RefuseSignedStampSource = false;

    private static void GuardStamp(
        PdfDocument target,
        IReadOnlyList<PdfDocument> sources,
        bool allowSignatureInvalidation,
        Action work)
    {
        if (RefuseSignedStampSource)
        {
            List<PdfDocument> guarded = new List<PdfDocument>(sources.Count + 1) { target };
            guarded.AddRange(sources);
            PdfWriteGuard.Run(guarded, "stamped", work, allowSignatureInvalidation: allowSignatureInvalidation);
            return;
        }

        PdfWriteGuard.Run(target, "stamped", () =>
        {
            WarnSignedSources(target, sources);
            work();
        }, allowSignatureInvalidation: allowSignatureInvalidation);
    }

    private static void WarnSignedSources(PdfDocument target, IReadOnlyList<PdfDocument> sources)
    {
        Action<PdfWarning>? sink = target?.OnWarning;
        if (sink is null)
        {
            return;
        }

        HashSet<PdfDocument> warned = new HashSet<PdfDocument>(ReferenceEqualityComparer.Instance);
        foreach (PdfDocument source in sources)
        {
            if (source is not null && source.IsSigned && warned.Add(source))
            {
                sink(new PdfWarning(
                    PdfWarningKind.StampSourceSignatureNotCarried, null, "stamped",
                    "A stamp source document carried a digital signature; the source is read only, so its own "
                    + "signature is untouched, but the signed appearance is not carried into the stamped output as a valid signature."));
            }
        }
    }

    private static IReadOnlyList<PdfDocument> CollectStampSources(IReadOnlyList<StampRequest>? stamps)
    {
        if (stamps is null)
        {
            return Array.Empty<PdfDocument>();
        }

        List<PdfDocument> list = new List<PdfDocument>(stamps.Count);
        foreach (StampRequest request in stamps)
        {
            if (request?.Source is PdfDocument source)
            {
                list.Add(source);
            }
        }

        return list;
    }

    /// <summary>
    /// Holds a target document plus pending stamps, imports source pages as
    /// form XObjects, and rewrites the affected pages.
    /// </summary>
    private sealed class StampDocument
    {
        private readonly PdfDocument _target;
        private readonly List<PdfIndirectObject> _extraObjects = new List<PdfIndirectObject>();
        private readonly Dictionary<int, List<Stamp>> _pageStamps = new Dictionary<int, List<Stamp>>();
        private readonly Dictionary<int, HashSet<string>> _pageRemovals =
            new Dictionary<int, HashSet<string>>();
        private readonly Dictionary<(PdfDocument Src, int Index), PdfObjectId> _importedForms =
            new Dictionary<(PdfDocument, int), PdfObjectId>();

        private int _nextObjectNumber;

        internal StampDocument(PdfDocument target)
        {
            _target = target;

            // The object store loads lazily, so force the full graph reachable
            // from the trailer into memory before numbering. This both yields a
            // correct highest-object-number (otherwise new ids would collide
            // with the catalog/pages) and ensures no unloaded object is dropped
            // when the originals are copied in Write.
            List<PdfIndirectObject> loaded = new List<PdfIndirectObject>();
            ObjectImporter.CollectReferences(
                target.Trailer, target.Objects, loaded, new HashSet<int>());

            _nextObjectNumber = 1;
            foreach (PdfIndirectObject obj in target.Objects.Objects)
            {
                if (obj.Id.ObjectNumber >= _nextObjectNumber)
                {
                    _nextObjectNumber = obj.Id.ObjectNumber + 1;
                }
            }

            // Floor at the trailer /Size (highest number + 1) as a safety net.
            if (target.Trailer.TryGetValue(PdfName.Size, out PdfPrimitive? sizePrim)
                && sizePrim is PdfInteger size && size.Value >= _nextObjectNumber)
            {
                _nextObjectNumber = (int)size.Value;
            }
        }

        internal void AddStamp(
            int targetPageIndex,
            PdfDocument source,
            int sourcePageIndex,
            Transform transform,
            StampPlacement placement,
            double opacity = 1.0)
        {
            PdfObjectId formId = ImportForm(source, sourcePageIndex);

            if (!_pageStamps.TryGetValue(targetPageIndex, out List<Stamp>? stamps))
            {
                stamps = new List<Stamp>();
                _pageStamps[targetPageIndex] = stamps;
            }

            stamps.Add(new Stamp(formId, transform, placement, opacity));
        }

        internal void AddRemoval(int targetPageIndex, string stampName)
        {
            if (!_pageRemovals.TryGetValue(targetPageIndex, out HashSet<string>? names))
            {
                names = new HashSet<string>(StringComparer.Ordinal);
                _pageRemovals[targetPageIndex] = names;
            }

            names.Add(stampName);
        }

        // Imports a source page as a form XObject once; subsequent stamps of the
        // same source page reuse the form.
        private PdfObjectId ImportForm(PdfDocument source, int sourcePageIndex)
        {
            (PdfDocument, int) key = (source, sourcePageIndex);
            if (_importedForms.TryGetValue(key, out PdfObjectId existing))
            {
                return existing;
            }

            PdfPage page = source.Pages[sourcePageIndex];
            PdfRectangle box = page.CropBox;
            byte[] body = ObjectImporter.ConcatenatePageContent(page, source.Objects);

            PdfDictionary? resources = page.Resources;
            List<PdfIndirectObject> referenced = new List<PdfIndirectObject>();
            if (resources is not null)
            {
                ObjectImporter.CollectReferences(
                    resources, source.Objects, referenced, new HashSet<int>());
            }

            // Assign new object numbers to the imported objects (single source
            // per import, so a local remap keyed by number is sufficient).
            Dictionary<(int Doc, int Num), int> idRemap = new Dictionary<(int Doc, int Num), int>();
            foreach (PdfIndirectObject refObj in referenced)
            {
                (int, int) refKey = (0, refObj.Id.ObjectNumber);
                if (!idRemap.ContainsKey(refKey))
                {
                    idRemap[refKey] = NextId().ObjectNumber;
                }
            }

            PdfObjectId formId = NextId();
            PdfDictionary formDict = new PdfDictionary();
            formDict.Set(PdfName.Type, PdfName.XObject);
            formDict.Set(PdfName.Subtype, PdfName.Intern("Form"));
            formDict.Set(PdfName.Intern("FormType"), 1);
            formDict.Set(PdfName.Intern("BBox"), new PdfArray([
                new PdfReal(box.X1), new PdfReal(box.Y1),
                new PdfReal(box.X2), new PdfReal(box.Y2)
            ]));
            formDict.Set(PdfName.Intern("Matrix"), new PdfArray([
                new PdfReal(1), new PdfReal(0), new PdfReal(0),
                new PdfReal(1), new PdfReal(0), new PdfReal(0)
            ]));

            if (resources is not null)
            {
                formDict.Set(PdfName.Resources,
                    ObjectImporter.DeepCopyDictionary(resources, 0, idRemap, nullUnmapped: true));
            }

            formDict.Set(PdfName.Length, body.Length);
            _extraObjects.Add(new PdfIndirectObject(formId, new PdfStream(formDict, body)));

            HashSet<(int Doc, int Num)> added = new HashSet<(int Doc, int Num)>();
            foreach (PdfIndirectObject refObj in referenced)
            {
                (int, int) refKey = (0, refObj.Id.ObjectNumber);
                if (!added.Add(refKey))
                {
                    continue;
                }

                int newId = idRemap[refKey];
                PdfPrimitive valueCopy =
                    ObjectImporter.DeepCopyPrimitive(refObj.Value, 0, idRemap, nullUnmapped: true);
                _extraObjects.Add(new PdfIndirectObject(new PdfObjectId(newId, 0), valueCopy));
            }

            _importedForms[key] = formId;
            return formId;
        }

        internal void Write(Stream output, SourceEncryptionLock? preserveEncryption = null)
        {
            List<PdfIndirectObject> allObjects = new List<PdfIndirectObject>();
            HashSet<int> modifiedPageNumbers = new HashSet<int>();

            Dictionary<int, PdfObjectId> pageIds = BuildPageIdMap();

            HashSet<int> pagesToModify = new HashSet<int>();
            foreach (int pageIndex in _pageStamps.Keys)
            {
                pagesToModify.Add(pageIndex);
            }

            foreach (int pageIndex in _pageRemovals.Keys)
            {
                pagesToModify.Add(pageIndex);
            }

            foreach (int pageIndex in pagesToModify)
            {
                if (!pageIds.TryGetValue(pageIndex, out PdfObjectId pageId))
                {
                    continue;
                }

                _pageStamps.TryGetValue(pageIndex, out List<Stamp>? stamps);
                _pageRemovals.TryGetValue(pageIndex, out HashSet<string>? removals);
                PdfPage page = _target.Pages[pageIndex];
                PdfDictionary modified = BuildModifiedPage(
                    page, stamps ?? new List<Stamp>(), removals);
                allObjects.Add(new PdfIndirectObject(pageId, modified));
                modifiedPageNumbers.Add(pageId.ObjectNumber);
            }

            foreach (PdfIndirectObject obj in _target.Objects.Objects)
            {
                if (!modifiedPageNumbers.Contains(obj.Id.ObjectNumber))
                {
                    allObjects.Add(obj);
                }
            }

            allObjects.AddRange(_extraObjects);

            PdfWriter.Write(output, allObjects, BuildTrailer(), null, preserveEncryption: preserveEncryption);
        }

        private PdfDictionary BuildModifiedPage(
            PdfPage page, List<Stamp> stamps, HashSet<string>? removals)
        {
            PdfDictionary pageDict = ObjectImporter.CopyDictionary(page.Dictionary);

            // Resolve existing content stream references (single or array).
            List<PdfPrimitive> existingContent = new List<PdfPrimitive>();
            PdfPrimitive? contents = page.Contents;
            if (contents is not null && contents is not PdfNull)
            {
                PdfPrimitive resolved = _target.Objects.Resolve(contents);
                if (resolved is PdfStream && contents is PdfReference singleRef)
                {
                    existingContent.Add(singleRef);
                }
                else if (resolved is PdfArray array)
                {
                    for (int i = 0; i < array.Count; i++)
                    {
                        existingContent.Add(array[i]);
                    }
                }
            }

            // Drop the content-stream invocations of any removed stamps.
            if (removals is not null && removals.Count > 0)
            {
                List<PdfPrimitive> kept = new List<PdfPrimitive>(existingContent.Count);
                foreach (PdfPrimitive contentRef in existingContent)
                {
                    if (!InvokesRemovedStamp(contentRef, removals))
                    {
                        kept.Add(contentRef);
                    }
                }

                existingContent = kept;
            }

            // Resource names for the stamped forms, unique within this page.
            PdfDictionary resources = page.Resources is not null
                ? ObjectImporter.CopyDictionary(page.Resources)
                : new PdfDictionary();
            PdfDictionary xobjects = GetOrCreateSubdict(resources, "XObject");
            PdfDictionary? extGStates = null;
            int nextGsIndex = 0;

            // Drop the XObject resource entries of any removed stamps.
            if (removals is not null)
            {
                foreach (string removedName in removals)
                {
                    xobjects.Remove(PdfName.Intern(removedName));
                }
            }

            PdfArray underlays = new PdfArray([]);
            PdfArray overlays = new PdfArray([]);

            // Continue the CvStamp counter past any stamp forms already present
            // in this page's XObject resources. Re-stamping an already-stamped
            // page must add new names (CvStamp1, CvStamp2, ...) rather than
            // reusing CvStamp0, which would overwrite the existing resource
            // entry and silently drop the earlier overlay.
            int baseIndex = NextFreeStampIndex(xobjects);

            for (int i = 0; i < stamps.Count; i++)
            {
                Stamp stamp = stamps[i];
                string name = "CvStamp"
                    + (baseIndex + i).ToString(CultureInfo.InvariantCulture);
                xobjects.Set(PdfName.Intern(name), new PdfReference(stamp.FormId));

                string? gsName = null;
                if (stamp.Opacity < 1.0)
                {
                    if (extGStates is null)
                    {
                        extGStates = GetOrCreateSubdict(resources, "ExtGState");
                        nextGsIndex = NextFreeIndex(extGStates, "CvStampGs");
                    }

                    gsName = "CvStampGs" + nextGsIndex.ToString(CultureInfo.InvariantCulture);
                    nextGsIndex++;
                    PdfDictionary gs = new PdfDictionary();
                    gs.Set(PdfName.Type, PdfName.Intern("ExtGState"));
                    gs.Set(PdfName.Intern("ca"), new PdfReal(stamp.Opacity));
                    gs.Set(PdfName.Intern("CA"), new PdfReal(stamp.Opacity));
                    extGStates.Set(PdfName.Intern(gsName), gs);
                }

                byte[] op = BuildStampOperators(stamp.Transform, name, gsName);
                PdfObjectId opId = NextId();
                PdfDictionary opDict = new PdfDictionary();
                opDict.Set(PdfName.Length, op.Length);
                _extraObjects.Add(new PdfIndirectObject(opId, new PdfStream(opDict, op)));

                if (stamp.Placement == StampPlacement.Underlay)
                {
                    underlays.Add(new PdfReference(opId));
                }
                else
                {
                    overlays.Add(new PdfReference(opId));
                }
            }

            resources.Set(PdfName.XObject, xobjects);
            if (extGStates is not null)
            {
                resources.Set(PdfName.Intern("ExtGState"), extGStates);
            }

            pageDict.Set(PdfName.Resources, resources);

            // Isolate existing content in its own q/Q scope so stamps are not
            // affected by any unbalanced state it leaves behind.
            PdfObjectId saveId = NextStreamFromBytes(Encoding.ASCII.GetBytes("q\n"));
            PdfObjectId restoreId = NextStreamFromBytes(Encoding.ASCII.GetBytes("Q\n"));

            PdfArray newContents = new PdfArray([]);
            for (int i = 0; i < underlays.Count; i++)
            {
                newContents.Add(underlays[i]);
            }

            newContents.Add(new PdfReference(saveId));
            foreach (PdfPrimitive c in existingContent)
            {
                newContents.Add(c);
            }

            newContents.Add(new PdfReference(restoreId));
            for (int i = 0; i < overlays.Count; i++)
            {
                newContents.Add(overlays[i]);
            }

            pageDict.Set(PdfName.Contents, newContents);
            return pageDict;
        }

        // True when a page content-stream reference is the unfiltered overlay
        // that invokes one of the removed stamps (q ... cm /CvStampN Do Q).
        private bool InvokesRemovedStamp(PdfPrimitive contentRef, HashSet<string> removals)
        {
            if (_target.Objects.Resolve(contentRef) is not PdfStream stream)
            {
                return false;
            }

            // Stamp overlays are tiny, unfiltered ASCII streams; a filtered
            // stream is original page content, never a stamp overlay.
            if (stream.Dictionary.ContainsKey(PdfName.Filter))
            {
                return false;
            }

            string text = Encoding.ASCII.GetString(stream.RawBytes);
            foreach (string name in removals)
            {
                if (text.Contains("/" + name + " Do", StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        // Returns the smallest index N such that "CvStampN" is not already a
        // key in the given XObject resource dictionary, so newly added stamp
        // forms never collide with stamps from a previous Place call.
        private static int NextFreeStampIndex(PdfDictionary xobjects)
        {
            return NextFreeIndex(xobjects, "CvStamp");
        }

        // Smallest N such that prefix+N is not a key in the dictionary (and no
        // larger prefix+M exists), so new entries never collide with old ones.
        private static int NextFreeIndex(PdfDictionary dictionary, string prefix)
        {
            int next = 0;
            foreach (PdfName key in dictionary.Keys)
            {
                string value = key.Value;
                if (!value.StartsWith(prefix, StringComparison.Ordinal))
                {
                    continue;
                }

                if (int.TryParse(
                        value.AsSpan(prefix.Length),
                        NumberStyles.None,
                        CultureInfo.InvariantCulture,
                        out int index)
                    && index >= next)
                {
                    next = index + 1;
                }
            }

            return next;
        }

        private static byte[] BuildStampOperators(Transform t, string name, string? gsName)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("q\n");
            if (gsName is not null)
            {
                sb.Append('/').Append(gsName).Append(" gs\n");
            }

            sb.Append(Num(t.A)).Append(' ').Append(Num(t.B)).Append(' ')
                .Append(Num(t.C)).Append(' ').Append(Num(t.D)).Append(' ')
                .Append(Num(t.E)).Append(' ').Append(Num(t.F)).Append(" cm\n");
            sb.Append('/').Append(name).Append(" Do\n");
            sb.Append("Q\n");
            return Encoding.ASCII.GetBytes(sb.ToString());
        }

        private PdfObjectId NextStreamFromBytes(byte[] bytes)
        {
            PdfObjectId id = NextId();
            PdfDictionary dict = new PdfDictionary();
            dict.Set(PdfName.Length, bytes.Length);
            _extraObjects.Add(new PdfIndirectObject(id, new PdfStream(dict, bytes)));
            return id;
        }

        // Walks the page tree by /Kids references so each page index maps to the
        // object id that holds it (robust to nested page trees).
        private Dictionary<int, PdfObjectId> BuildPageIdMap()
        {
            Dictionary<int, PdfObjectId> map = new Dictionary<int, PdfObjectId>();
            int counter = 0;

            PdfDictionary catalog = _target.Catalog;
            if (!catalog.TryGetValue(PdfName.Pages, out PdfPrimitive? pagesPrim))
            {
                return map;
            }

            PdfDictionary? root = _target.Objects.ResolveAs<PdfDictionary>(pagesPrim);
            if (root is not null)
            {
                Walk(root, map, ref counter);
            }

            return map;
        }

        // Deepest nesting followed (3.35.0, DOC-01).
        private const int MaxPageTreeDepth = 1024;

        private void Walk(PdfDictionary node, Dictionary<int, PdfObjectId> map, ref int counter, int depth = 0)
        {
            // 3.36.0 (D-430): iterative pre-order walk with an explicit stack, so
            // a deep page tree cannot exhaust the call stack. Kids are pushed in
            // reverse so pages are still mapped in document order; the
            // MaxPageTreeDepth bound (3.35.0, DOC-01) is unchanged.
            Stack<(PdfReference Ref, int Depth)> stack = new Stack<(PdfReference, int)>();
            PushKids(stack, node, depth);

            while (stack.Count > 0)
            {
                (PdfReference kidRef, int kidDepth) = stack.Pop();

                if (_target.Objects.Resolve(kidRef) is not PdfDictionary kid)
                {
                    continue;
                }

                if (kid.TryGetValue(PdfName.Type, out PdfPrimitive? typePrim)
                    && typePrim is PdfName typeName && typeName.Value == "Pages")
                {
                    PushKids(stack, kid, kidDepth + 1);
                }
                else
                {
                    map[counter++] = kidRef.ObjectId;
                }
            }
        }

        // Pushes a /Pages node's /Kids references in reverse (so they pop in
        // document order), tagged with the node's depth, unless past the depth
        // bound or without a resolvable /Kids array.
        private void PushKids(Stack<(PdfReference Ref, int Depth)> stack, PdfDictionary node, int depth)
        {
            if (depth > MaxPageTreeDepth
                || !node.TryGetValue(PdfName.Kids, out PdfPrimitive? kidsPrim)
                || _target.Objects.Resolve(kidsPrim) is not PdfArray kids)
            {
                return;
            }

            for (int i = kids.Count - 1; i >= 0; i--)
            {
                if (kids[i] is PdfReference kidRef)
                {
                    stack.Push((kidRef, depth));
                }
            }
        }

        private PdfDictionary BuildTrailer()
        {
            PdfDictionary trailer = new PdfDictionary();
            PdfDictionary catalog = _target.Catalog;

            foreach (PdfIndirectObject obj in _target.Objects.Objects)
            {
                if (ReferenceEquals(obj.Value, catalog))
                {
                    trailer.Set(PdfName.Root, new PdfReference(obj.Id));
                    return trailer;
                }
            }

            // Fall back to the catalog reference recorded in the source trailer.
            if (_target.Trailer.TryGetValue(PdfName.Root, out PdfPrimitive? rootPrim)
                && rootPrim is PdfReference rootRef)
            {
                trailer.Set(PdfName.Root, rootRef);
            }

            return trailer;
        }

        // 3.37.0: resolve an indirect resource sub-dictionary (e.g. /XObject
        // 1 0 R) before copying, so the page's existing entries are preserved
        // and the stamp's entries are merged in rather than replacing them.
        private PdfDictionary GetOrCreateSubdict(PdfDictionary parent, string key)
        {
            if (parent.TryGetValue(PdfName.Intern(key), out PdfPrimitive? existing)
                && _target.Objects.Resolve(existing) is PdfDictionary dict)
            {
                return ObjectImporter.CopyDictionary(dict);
            }

            return new PdfDictionary();
        }

        private PdfObjectId NextId()
        {
            return new PdfObjectId(_nextObjectNumber++, 0);
        }

        private static string Num(double value)
        {
            return value.ToString("0.######", CultureInfo.InvariantCulture);
        }
    }

    private readonly struct Stamp
    {
        internal Stamp(PdfObjectId formId, Transform transform, StampPlacement placement, double opacity)
        {
            FormId = formId;
            Transform = transform;
            Placement = placement;
            Opacity = opacity;
        }

        internal PdfObjectId FormId { get; }

        internal Transform Transform { get; }

        internal StampPlacement Placement { get; }

        internal double Opacity { get; }
    }
}
