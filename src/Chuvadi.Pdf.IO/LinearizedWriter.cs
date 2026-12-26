// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ISO 32000-1:2008 Annex F — Linearized PDF (F.2 file organisation,
//        F.3 parameter dictionary, first-page and main cross-reference
//        sections, F.4 hint tables); §7.5.4 cross-reference table; §7.7.3.4
//        inheritance of page attributes; §7.3.10 references to free objects
// PHASE: Phase 1.1.6 — Chuvadi.Pdf.IO linearization; rewritten 3.37.0 (D-520)
//
// The file is laid out in the order of Annex F.2:
//
//   1  header                         6  first-page section (page 1's page
//   2  linearization parameter dict      object, then every object it uses)
//   3  first-page xref + trailer       (primary hint stream, F.4)
//   4  catalog + page tree root        7  pages 2..N, each page object then
//                                         its private objects
//                                      8  shared objects (used by 2+ pages,
//                                         not by page 1)
//                                      9  other objects
//                                     10  main xref + trailer
//
// The hint tables can only say how many objects belong to each page, so the
// objects are renumbered: the main section holds 0..n-1 in file order (page 2's
// object first) and the first-page section the numbers above it, starting with
// the parameter dictionary. Only object numbers change; every value and every
// stream byte is written as it was given. A reference to an object that is not
// in the input is kept as a reference to a free cross-reference entry, which a
// reader resolves to null exactly as before (§7.3.10).
//
// Every number whose digits could change the file's layout (the parameter
// dictionary's values, the first-page trailer's /Prev) is written in a
// fixed-width field, and every hint table field that holds an offset is a
// fixed 32-bit item, so all sizes are known before any offset is. The file is
// assembled in memory and verified (offsets, parameters, hint tables) before a
// byte reaches the caller's stream; anything that cannot be laid out
// conformantly throws LinearizedWriteNotSupportedException instead.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;

namespace Chuvadi.Pdf.IO;

internal static class LinearizedWriter
{
    // 3.33.0 (D-318): written as Latin-1, so the binary comment's four bytes
    // are above 127; before, ASCII turned them into "????".
    private const string PdfHeader = "%PDF-1.7\n%\xE2\xE3\xCF\xD3\n";

    // Width of the space-padded integer fields that hold offsets and lengths.
    private const int NumberFieldWidth = 10;

    // Deepest page tree nesting followed (3.35.0, DOC-01).
    private const int MaxPageTreeDepth = 1024;

    private static readonly PdfName NameEncrypt = PdfName.Intern("Encrypt");
    private static readonly PdfName NameRoot = PdfName.Intern("Root");
    private static readonly PdfName NameSize = PdfName.Intern("Size");
    private static readonly PdfName NamePrev = PdfName.Intern("Prev");
    private static readonly PdfName NameXRefStm = PdfName.Intern("XRefStm");
    private static readonly PdfName NameContents = PdfName.Intern("Contents");
    private static readonly PdfName NameCropBox = PdfName.Intern("CropBox");
    private static readonly PdfName NameRotate = PdfName.Intern("Rotate");
    private static readonly PdfName NameOutlines = PdfName.Intern("Outlines");
    private static readonly PdfName NameInfo = PdfName.Intern("Info");
    private static readonly PdfName NameThumb = PdfName.Intern("Thumb");

    // Catalog entries whose objects are document-level (Annex F.2 part 4):
    // never page objects, not even the first page's.
    private static readonly PdfName[] DocumentLevelKeys =
    {
        PdfName.Intern("ViewerPreferences"),
        PdfName.Intern("Threads"),
        PdfName.Intern("OpenAction"),
        PdfName.Intern("AcroForm"),
    };

    // Page entries that do not make an object part of the page: the page tree
    // above it, and the thumbnail image, which Annex F keeps with the other
    // objects (it has its own optional hint table).
    private static readonly PdfName[] PageKeysNotFollowed =
    {
        PdfName.Parent, NameThumb,
    };

    // Inheritable page attributes (ISO 32000-1 Table 30, §7.7.3.4). A value
    // inherited from an ancestor is part of what the page needs to be shown.
    private static readonly PdfName[] InheritableKeys =
    {
        PdfName.Resources, PdfName.MediaBox, NameCropBox, NameRotate,
    };

    public static void Write(
        Stream output,
        IList<PdfIndirectObject> objects,
        PdfDictionary trailer)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(objects);
        ArgumentNullException.ThrowIfNull(trailer);

        byte[] file = Build(objects, trailer);
        output.Write(file, 0, file.Length);
    }

    /// <summary>
    /// Builds the complete linearized file in memory and verifies it. Throws
    /// <see cref="LinearizedWriteNotSupportedException"/> when the input cannot
    /// be laid out as a conformant linearized file.
    /// </summary>
    internal static byte[] Build(IList<PdfIndirectObject> objects, PdfDictionary trailer)
    {
        ArgumentNullException.ThrowIfNull(objects);
        ArgumentNullException.ThrowIfNull(trailer);

        // Renumbering changes every object's number, and an encrypted file's
        // string and stream keys are derived from those numbers (§7.6.2).
        if (trailer.ContainsKey(NameEncrypt))
        {
            throw new LinearizedWriteNotSupportedException(
                "Linearized output cannot carry the source's /Encrypt entry; decrypt the document or write it without linearization.");
        }

        Model model = Analyse(objects, trailer);
        Plan plan = MakePlan(model);
        byte[] file = Assemble(model, plan, trailer);
        Verify(file, plan);
        return file;
    }

    // ── Analysis: page tree, per-page object sets, sections ──────────────

    private sealed class Model
    {
        public Dictionary<PdfObjectId, PdfPrimitive> Values = new();
        public List<PdfObjectId> InputOrder = new();
        public PdfObjectId Catalog;
        public PdfObjectId PagesRoot;
        public List<PdfObjectId> Pages = new();
        public HashSet<PdfObjectId> TreeNodes = new();
        public Dictionary<PdfObjectId, PdfObjectId> ParentOf = new();

        // Per page, the objects it uses in first-use order, page object first.
        public List<List<PdfObjectId>> PageObjects = new();

        // For each object used by a page, the pages that use it (ascending).
        public Dictionary<PdfObjectId, List<int>> UsedBy = new();

        // Referenced objects that are not in the input, in first-seen order.
        public List<PdfObjectId> Dangling = new();

        // Objects reached from the catalog's document-level entries: not part
        // of any page.
        public HashSet<PdfObjectId> DocumentLevel = new();

        // Objects reached from the catalog's other entries (and the trailer's
        // /Info): "other objects" (part 9) unless the first page uses them.
        public HashSet<PdfObjectId> CatalogLevel = new();

        // The outline hierarchy (objects reached from /Outlines), and whether
        // it belongs to the first page section (/PageMode /UseOutlines, or a
        // first-page catalog back-reference). OutlinesReachedViaCatalog marks
        // the latter: the outlines are first-page objects but carry no separate
        // outline hint table (it is optional, ISO 32000-1 F.3.4), because they
        // are already covered by the page offset and shared object hint tables.
        public List<PdfObjectId> Outlines = new();
        public bool OutlinesWithFirstPage;
        public bool OutlinesReachedViaCatalog;
    }

    private static Model Analyse(IList<PdfIndirectObject> objects, PdfDictionary trailer)
    {
        Model m = new Model();

        foreach (PdfIndirectObject o in objects)
        {
            if (o is null)
            {
                throw new LinearizedWriteNotSupportedException("The object list contains a null entry.");
            }

            if (!o.Id.IsValid || o.Id.Generation < 0)
            {
                throw new LinearizedWriteNotSupportedException(
                    $"Object {o.Id.ObjectNumber} {o.Id.Generation} has an invalid object number.");
            }

            if (!m.Values.TryAdd(o.Id, CloneForOutput(o.Value, null)))
            {
                throw new LinearizedWriteNotSupportedException(
                    $"Object {o.Id.ObjectNumber} {o.Id.Generation} appears more than once.");
            }

            m.InputOrder.Add(o.Id);
        }

        PdfReference rootRef = trailer.GetAs<PdfReference>(NameRoot)
            ?? throw new LinearizedWriteNotSupportedException("The trailer has no indirect /Root.");
        m.Catalog = rootRef.ObjectId;
        PdfDictionary catalog = GetDictionary(m, m.Catalog)
            ?? throw new LinearizedWriteNotSupportedException("The trailer's /Root is not a dictionary in the object set.");

        PdfReference pagesRef = catalog.GetAs<PdfReference>(PdfName.Pages)
            ?? throw new LinearizedWriteNotSupportedException(
                "Linearization requires a document with at least one page reachable from the catalog.");
        m.PagesRoot = pagesRef.ObjectId;
        if (m.PagesRoot == m.Catalog || GetDictionary(m, m.PagesRoot) is null)
        {
            throw new LinearizedWriteNotSupportedException(
                "Linearization requires a document with at least one page reachable from the catalog.");
        }

        WalkPageTree(m);

        if (m.Pages.Count == 0)
        {
            throw new LinearizedWriteNotSupportedException(
                "Linearization requires a document with at least one page reachable from the catalog.");
        }

        MakeInheritedAttributesExplicit(m);
        CollectDocumentLevel(m, catalog, trailer.TryGetValue(NameInfo, out PdfPrimitive? info) ? info : null);
        CollectPageObjects(m);
        CollectDangling(m, trailer);
        return m;
    }

    // A linearized file's reader fetches a page object on its own, so each page
    // carries its inheritable attributes itself. The value a page inherits
    // (§7.7.3.4) is set on the page's own dictionary (a copy; the caller's
    // objects are never touched), which leaves how every page is shown
    // unchanged.
    private static void MakeInheritedAttributesExplicit(Model m)
    {
        foreach (PdfObjectId pageId in m.Pages)
        {
            PdfDictionary page = GetDictionary(m, pageId)!;
            foreach (PdfName key in InheritableKeys)
            {
                if (page.ContainsKey(key))
                {
                    continue;
                }

                PdfPrimitive? inherited = FindInherited(m, pageId, key);
                if (inherited is not null)
                {
                    page.Set(key, CloneForOutput(inherited, null));
                }
            }
        }

        // With every page now carrying its own values, an attribute on a page
        // tree node no longer reaches any page, and Annex F readers expect none
        // there, so it is taken off the node (on the copy).
        foreach (PdfObjectId nodeId in m.TreeNodes)
        {
            PdfDictionary node = GetDictionary(m, nodeId)!;
            foreach (PdfName key in InheritableKeys)
            {
                _ = node.Remove(key);
            }
        }
    }

    private static PdfDictionary? GetDictionary(Model m, PdfObjectId id)
    {
        return m.Values.TryGetValue(id, out PdfPrimitive? v) ? v as PdfDictionary : null;
    }

    private static void WalkPageTree(Model m)
    {
        // Iterative pre-order walk; kids are pushed in reverse so pages come out
        // in document order. A node reached twice (a cycle, or a page listed
        // twice) makes the page sequence ambiguous, so it fails closed.
        HashSet<PdfObjectId> visited = new HashSet<PdfObjectId>();
        Stack<(PdfObjectId Id, int Depth)> stack = new Stack<(PdfObjectId, int)>();
        stack.Push((m.PagesRoot, 0));

        while (stack.Count > 0)
        {
            (PdfObjectId id, int depth) = stack.Pop();
            if (depth > MaxPageTreeDepth)
            {
                throw new LinearizedWriteNotSupportedException("The page tree is nested too deeply to linearize.");
            }

            if (!visited.Add(id))
            {
                throw new LinearizedWriteNotSupportedException(
                    $"Page tree node {id.ObjectNumber} {id.Generation} is reached more than once.");
            }

            PdfDictionary node = GetDictionary(m, id)
                ?? throw new LinearizedWriteNotSupportedException(
                    $"Page tree entry {id.ObjectNumber} {id.Generation} is missing or not a dictionary.");

            PdfName? type = node.Type;
            PdfArray? kids = node.GetArray(PdfName.Kids);
            bool isNode = (type is not null && type.Value == "Pages") ||
                          ((type is null || type.Value != "Page") && kids is not null);

            if (id == m.PagesRoot && !isNode)
            {
                throw new LinearizedWriteNotSupportedException("The catalog's /Pages is not a page tree node.");
            }

            if (!isNode)
            {
                m.Pages.Add(id);
                continue;
            }

            m.TreeNodes.Add(id);
            if (kids is null)
            {
                continue;
            }

            for (int i = kids.Count - 1; i >= 0; i--)
            {
                if (kids[i] is not PdfReference r)
                {
                    throw new LinearizedWriteNotSupportedException(
                        $"Page tree node {id.ObjectNumber} {id.Generation} has a /Kids entry that is not a reference.");
                }

                m.ParentOf[r.ObjectId] = id;
                stack.Push((r.ObjectId, depth + 1));
            }
        }
    }

    // Document-level objects (Annex F.2 part 4): what the catalog's
    // document-level entries reach is not part of any page, even where a page
    // uses it too (an interactive form's widgets and default resources).
    // The outline hierarchy is one group with its own hint table (F.4.6); when
    // the document opens with outlines shown (/PageMode /UseOutlines) the group
    // is needed with the first page and goes in the first page section.
    private static void CollectDocumentLevel(Model m, PdfDictionary catalog, PdfPrimitive? info)
    {
        HashSet<PdfObjectId> boundary = new HashSet<PdfObjectId>(m.TreeNodes);
        boundary.UnionWith(m.Pages);
        boundary.Add(m.Catalog);

        if (catalog.TryGetValue(NameOutlines, out PdfPrimitive? outlines) && outlines is PdfReference)
        {
            foreach (PdfObjectId id in Reach(m, new List<PdfPrimitive> { outlines }, boundary))
            {
                m.Outlines.Add(id);
                boundary.Add(id);
            }

            PdfName? pageMode = catalog.GetName(PdfName.Intern("PageMode"));
            m.OutlinesWithFirstPage = pageMode is not null && pageMode.Value == "UseOutlines";
        }

        List<PdfPrimitive> roots = new List<PdfPrimitive>();
        foreach (PdfName key in DocumentLevelKeys)
        {
            if (catalog.TryGetValue(key, out PdfPrimitive? value))
            {
                roots.Add(value);
            }
        }

        // The catalog is a waypoint, not a wall: when a document-level object
        // leads back to it (a form signature's /Reference naming the catalog),
        // everything reached through it is document-level too. Only the page
        // tree, the pages and the outline group stop this walk.
        HashSet<PdfObjectId> documentBoundary = new HashSet<PdfObjectId>(boundary);
        documentBoundary.Remove(m.Catalog);
        m.DocumentLevel.UnionWith(Reach(m, roots, documentBoundary));
        boundary.UnionWith(m.DocumentLevel);

        List<PdfPrimitive> otherRoots = new List<PdfPrimitive>();
        foreach (KeyValuePair<PdfName, PdfPrimitive> kvp in catalog)
        {
            if (kvp.Key != PdfName.Pages && kvp.Key != NameOutlines &&
                Array.IndexOf(DocumentLevelKeys, kvp.Key) < 0)
            {
                otherRoots.Add(kvp.Value);
            }
        }

        if (info is not null)
        {
            otherRoots.Add(info);
        }

        m.CatalogLevel.UnionWith(Reach(m, otherRoots, boundary));
    }

    // The objects reachable from the given values, in depth-first natural
    // order, not entering (or listing) any object in the boundary.
    private static List<PdfObjectId> Reach(
        Model m, List<PdfPrimitive> roots, HashSet<PdfObjectId> boundary, PdfObjectId? transparent = null,
        HashSet<PdfObjectId>? reached = null)
    {
        List<PdfObjectId> order = new List<PdfObjectId>();
        HashSet<PdfObjectId> seen = new HashSet<PdfObjectId>();
        Stack<PdfPrimitive> stack = new Stack<PdfPrimitive>();
        for (int i = roots.Count - 1; i >= 0; i--)
        {
            stack.Push(roots[i]);
        }

        while (stack.Count > 0)
        {
            PdfPrimitive value = stack.Pop();
            if (value is PdfReference r)
            {
                PdfObjectId target = r.ObjectId;
                if (!boundary.Contains(target) &&
                    m.Values.TryGetValue(target, out PdfPrimitive? targetValue) &&
                    seen.Add(target))
                {
                    reached?.Add(target);

                    // A transparent object is walked through but not listed.
                    if (target != transparent)
                    {
                        order.Add(target);
                    }

                    PushChildren(targetValue, stack);
                }

                continue;
            }

            PushChildren(value, stack);
        }

        return order;
    }

    private static void CollectPageObjects(Model m)
    {
        // A page's objects are those reachable from its page object, not going
        // up through /Parent (its inherited attributes are already its own).
        // Page tree nodes, other pages, document-level objects and the outline
        // hierarchy are boundaries: a link to another page does not make that
        // page part of this one, and a page tree node is document-level however
        // it is reached. A catalog-reached object the catalog's own entries lead
        // to (such as /PieceInfo) is attributed to a page when only that page
        // reaches it; objects two or more pages reach become shared (part 8),
        // and objects no page reaches stay document-level (part 4/part 9).
        HashSet<PdfObjectId> boundary = new HashSet<PdfObjectId>(m.TreeNodes);
        boundary.UnionWith(m.Pages);
        boundary.Add(m.Catalog);
        boundary.UnionWith(m.DocumentLevel);
        boundary.UnionWith(m.Outlines);

        for (int pageIndex = 0; pageIndex < m.Pages.Count; pageIndex++)
        {
            PdfObjectId pageId = m.Pages[pageIndex];
            PdfDictionary page = GetDictionary(m, pageId)!;

            List<PdfPrimitive> roots = new List<PdfPrimitive>();
            foreach (KeyValuePair<PdfName, PdfPrimitive> kvp in page)
            {
                if (Array.IndexOf(PageKeysNotFollowed, kvp.Key) < 0)
                {
                    roots.Add(kvp.Value);
                }
            }

            // A page may lead back to the catalog (a form signature's
            // /Reference naming it, or a text annotation's /Data). The catalog
            // itself stays a document-level object, but the walk goes through
            // it so that what a page reaches that way — the catalog's own
            // secondary dictionaries such as /PieceInfo — is attributed to that
            // page when only it uses them (for the first page or any later
            // page alike; the shared/part-9 split falls out of the usage count
            // below). Page tree nodes are the exception: they are document-level
            // navigation shared by every page (ISO 32000-1 Annex F.2) and are
            // never counted as a page's object, so they stay in the boundary
            // even when a page reaches them through the catalog.
            HashSet<PdfObjectId> pageBoundary = new HashSet<PdfObjectId>(boundary);
            pageBoundary.Remove(m.Catalog);

            HashSet<PdfObjectId>? reached = pageIndex == 0 ? new HashSet<PdfObjectId>() : null;
            List<PdfObjectId> order = new List<PdfObjectId> { pageId };
            order.AddRange(Reach(m, roots, pageBoundary, m.Catalog, reached));

            // The outline hierarchy hangs off the catalog's /Outlines entry.
            // When the first page reaches the catalog (so it can reach the
            // outlines) without /PageMode /UseOutlines, the outline objects
            // belong in the first page section but as ordinary first-page
            // objects: they carry no separate outline hint table (F.3.4), since
            // the page offset and shared object hint tables already locate them.
            if (pageIndex == 0 && reached!.Contains(m.Catalog) && m.Outlines.Count > 0 &&
                !m.OutlinesWithFirstPage)
            {
                m.OutlinesWithFirstPage = true;
                m.OutlinesReachedViaCatalog = true;
            }

            foreach (PdfObjectId id in order)
            {
                if (!m.UsedBy.TryGetValue(id, out List<int>? users))
                {
                    users = new List<int>();
                    m.UsedBy[id] = users;
                }

                users.Add(pageIndex);
            }

            m.PageObjects.Add(order);
        }
    }

    // Every reference is followed; what stops a walk is the boundary set of
    // the caller (page tree, other pages, document-level objects).
    private static void PushChildren(PdfPrimitive value, Stack<PdfPrimitive> stack)
    {
        switch (value)
        {
            case PdfArray arr:
                for (int i = arr.Count - 1; i >= 0; i--)
                {
                    stack.Push(arr[i]);
                }

                break;
            case PdfDictionary dict:
                PushDictionary(dict, stack);
                break;
            case PdfStream stream:
                PushDictionary(stream.Dictionary, stack);
                break;
        }
    }

    private static void PushDictionary(PdfDictionary dict, Stack<PdfPrimitive> stack)
    {
        List<PdfPrimitive> values = new List<PdfPrimitive>(dict.Count);
        foreach (KeyValuePair<PdfName, PdfPrimitive> kvp in dict)
        {
            values.Add(kvp.Value);
        }

        for (int i = values.Count - 1; i >= 0; i--)
        {
            stack.Push(values[i]);
        }
    }

    private static PdfPrimitive? FindInherited(Model m, PdfObjectId pageId, PdfName key)
    {
        PdfObjectId current = pageId;
        int steps = 0;
        while (m.ParentOf.TryGetValue(current, out PdfObjectId parent) && steps++ <= MaxPageTreeDepth)
        {
            PdfDictionary? node = GetDictionary(m, parent);
            if (node is not null && node.TryGetValue(key, out PdfPrimitive? value))
            {
                return value;
            }

            current = parent;
        }

        return null;
    }

    private static void CollectDangling(Model m, PdfDictionary trailer)
    {
        HashSet<PdfObjectId> known = new HashSet<PdfObjectId>();
        List<PdfPrimitive> pending = new List<PdfPrimitive>();
        foreach (PdfObjectId id in m.InputOrder)
        {
            pending.Add(m.Values[id]);
        }

        foreach (KeyValuePair<PdfName, PdfPrimitive> kvp in trailer)
        {
            if (kvp.Key != NameSize && kvp.Key != NamePrev && kvp.Key != NameXRefStm)
            {
                pending.Add(kvp.Value);
            }
        }

        Stack<PdfPrimitive> stack = new Stack<PdfPrimitive>();
        foreach (PdfPrimitive root in pending)
        {
            stack.Push(root);
            while (stack.Count > 0)
            {
                PdfPrimitive value = stack.Pop();
                if (value is PdfReference r)
                {
                    if (!m.Values.ContainsKey(r.ObjectId) && known.Add(r.ObjectId))
                    {
                        m.Dangling.Add(r.ObjectId);
                    }

                    continue;
                }

                PushChildren(value, stack);
            }
        }
    }

    // ── Plan: section membership, new numbers ────────────────────────────

    private sealed class Plan
    {
        public int PageCount;
        public int MainCount;               // entries 0..MainCount-1 in the main xref
        public int LinDictNumber;
        public int HintNumber;
        public int TotalSize;

        // New object numbers, in file order, per section.
        public List<PdfObjectId> Part4 = new();
        public List<PdfObjectId> FirstPage = new();
        public List<List<PdfObjectId>> LaterPages = new();
        public List<PdfObjectId> Shared = new();
        public List<PdfObjectId> Other = new();
        public Dictionary<PdfObjectId, int> NewNumber = new();
        public Dictionary<PdfObjectId, int> FreeNumber = new();

        // Filled in during assembly.
        public Dictionary<int, long> Offsets = new();
        public HashSet<int> FreeNumbers = new();
        public long FirstXrefOffset;
        public long MainXrefOffset;
        public long FirstPageEnd;
        public long HintOffset;
        public int HintLength;
        public long T;
        public long FileLength;
        public byte[] HintBody = Array.Empty<byte>();
        public int SharedTableOffset;
        public int OutlineTableOffset = -1;
        public List<PdfObjectId> OutlineGroup = new();
        public List<PageHintEntry> PageHints = new();
        public List<SharedObjectGroupEntry> SharedGroups = new();
        public int FirstSharedObjectNumber;
        public long FirstSharedObjectLocation;
    }

    private static Plan MakePlan(Model m)
    {
        Plan plan = new Plan { PageCount = m.Pages.Count };
        HashSet<PdfObjectId> placed = new HashSet<PdfObjectId>();

        // Part 6: every object page 1 uses, page object first.
        foreach (PdfObjectId id in m.PageObjects[0])
        {
            placed.Add(id);
            plan.FirstPage.Add(id);
        }

        // The outline hierarchy follows page 1's objects in the first page
        // section with /PageMode /UseOutlines, or when the first page reaches
        // it through the catalog. In the /UseOutlines case it keeps its own
        // outline hint table; reached only through the catalog it does not
        // (OutlinesReachedViaCatalog), so it is not added to the outline group.
        if (m.OutlinesWithFirstPage)
        {
            foreach (PdfObjectId id in m.Outlines)
            {
                if (placed.Add(id))
                {
                    plan.FirstPage.Add(id);
                    if (!m.OutlinesReachedViaCatalog)
                    {
                        plan.OutlineGroup.Add(id);
                    }
                }
            }
        }

        // Part 4: the catalog, and the page tree root unless page 1 reaches
        // it (through the catalog), which puts it in the first page section.
        if (placed.Add(m.Catalog))
        {
            plan.Part4.Add(m.Catalog);
        }

        if (placed.Add(m.PagesRoot))
        {
            plan.Part4.Add(m.PagesRoot);
        }

        // Part 7: each later page's object, then the objects only it uses.
        for (int k = 1; k < m.Pages.Count; k++)
        {
            List<PdfObjectId> section = new List<PdfObjectId>();
            foreach (PdfObjectId id in m.PageObjects[k])
            {
                if (m.UsedBy[id].Count == 1 && placed.Add(id))
                {
                    section.Add(id);
                }
            }

            plan.LaterPages.Add(section);
        }

        // Part 8: objects shared by later pages, in order of first use.
        for (int k = 1; k < m.Pages.Count; k++)
        {
            foreach (PdfObjectId id in m.PageObjects[k])
            {
                if (placed.Add(id))
                {
                    plan.Shared.Add(id);
                }
            }
        }

        // Part 9: the outline hierarchy as one contiguous group (when it is not
        // with the first page), then everything else in input order.
        if (!m.OutlinesWithFirstPage)
        {
            foreach (PdfObjectId id in m.Outlines)
            {
                if (placed.Add(id))
                {
                    plan.Other.Add(id);
                    plan.OutlineGroup.Add(id);
                }
            }
        }

        foreach (PdfObjectId id in m.InputOrder)
        {
            if (placed.Add(id))
            {
                plan.Other.Add(id);
            }
        }


        // Main section numbers: 1.. in file order, then the free entries kept
        // for references to objects that are not in the input.
        int next = 1;
        foreach (List<PdfObjectId> section in plan.LaterPages)
        {
            foreach (PdfObjectId id in section)
            {
                plan.NewNumber[id] = next++;
            }
        }

        foreach (PdfObjectId id in plan.Shared)
        {
            plan.NewNumber[id] = next++;
        }

        foreach (PdfObjectId id in plan.Other)
        {
            plan.NewNumber[id] = next++;
        }

        foreach (PdfObjectId id in m.Dangling)
        {
            plan.FreeNumber[id] = next;
            plan.FreeNumbers.Add(next);
            next++;
        }

        plan.MainCount = next;

        // First-page section numbers: the parameter dictionary, part 4, part 6,
        // then the hint stream, matching their order in the file.
        plan.LinDictNumber = next++;
        foreach (PdfObjectId id in plan.Part4)
        {
            plan.NewNumber[id] = next++;
        }

        foreach (PdfObjectId id in plan.FirstPage)
        {
            plan.NewNumber[id] = next++;
        }

        plan.HintNumber = next++;
        plan.TotalSize = next;
        return plan;
    }

    // ── Assembly ──────────────────────────────────────────────────────────

    private static byte[] Assemble(Model m, Plan plan, PdfDictionary trailer)
    {
        Dictionary<PdfObjectId, byte[]> bytes = new Dictionary<PdfObjectId, byte[]>();
        foreach (KeyValuePair<PdfObjectId, int> kvp in plan.NewNumber)
        {
            PdfPrimitive value = CloneForOutput(m.Values[kvp.Key], plan);
            using MemoryStream ms = new MemoryStream();
            PdfWriter.WriteIndirectObject(ms, new PdfIndirectObject(new PdfObjectId(kvp.Value, 0), value));
            bytes[kvp.Key] = ms.ToArray();
        }

        byte[] header = Encoding.Latin1.GetBytes(PdfHeader);
        int firstXrefCount = plan.TotalSize - plan.LinDictNumber;
        byte[] firstTrailerKeys = SerialiseTrailerKeys(trailer, plan);

        // Sizes that do not depend on any offset.
        int linDictLength = BuildLinDict(plan.LinDictNumber, 0, 0, 0, 0, 0, 0, 0).Length;
        int firstXrefLength = XrefLength(plan.LinDictNumber, firstXrefCount);
        int firstTrailerLength = BuildFirstTrailer(plan.TotalSize, 0, firstTrailerKeys).Length;

        // Offsets: parts 1-6.
        long pos = header.Length;
        long linDictOffset = pos;
        pos += linDictLength;
        plan.FirstXrefOffset = pos;
        pos += firstXrefLength;
        pos += firstTrailerLength;
        plan.Offsets[plan.LinDictNumber] = linDictOffset;
        foreach (PdfObjectId id in plan.Part4)
        {
            pos = Place(plan, id, bytes, pos);
        }

        foreach (PdfObjectId id in plan.FirstPage)
        {
            pos = Place(plan, id, bytes, pos);
        }

        plan.FirstPageEnd = pos;

        // The hint stream's size does not depend on offsets (every offset it
        // holds is a fixed 32-bit item), so it is built once with zero
        // locations for sizing, then again with the real ones.
        plan.HintOffset = pos;
        BuildHints(m, plan, bytes, provisional: true);
        byte[] hintObject = BuildHintObject(plan);
        plan.HintLength = hintObject.Length;
        plan.Offsets[plan.HintNumber] = plan.HintOffset;
        pos += plan.HintLength;

        // Parts 7-9.
        foreach (List<PdfObjectId> section in plan.LaterPages)
        {
            foreach (PdfObjectId id in section)
            {
                pos = Place(plan, id, bytes, pos);
            }
        }

        foreach (PdfObjectId id in plan.Shared)
        {
            pos = Place(plan, id, bytes, pos);
        }

        foreach (PdfObjectId id in plan.Other)
        {
            pos = Place(plan, id, bytes, pos);
        }

        // Part 10.
        plan.MainXrefOffset = pos;
        byte[] mainXref = BuildXref(0, plan.MainCount, plan);
        // /T: the end-of-line character just before entry 0 (F.3.3, Table F.1).
        plan.T = plan.MainXrefOffset + XrefHeaderLength(0, plan.MainCount) - 1;
        byte[] mainTrailer = Encoding.ASCII.GetBytes(
            "trailer\n<< /Size " + plan.MainCount.ToString(CultureInfo.InvariantCulture) + " >>\n" +
            "startxref\n" + plan.FirstXrefOffset.ToString(CultureInfo.InvariantCulture) + "\n%%EOF\n");
        pos += mainXref.Length + mainTrailer.Length;
        plan.FileLength = pos;

        if (plan.FileLength > int.MaxValue)
        {
            throw new LinearizedWriteNotSupportedException(
                "The document is too large for the 32-bit offsets of the linearization hint tables.");
        }

        // Now every offset is known: build the offset-bearing pieces for real.
        BuildHints(m, plan, bytes, provisional: false);
        byte[] finalHint = BuildHintObject(plan);
        if (finalHint.Length != plan.HintLength)
        {
            throw new LinearizedWriteNotSupportedException("Internal layout error: the hint stream changed size.");
        }

        byte[] linDict = BuildLinDict(
            plan.LinDictNumber, plan.FileLength, plan.HintOffset, plan.HintLength,
            plan.NewNumber[m.Pages[0]], plan.FirstPageEnd, plan.PageCount, plan.T);
        byte[] firstXref = BuildXref(plan.LinDictNumber, firstXrefCount, plan);
        byte[] firstTrailer = BuildFirstTrailer(plan.TotalSize, plan.MainXrefOffset, firstTrailerKeys);
        if (linDict.Length != linDictLength || firstXref.Length != firstXrefLength ||
            firstTrailer.Length != firstTrailerLength)
        {
            throw new LinearizedWriteNotSupportedException("Internal layout error: a fixed-width section changed size.");
        }

        using MemoryStream file = new MemoryStream((int)plan.FileLength);
        file.Write(header, 0, header.Length);
        file.Write(linDict, 0, linDict.Length);
        file.Write(firstXref, 0, firstXref.Length);
        file.Write(firstTrailer, 0, firstTrailer.Length);
        WriteAll(file, plan.Part4, bytes);
        WriteAll(file, plan.FirstPage, bytes);
        file.Write(finalHint, 0, finalHint.Length);
        foreach (List<PdfObjectId> section in plan.LaterPages)
        {
            WriteAll(file, section, bytes);
        }

        WriteAll(file, plan.Shared, bytes);
        WriteAll(file, plan.Other, bytes);
        file.Write(mainXref, 0, mainXref.Length);
        file.Write(mainTrailer, 0, mainTrailer.Length);
        return file.ToArray();
    }

    private static long Place(Plan plan, PdfObjectId id, Dictionary<PdfObjectId, byte[]> bytes, long pos)
    {
        int number = plan.NewNumber[id];
        plan.Offsets[number] = pos;
        return pos + bytes[id].Length;
    }

    private static void WriteAll(Stream s, List<PdfObjectId> ids, Dictionary<PdfObjectId, byte[]> bytes)
    {
        foreach (PdfObjectId id in ids)
        {
            s.Write(bytes[id], 0, bytes[id].Length);
        }
    }

    // ── Hint tables (F.4) ─────────────────────────────────────────────────

    // Hint table offsets are recorded as though the primary hint stream were
    // not in the file (Annex F.4): an object after it is shifted back by its length.
    private static long HintLocation(Plan plan, long actualOffset)
    {
        return actualOffset > plan.HintOffset ? actualOffset - plan.HintLength : actualOffset;
    }

    private static void BuildHints(Model m, Plan plan, Dictionary<PdfObjectId, byte[]> bytes, bool provisional)
    {
        // Shared object hint table entries: one per object of the first page
        // section (every object there, shared or not), then one per object of
        // the shared objects section. Each object is its own group.
        Dictionary<PdfObjectId, int> sharedIdentifier = new Dictionary<PdfObjectId, int>();
        List<SharedObjectGroupEntry> groups = new List<SharedObjectGroupEntry>();
        foreach (PdfObjectId id in plan.FirstPage)
        {
            sharedIdentifier[id] = groups.Count;
            groups.Add(new SharedObjectGroupEntry { LengthInBytes = bytes[id].Length, ObjectCount = 1 });
        }

        foreach (PdfObjectId id in plan.Shared)
        {
            sharedIdentifier[id] = groups.Count;
            groups.Add(new SharedObjectGroupEntry { LengthInBytes = bytes[id].Length, ObjectCount = 1 });
        }

        List<PageHintEntry> pages = new List<PageHintEntry>(plan.PageCount);
        for (int k = 0; k < plan.PageCount; k++)
        {
            PdfObjectId pageId = m.Pages[k];
            List<PdfObjectId> section = k == 0 ? plan.FirstPage : plan.LaterPages[k - 1];
            int length = 0;
            foreach (PdfObjectId id in section)
            {
                length += bytes[id].Length;
            }

            PageHintEntry entry = new PageHintEntry { ObjectCount = section.Count, LengthInBytes = length };

            // Shared references: for later pages, every object they use that
            // lives outside their own section.
            if (k > 0)
            {
                foreach (PdfObjectId id in m.PageObjects[k])
                {
                    if (m.UsedBy[id].Count > 1)
                    {
                        entry.SharedObjectIdentifiers.Add(sharedIdentifier[id]);
                    }
                }
            }

            // Content stream: the page's first content stream, when it is in
            // the page's own section.
            PdfObjectId? content = FirstContentStream(m, pageId);
            if (content is PdfObjectId c && section.Contains(c))
            {
                int offset = 0;
                foreach (PdfObjectId id in section)
                {
                    if (id == c)
                    {
                        break;
                    }

                    offset += bytes[id].Length;
                }

                entry.ContentStreamOffset = offset;
                entry.ContentStreamLength = bytes[c].Length;
            }

            pages.Add(entry);
        }

        long firstPageLocation = provisional ? 0 : plan.Offsets[plan.NewNumber[m.Pages[0]]];
        plan.FirstSharedObjectNumber = plan.Shared.Count > 0 ? plan.NewNumber[plan.Shared[0]] : 0;
        plan.FirstSharedObjectLocation = (plan.Shared.Count > 0 && !provisional)
            ? HintLocation(plan, plan.Offsets[plan.NewNumber[plan.Shared[0]]])
            : 0;

        byte[] pageTable = PageHintTable.Encode(pages, firstPageLocation);
        byte[] sharedTable = PageHintTable.EncodeShared(
            plan.FirstSharedObjectNumber, plan.FirstSharedObjectLocation, plan.FirstPage.Count, groups);

        // Outline hint table (a generic hint table, F.4.6), when the outline
        // hierarchy is in the first page section.
        byte[] outlineTable = Array.Empty<byte>();
        if (plan.OutlineGroup.Count > 0)
        {
            PdfObjectId firstOutline = plan.OutlineGroup[0];
            long outlineLength = 0;
            foreach (PdfObjectId id in plan.OutlineGroup)
            {
                outlineLength += bytes[id].Length;
            }

            long outlineLocation = provisional ? 0 : HintLocation(plan, plan.Offsets[plan.NewNumber[firstOutline]]);
            outlineTable = PageHintTable.EncodeGeneric(
                plan.NewNumber[firstOutline], outlineLocation, plan.OutlineGroup.Count, outlineLength);
        }

        plan.PageHints = pages;
        plan.SharedGroups = groups;
        plan.SharedTableOffset = pageTable.Length;
        plan.OutlineTableOffset = outlineTable.Length > 0 ? pageTable.Length + sharedTable.Length : -1;
        plan.HintBody = new byte[pageTable.Length + sharedTable.Length + outlineTable.Length];
        Buffer.BlockCopy(pageTable, 0, plan.HintBody, 0, pageTable.Length);
        Buffer.BlockCopy(sharedTable, 0, plan.HintBody, pageTable.Length, sharedTable.Length);
        Buffer.BlockCopy(outlineTable, 0, plan.HintBody, pageTable.Length + sharedTable.Length, outlineTable.Length);
    }

    private static PdfObjectId? FirstContentStream(Model m, PdfObjectId pageId)
    {
        PdfDictionary page = GetDictionary(m, pageId)!;
        if (!page.TryGetValue(NameContents, out PdfPrimitive? contents))
        {
            return null;
        }

        if (contents is PdfReference r)
        {
            if (m.Values.TryGetValue(r.ObjectId, out PdfPrimitive? target) && target is PdfArray arr)
            {
                return arr.Count > 0 && arr[0] is PdfReference first ? first.ObjectId : null;
            }

            return r.ObjectId;
        }

        if (contents is PdfArray direct && direct.Count > 0 && direct[0] is PdfReference d)
        {
            return d.ObjectId;
        }

        return null;
    }

    private static byte[] BuildHintObject(Plan plan)
    {
        PdfDictionary dict = new PdfDictionary();
        dict.Set(PdfName.Length, plan.HintBody.Length);
        dict.Set(PdfName.Intern("S"), plan.SharedTableOffset);
        if (plan.OutlineTableOffset >= 0)
        {
            dict.Set(PdfName.Intern("O"), plan.OutlineTableOffset);
        }

        using MemoryStream ms = new MemoryStream();
        PdfWriter.WriteIndirectObject(ms, new PdfIndirectObject(
            new PdfObjectId(plan.HintNumber, 0), new PdfStream(dict, plan.HintBody)));
        return ms.ToArray();
    }

    // ── Fixed-format pieces ───────────────────────────────────────────────

    private static string Field(long value)
    {
        string digits = value.ToString(CultureInfo.InvariantCulture);
        if (digits.Length > NumberFieldWidth)
        {
            throw new LinearizedWriteNotSupportedException("A linearization value does not fit its field.");
        }

        return digits + new string(' ', NumberFieldWidth - digits.Length);
    }

    private static byte[] BuildLinDict(
        int number, long length, long hintOffset, long hintLength,
        int firstPageObject, long firstPageEnd, int pageCount, long mainXrefFirstEntry)
    {
        string text =
            number.ToString(CultureInfo.InvariantCulture) + " 0 obj\n" +
            "<< /Linearized 1 /L " + Field(length) +
            " /H [ " + Field(hintOffset) + " " + Field(hintLength) + " ]" +
            " /O " + Field(firstPageObject) +
            " /E " + Field(firstPageEnd) +
            " /N " + Field(pageCount) +
            " /T " + Field(mainXrefFirstEntry) + " >>\nendobj\n";
        return Encoding.ASCII.GetBytes(text);
    }

    private static int XrefHeaderLength(int first, int count)
    {
        return ("xref\n" + first.ToString(CultureInfo.InvariantCulture) + " " +
                count.ToString(CultureInfo.InvariantCulture) + "\n").Length;
    }

    private static int XrefLength(int first, int count)
    {
        return XrefHeaderLength(first, count) + (20 * count);
    }

    // One cross-reference section with a single subsection (§7.5.4). Entries
    // are 20 bytes each, ending in space + LF. Free entries chain in ascending
    // order from entry 0 and the last points back to 0.
    private static byte[] BuildXref(int first, int count, Plan plan)
    {
        StringBuilder sb = new StringBuilder(XrefLength(first, count));
        sb.Append("xref\n").Append(first.ToString(CultureInfo.InvariantCulture)).Append(' ')
          .Append(count.ToString(CultureInfo.InvariantCulture)).Append('\n');

        for (int n = first; n < first + count; n++)
        {
            if (n == 0 || plan.FreeNumbers.Contains(n))
            {
                // The free entries are the main section's last numbers
                // (MainCount - FreeNumbers.Count .. MainCount - 1), so each one's
                // successor is the next number, and the last one ends the chain.
                int firstFree = plan.MainCount - plan.FreeNumbers.Count;
                int nextFree = n == 0
                    ? (plan.FreeNumbers.Count > 0 ? firstFree : 0)
                    : (n + 1 < plan.MainCount ? n + 1 : 0);

                int generation = n == 0 ? 65535 : 1;
                sb.Append(nextFree.ToString("D10", CultureInfo.InvariantCulture)).Append(' ')
                  .Append(generation.ToString("D5", CultureInfo.InvariantCulture)).Append(" f \n");
                continue;
            }

            long offset = plan.Offsets.TryGetValue(n, out long o)
                ? o
                : throw new LinearizedWriteNotSupportedException($"Internal layout error: object {n} has no offset.");
            sb.Append(offset.ToString("D10", CultureInfo.InvariantCulture)).Append(" 00000 n \n");
        }

        return Encoding.ASCII.GetBytes(sb.ToString());
    }

    // The source trailer's entries other than /Size, /Prev and /XRefStm, with
    // their references renumbered: " /Key value" for each.
    private static byte[] SerialiseTrailerKeys(PdfDictionary trailer, Plan plan)
    {
        using MemoryStream ms = new MemoryStream();
        foreach (KeyValuePair<PdfName, PdfPrimitive> kvp in trailer)
        {
            if (kvp.Key == NameSize || kvp.Key == NamePrev || kvp.Key == NameXRefStm)
            {
                continue;
            }

            ms.WriteByte((byte)' ');
            PdfWriter.WriteValue(ms, kvp.Key);
            ms.WriteByte((byte)' ');
            PdfWriter.WriteValue(ms, CloneForOutput(kvp.Value, plan));
        }

        return ms.ToArray();
    }

    // The first-page trailer (F.3.4): the source trailer's entries, /Size for
    // the whole file and /Prev at the main xref, then a startxref of 0 (the
    // file's final startxref is the one readers use).
    private static byte[] BuildFirstTrailer(int totalSize, long mainXrefOffset, byte[] keys)
    {
        byte[] head = Encoding.ASCII.GetBytes(
            "trailer\n<< /Size " + totalSize.ToString(CultureInfo.InvariantCulture) +
            " /Prev " + Field(mainXrefOffset));
        byte[] tail = Encoding.ASCII.GetBytes(" >>\nstartxref\n0\n%%EOF\n");
        byte[] result = new byte[head.Length + keys.Length + tail.Length];
        Buffer.BlockCopy(head, 0, result, 0, head.Length);
        Buffer.BlockCopy(keys, 0, result, head.Length, keys.Length);
        Buffer.BlockCopy(tail, 0, result, head.Length + keys.Length, tail.Length);
        return result;
    }

    // ── Cloning ───────────────────────────────────────────────────────────

    // Deep copy so the caller's objects are never touched. With a plan, every
    // reference gets its new number (or its free entry's number). A stream's
    // /Length is set to its byte count, as the writer would write it, so an
    // indirect /Length is not counted as an object the stream uses.
    private static PdfPrimitive CloneForOutput(PdfPrimitive value, Plan? plan)
    {
        switch (value)
        {
            case PdfReference r:
                if (plan is null)
                {
                    return r;
                }

                if (plan.NewNumber.TryGetValue(r.ObjectId, out int n) || plan.FreeNumber.TryGetValue(r.ObjectId, out n))
                {
                    return new PdfReference(n, 0);
                }

                throw new LinearizedWriteNotSupportedException(
                    $"Internal layout error: reference {r.ObjectId} has no new number.");
            case PdfArray arr:
                PdfArray copyArr = new PdfArray(arr.Count);
                foreach (PdfPrimitive item in arr)
                {
                    copyArr.Add(CloneForOutput(item, plan));
                }

                return copyArr;
            case PdfDictionary dict:
                return CloneDictionary(dict, plan);
            case PdfStream stream:
                PdfDictionary streamDict = CloneDictionary(stream.Dictionary, plan);
                streamDict.Set(PdfName.Length, stream.RawBytes.Length);
                return new PdfStream(streamDict, stream.RawBytes);
            default:
                return value;
        }
    }

    private static PdfDictionary CloneDictionary(PdfDictionary dict, Plan? plan)
    {
        PdfDictionary copy = new PdfDictionary(dict.Count);
        foreach (KeyValuePair<PdfName, PdfPrimitive> kvp in dict)
        {
            copy.Set(kvp.Key, CloneForOutput(kvp.Value, plan));
        }

        return copy;
    }

    // ── Verification (fail closed) ────────────────────────────────────────

    private static void Verify(byte[] file, Plan plan)
    {
        if (file.LongLength != plan.FileLength)
        {
            Fail("the file length differs from /L");
        }

        // Every in-use entry of both sections lands on its own "N 0 obj".
        for (int n = 1; n < plan.TotalSize; n++)
        {
            if (plan.FreeNumbers.Contains(n))
            {
                continue;
            }

            if (!plan.Offsets.TryGetValue(n, out long offset))
            {
                Fail($"object {n} has no offset");
            }

            byte[] expected = Encoding.ASCII.GetBytes(n.ToString(CultureInfo.InvariantCulture) + " 0 obj");
            if (!StartsWith(file, offset, expected))
            {
                Fail($"the xref offset of object {n} does not point at it");
            }
        }

        // The final startxref points at the first-page xref; /T at the EOL before entry 0.
        if (!StartsWith(file, plan.FirstXrefOffset, Encoding.ASCII.GetBytes("xref\n")) ||
            !StartsWith(file, plan.MainXrefOffset, Encoding.ASCII.GetBytes("xref\n")))
        {
            Fail("a cross-reference section is not where it should be");
        }

        // Entry 0 heads the free list: "nnnnnnnnnn 65535 f", where n is the next free object.
        if (file[plan.T] != (byte)'\n' ||
            !StartsWith(file, plan.T + 11, Encoding.ASCII.GetBytes(" 65535 f")))
        {
            Fail("/T does not precede entry 0 of the main cross-reference table");
        }

        string tail = Encoding.ASCII.GetString(file, (int)Math.Max(0, file.Length - 40), (int)Math.Min(40, file.Length));
        if (!tail.EndsWith(
                "startxref\n" + plan.FirstXrefOffset.ToString(CultureInfo.InvariantCulture) + "\n%%EOF\n",
                StringComparison.Ordinal))
        {
            Fail("the final startxref does not point at the first-page cross-reference table");
        }

        // The hint tables decode back to the layout that was written.
        List<PageHintEntry> pages = PageHintTable.Decode(plan.HintBody, plan.PageCount, out PageOffsetHintHeader? ph);
        List<SharedObjectGroupEntry> groups = PageHintTable.DecodeShared(plan.HintBody, plan.SharedTableOffset, out SharedObjectHintHeader? sh);
        if (ph is null || sh is null || pages.Count != plan.PageCount || groups.Count != plan.SharedGroups.Count)
        {
            Fail("the hint tables do not decode");
        }

        long pageStart = ph!.FirstPageObjectLocation;
        int pageObject = plan.LinDictNumber + 1 + plan.Part4.Count;
        for (int k = 0; k < plan.PageCount; k++)
        {
            PageHintEntry e = pages[k];
            PageHintEntry want = plan.PageHints[k];
            if (e.ObjectCount != want.ObjectCount || e.LengthInBytes != want.LengthInBytes ||
                e.ContentStreamOffset != want.ContentStreamOffset || e.ContentStreamLength != want.ContentStreamLength ||
                e.SharedObjectIdentifiers.Count != want.SharedObjectIdentifiers.Count)
            {
                Fail($"the page offset hints for page {k + 1} do not decode as written");
            }

            // Each page starts with its page object, at the location the hints
            // imply, and its objects are numbered consecutively.
            if (k == 1)
            {
                pageObject = 1;
                pageStart = HintLocation(plan, plan.Offsets[1]);
            }

            if (HintLocation(plan, plan.Offsets[pageObject]) != pageStart)
            {
                Fail($"page {k + 1} does not start where the hint tables place it");
            }

            if (k == 0 && pageStart + e.LengthInBytes != plan.FirstPageEnd)
            {
                Fail("the first page does not end at /E");
            }

            pageStart += e.LengthInBytes;
            pageObject += e.ObjectCount;
        }

        for (int g = 0; g < groups.Count; g++)
        {
            if (groups[g].LengthInBytes != plan.SharedGroups[g].LengthInBytes ||
                groups[g].ObjectCount != plan.SharedGroups[g].ObjectCount)
            {
                Fail($"shared object group {g} does not decode as written");
            }
        }

        if (sh!.FirstPageEntryCount != (uint)plan.FirstPage.Count)
        {
            Fail("the shared object hint table's first-page count is wrong");
        }
    }

    private static bool StartsWith(byte[] file, long offset, byte[] expected)
    {
        if (offset < 0 || offset + expected.Length > file.LongLength)
        {
            return false;
        }

        for (int i = 0; i < expected.Length; i++)
        {
            if (file[offset + i] != expected[i])
            {
                return false;
            }
        }

        return true;
    }

    private static void Fail(string reason)
    {
        throw new LinearizedWriteNotSupportedException(
            "The linearized layout failed its self-check (" + reason + "); nothing was written.");
    }
}
