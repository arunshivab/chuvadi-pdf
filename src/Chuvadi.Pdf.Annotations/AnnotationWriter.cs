// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §12.5 — Annotations
// PHASE: Phase 1.1 — Chuvadi.Pdf.Annotations
//        v2.0.1 — extended with shape annotation writing
// Appends annotations to a PDF and writes the result.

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

namespace Chuvadi.Pdf.Annotations;

/// <summary>
/// Adds new annotations to a PDF document and writes the result.
/// </summary>
/// <remarks>
/// For each annotation, builds the corresponding PDF dictionary, appends an
/// indirect-object reference to each targeted page's <c>/Annots</c> array,
/// and writes the modified document. The original document is not changed.
/// </remarks>
public static class AnnotationWriter
{
    // ── 3.36.0 binary-compatibility overloads (D-535, P-1) ──────────────
    /// <summary>Binary-compatibility overload for 3.36.0 callers; forwards to the 3.37.0 signature with its defaults (D-535, P-1).</summary>
    public static void Add(Stream output, PdfDocument document, IEnumerable<PdfAnnotation> annotations) => Add(output, document, annotations, null, false);

    /// <summary>
    /// Writes <paramref name="document"/> with the given annotations added to
    /// <paramref name="output"/>.
    /// </summary>
    /// <param name="output">The stream the annotated document is written to.</param>
    /// <param name="document">The source document.</param>
    /// <param name="annotations">The annotations to add.</param>
    /// <param name="preserveEncryption">
    /// A lock captured from an encrypted source
    /// (<see cref="PdfDocument.CaptureEncryptionLock"/>) to keep its encryption on
    /// the output (3.37.0, D-421); null writes the output unencrypted, as before.
    /// </param>
    /// <param name="allowSignatureInvalidation">When <see langword="false"/> (the default) and the source carries a digital signature, the write is refused with a <c>SignedDocumentModificationException</c>, because rewriting the file invalidates the signature; pass <see langword="true"/> to rewrite anyway, reporting the voided signature through <c>OnWarning</c> (3.37.0, D-530).</param>
    public static void Add(
        Stream output,
        PdfDocument document,
        IEnumerable<PdfAnnotation> annotations,
        SourceEncryptionLock? preserveEncryption = null,
        bool allowSignatureInvalidation = false)
    {
        PdfWriteGuard.Run(document, "annotated", () =>
        {
            ArgumentNullException.ThrowIfNull(output);
            ArgumentNullException.ThrowIfNull(document);
            ArgumentNullException.ThrowIfNull(annotations);

            PreloadAllObjects(document);

            // Collect annotations by page index
            Dictionary<int, List<PdfAnnotation>> byPage = new Dictionary<int, List<PdfAnnotation>>();

            foreach (PdfAnnotation a in annotations)
            {
                if (a.PageIndex < 0 || a.PageIndex >= document.PageCount)
                {
                    throw new AnnotationException(
                        $"Annotation page index {a.PageIndex} out of range (document has {document.PageCount} pages).");
                }

                if (!byPage.TryGetValue(a.PageIndex, out List<PdfAnnotation>? list))
                {
                    list = new List<PdfAnnotation>();
                    byPage[a.PageIndex] = list;
                }

                list.Add(a);
            }

            int nextObjectNum = FindNextObjectNumber(document);
            Dictionary<int, PdfObjectId> pageIds = BuildPageIdMap(document);

            List<PdfIndirectObject> newObjects = new List<PdfIndirectObject>();
            HashSet<int> rewrittenPageNums = new HashSet<int>();

            foreach (KeyValuePair<int, List<PdfAnnotation>> kvp in byPage)
            {
                int pageIndex = kvp.Key;

                if (!pageIds.TryGetValue(pageIndex, out PdfObjectId pageId))
                {
                    continue;
                }

                PdfPage page = document.Pages[pageIndex];
                List<PdfReference> newAnnotRefs = new List<PdfReference>();

                // Emit each annotation as an indirect object
                foreach (PdfAnnotation annotation in kvp.Value)
                {
                    PdfObjectId annotId = new PdfObjectId(nextObjectNum++, 0);
                    PdfDictionary annotDict = BuildAnnotationDictionary(annotation, pageId);
                    newObjects.Add(new PdfIndirectObject(annotId, annotDict));
                    newAnnotRefs.Add(new PdfReference(annotId));
                }

                // Build modified page dict: copy existing + append new annotations
                PdfDictionary modifiedPage = CopyDictionary(page.Dictionary);
                PdfArray annotsArray = BuildMergedAnnotsArray(page, document.Objects, newAnnotRefs);
                modifiedPage.Set(PdfName.Intern("Annots"), annotsArray);

                newObjects.Add(new PdfIndirectObject(pageId, modifiedPage));
                rewrittenPageNums.Add(pageId.ObjectNumber);
            }

            // Combine: new objects + untouched originals
            List<PdfIndirectObject> allObjects = new List<PdfIndirectObject>();
            allObjects.AddRange(newObjects);

            foreach (PdfIndirectObject obj in document.Objects.Objects)
            {
                if (!rewrittenPageNums.Contains(obj.Id.ObjectNumber))
                {
                    allObjects.Add(obj);
                }
            }

            PdfDictionary trailer = BuildTrailer(document);

            // 3.37.0 (D-421, IO-04 / 0.10c): adding annotations rewrites the file
            // and does not carry the tag tree, so warn when the source is tagged.
            if (document.StructTreeRoot is not null && document.OnWarning is Action<PdfWarning> receiver)
            {
                receiver(new PdfWarning(
                    PdfWarningKind.StructureTreeDropped,
                    null,
                    "StructTreeRoot",
                    "the document's tag tree (PDF/UA structure) is not carried into the annotated output."));
            }

            PdfWriter.Write(output, allObjects, trailer, null, preserveEncryption: preserveEncryption);
        }, allowSignatureInvalidation: allowSignatureInvalidation);
    }

    // ── Dictionary builders ───────────────────────────────────────────────

    private static PdfDictionary BuildAnnotationDictionary(PdfAnnotation a, PdfObjectId pageId)
    {
        PdfDictionary dict = new PdfDictionary();
        dict.Set(PdfName.Type, PdfName.Intern("Annot"));
        dict.Set(PdfName.Intern("Subtype"), PdfName.Intern(SubtypeName(a.Type)));
        dict.Set(PdfName.Intern("Rect"), MakeRect(a.Rect));
        dict.Set(PdfName.Intern("P"), new PdfReference(pageId));

        if (a.Contents is not null)
        {
            dict.Set(PdfName.Intern("Contents"), MakeString(a.Contents));
        }

        if (a.Color is not null)
        {
            dict.Set(PdfName.Intern("C"), MakeColor(a.Color.Value));
        }

        if (a.Author is not null)
        {
            dict.Set(PdfName.Intern("T"), MakeString(a.Author));
        }

        if (Math.Abs(a.Opacity - 1f) > 1e-6f)
        {
            dict.Set(PdfName.Intern("CA"), new PdfReal(a.Opacity));
        }

        // Subtype-specific entries
        switch (a)
        {
            case TextAnnotation t:
                dict.Set(PdfName.Intern("Name"), PdfName.Intern(t.IconName));
                if (t.IsOpen)
                {
                    dict.Set(PdfName.Intern("Open"), true);
                }
                break;

            case LinkAnnotation l:
                AddLinkAction(dict, l);
                break;

            case FreeTextAnnotation ft:
                dict.Set(PdfName.Intern("DA"), MakeString(ft.DefaultAppearance));
                break;

            case MarkupAnnotation m:
                dict.Set(PdfName.Intern("QuadPoints"), MakeQuadPoints(m.QuadPoints));
                break;

            case StampAnnotation s:
                dict.Set(PdfName.Intern("Name"), PdfName.Intern(s.StampName));
                break;

            case InkAnnotation ink:
                dict.Set(PdfName.Intern("InkList"), MakeInkList(ink.Strokes));
                break;

            case SquareAnnotation sq:
                AddBorderStyle(dict, sq.BorderStyle);
                AddInteriorColor(dict, sq.InteriorColor);
                break;

            case CircleAnnotation ci:
                AddBorderStyle(dict, ci.BorderStyle);
                AddInteriorColor(dict, ci.InteriorColor);
                break;

            case LineAnnotation ln:
                dict.Set(PdfName.Intern("L"), MakeLinePoints(ln.Start, ln.End));
                AddBorderStyle(dict, ln.BorderStyle);
                AddLineEndings(dict, ln.LineEndingStart, ln.LineEndingEnd);
                break;

            case PolygonAnnotation pg:
                dict.Set(PdfName.Intern("Vertices"), MakeVertices(pg.Vertices));
                AddBorderStyle(dict, pg.BorderStyle);
                AddInteriorColor(dict, pg.InteriorColor);
                break;

            case PolyLineAnnotation pl:
                dict.Set(PdfName.Intern("Vertices"), MakeVertices(pl.Vertices));
                AddBorderStyle(dict, pl.BorderStyle);
                AddLineEndings(dict, pl.LineEndingStart, pl.LineEndingEnd);
                break;
        }

        return dict;
    }

    private static void AddLinkAction(PdfDictionary dict, LinkAnnotation link)
    {
        PdfDictionary action = new PdfDictionary();

        if (link.Uri is not null)
        {
            action.Set(PdfName.Intern("S"), PdfName.Intern("URI"));
            action.Set(PdfName.Intern("URI"), MakeString(link.Uri.ToString()));
        }
        else if (link.DestinationPageIndex >= 0)
        {
            action.Set(PdfName.Intern("S"), PdfName.Intern("GoTo"));
            // Destination as named is preferred; here we use the simple form
            // [pageRef /Fit]. We can't resolve the page reference here without
            // the full pageIds map, so we encode by index — viewers usually
            // accept an explicit array form once it's resolved.
            // For this implementation we use a string-based destination.
            action.Set(PdfName.Intern("D"),
                MakeString("Page" + link.DestinationPageIndex.ToString(CultureInfo.InvariantCulture)));
        }

        dict.Set(PdfName.Intern("A"), action);
    }

    private static void AddBorderStyle(PdfDictionary dict, BorderStyle? bs)
    {
        if (bs is null)
        {
            return;
        }

        PdfDictionary bsDict = new PdfDictionary();
        bsDict.Set(PdfName.Type, PdfName.Intern("Border"));
        bsDict.Set(PdfName.Intern("W"), new PdfReal(bs.Width));
        bsDict.Set(PdfName.Intern("S"), PdfName.Intern(BorderStyleName(bs.Style)));

        if (bs.DashPattern is not null && bs.DashPattern.Count > 0)
        {
            PdfArray dArr = new PdfArray(Array.Empty<PdfPrimitive>());

            foreach (float v in bs.DashPattern)
            {
                dArr.Add(new PdfReal(v));
            }

            bsDict.Set(PdfName.Intern("D"), dArr);
        }

        dict.Set(PdfName.Intern("BS"), bsDict);
    }

    private static void AddInteriorColor(PdfDictionary dict, ColorF? ic)
    {
        if (ic is null)
        {
            return;
        }

        dict.Set(PdfName.Intern("IC"), MakeColor(ic.Value));
    }

    private static void AddLineEndings(PdfDictionary dict, LineEnding start, LineEnding end)
    {
        if (start == LineEnding.None && end == LineEnding.None)
        {
            return;
        }

        PdfArray arr = new PdfArray(Array.Empty<PdfPrimitive>());
        arr.Add(PdfName.Intern(LineEndingName(start)));
        arr.Add(PdfName.Intern(LineEndingName(end)));
        dict.Set(PdfName.Intern("LE"), arr);
    }

    private static PdfArray BuildMergedAnnotsArray(
        PdfPage page, PdfObjectStore store, IReadOnlyList<PdfReference> newAnnotRefs)
    {
        PdfArray result = new PdfArray(Array.Empty<PdfPrimitive>());

        if (page.Dictionary.TryGetValue(PdfName.Intern("Annots"), out PdfPrimitive? existing))
        {
            PdfArray? existingArray = store.ResolveAs<PdfArray>(existing);

            if (existingArray is not null)
            {
                for (int i = 0; i < existingArray.Count; i++)
                {
                    result.Add(existingArray[i]);
                }
            }
        }

        foreach (PdfReference r in newAnnotRefs)
        {
            result.Add(r);
        }

        return result;
    }

    // ── Primitive builders ────────────────────────────────────────────────

    private static PdfArray MakeRect(RectangleF rect)
    {
        return new PdfArray([
            new PdfReal(rect.X),
            new PdfReal(rect.Y),
            new PdfReal(rect.X + rect.Width),
            new PdfReal(rect.Y + rect.Height),
        ]);
    }

    private static PdfArray MakeColor(ColorF color)
    {
        ColorF rgb = color.ToRgb();
        return new PdfArray([
            new PdfReal(rgb.R),
            new PdfReal(rgb.G),
            new PdfReal(rgb.B),
        ]);
    }

    private static PdfString MakeString(string value)
    {
        return new PdfString(Encoding.Latin1.GetBytes(value));
    }

    private static PdfArray MakeQuadPoints(IReadOnlyList<float> points)
    {
        PdfArray arr = new PdfArray(Array.Empty<PdfPrimitive>());

        foreach (float p in points)
        {
            arr.Add(new PdfReal(p));
        }

        return arr;
    }

    private static PdfArray MakeInkList(IReadOnlyList<IReadOnlyList<PointF>> strokes)
    {
        PdfArray outer = new PdfArray(Array.Empty<PdfPrimitive>());

        foreach (IReadOnlyList<PointF> stroke in strokes)
        {
            PdfArray inner = new PdfArray(Array.Empty<PdfPrimitive>());

            foreach (PointF point in stroke)
            {
                inner.Add(new PdfReal(point.X));
                inner.Add(new PdfReal(point.Y));
            }

            outer.Add(inner);
        }

        return outer;
    }

    private static PdfArray MakeLinePoints(PointF start, PointF end)
    {
        return new PdfArray([
            new PdfReal(start.X),
            new PdfReal(start.Y),
            new PdfReal(end.X),
            new PdfReal(end.Y),
        ]);
    }

    private static PdfArray MakeVertices(IReadOnlyList<PointF> vertices)
    {
        PdfArray arr = new PdfArray(Array.Empty<PdfPrimitive>());

        foreach (PointF v in vertices)
        {
            arr.Add(new PdfReal(v.X));
            arr.Add(new PdfReal(v.Y));
        }

        return arr;
    }

    // ── Object-graph plumbing ─────────────────────────────────────────────

    private static void PreloadAllObjects(PdfDocument document)
    {
        HashSet<int> visited = new HashSet<int>();

        // ANN-01 (3.37.0, D-434): the rebuild in Add carries every object in the
        // store except the rewritten pages, so each object that must survive has
        // to be resolved into the store first. Walking only the page graph (as
        // before) left the catalog-side structures unloaded on a lazily-read
        // document — bookmarks (/Outlines), named destinations (/Names), page
        // labels, /Lang, the form (/AcroForm) and the structure tree — so the
        // carried-over catalog kept its /Outlines reference while the outline
        // objects were absent, writing a file with dangling references (dropped
        // bookmarks). Visiting from the catalog loads the whole catalog-reachable
        // graph, so all of it is carried through.
        Visit(document.Objects, document.Catalog, visited);

        int pageCount = document.PageCount;
        for (int i = 0; i < pageCount; i++)
        {
            PdfPage page = document.Pages[i];
            Visit(document.Objects, page.Dictionary, visited);
        }
    }

    // Iterative (3.35.0, DOC-01/OPS-08): a long chain of linked objects
    // (bookmarks, annotations through /Next) cannot exhaust the stack.
    private static void Visit(PdfObjectStore store, PdfPrimitive? p, HashSet<int> visited)
    {
        if (p is null)
        {
            return;
        }

        Stack<PdfPrimitive> pending = new Stack<PdfPrimitive>();
        pending.Push(p);
        while (pending.Count > 0)
        {
            switch (pending.Pop())
            {
                case PdfReference reference:
                    if (visited.Add(reference.ObjectId.ObjectNumber))
                    {
                        pending.Push(store.Resolve(reference));
                    }

                    break;
                case PdfArray array:
                    for (int i = array.Count - 1; i >= 0; i--)
                    {
                        pending.Push(array[i]);
                    }

                    break;
                case PdfStream stream:
                    pending.Push(stream.Dictionary);
                    break;
                case PdfDictionary dictionary:
                    foreach (KeyValuePair<PdfName, PdfPrimitive> entry in dictionary)
                    {
                        pending.Push(entry.Value);
                    }

                    break;
            }
        }
    }


    private static Dictionary<int, PdfObjectId> BuildPageIdMap(PdfDocument document)
    {
        Dictionary<int, PdfObjectId> map = new Dictionary<int, PdfObjectId>();
        int idx = 0;

        foreach (PdfIndirectObject obj in document.Objects.Objects)
        {
            if (obj.Value is not PdfDictionary dict ||
                !dict.TryGetValue(PdfName.Type, out PdfPrimitive? t) ||
                t is not PdfName tn || tn.Value != "Page")
            {
                continue;
            }

            map[idx++] = obj.Id;
        }

        return map;
    }

    private static int FindNextObjectNumber(PdfDocument document)
    {
        int max = 0;

        foreach (PdfIndirectObject obj in document.Objects.Objects)
        {
            if (obj.Id.ObjectNumber > max)
            {
                max = obj.Id.ObjectNumber;
            }
        }

        return max + 1;
    }

    private static PdfDictionary BuildTrailer(PdfDocument document)
    {
        PdfDictionary trailer = new PdfDictionary();

        foreach (PdfIndirectObject obj in document.Objects.Objects)
        {
            if (obj.Value is PdfDictionary dict &&
                dict.TryGetValue(PdfName.Type, out PdfPrimitive? t) &&
                t is PdfName tn && tn.Value == "Catalog")
            {
                trailer.Set(PdfName.Root, new PdfReference(obj.Id));
                break;
            }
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

    private static string SubtypeName(AnnotationType t) => t switch
    {
        AnnotationType.Text => "Text",
        AnnotationType.Link => "Link",
        AnnotationType.FreeText => "FreeText",
        AnnotationType.Highlight => "Highlight",
        AnnotationType.Underline => "Underline",
        AnnotationType.Squiggly => "Squiggly",
        AnnotationType.StrikeOut => "StrikeOut",
        AnnotationType.Stamp => "Stamp",
        AnnotationType.Ink => "Ink",
        AnnotationType.Square => "Square",
        AnnotationType.Circle => "Circle",
        AnnotationType.Line => "Line",
        AnnotationType.Polygon => "Polygon",
        AnnotationType.PolyLine => "PolyLine",
        _ => throw new AnnotationException($"Cannot write Unknown annotation type."),
    };

    private static string BorderStyleName(BorderStyleType s) => s switch
    {
        BorderStyleType.Solid => "S",
        BorderStyleType.Dashed => "D",
        BorderStyleType.Beveled => "B",
        BorderStyleType.Inset => "I",
        BorderStyleType.Underline => "U",
        _ => "S",
    };

    private static string LineEndingName(LineEnding e) => e switch
    {
        LineEnding.None => "None",
        LineEnding.Square => "Square",
        LineEnding.Circle => "Circle",
        LineEnding.Diamond => "Diamond",
        LineEnding.OpenArrow => "OpenArrow",
        LineEnding.ClosedArrow => "ClosedArrow",
        LineEnding.Butt => "Butt",
        LineEnding.ROpenArrow => "ROpenArrow",
        LineEnding.RClosedArrow => "RClosedArrow",
        LineEnding.Slash => "Slash",
        _ => "None",
    };
}
