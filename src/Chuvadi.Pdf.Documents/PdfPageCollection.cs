// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §7.7.3 — Page tree
// PHASE: Phase 1 — Chuvadi.Pdf.Documents
// Lazy, index-based access to a PDF document's pages.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;

namespace Chuvadi.Pdf.Documents;

/// <summary>
/// Provides lazy, random-access to the pages of a PDF document.
/// </summary>
/// <remarks>
/// The PDF page tree is a balanced tree of /Pages nodes with /Page leaves.
/// <see cref="PdfPageCollection"/> traverses this tree on demand, caching
/// resolved pages after the first access.
///
/// <see cref="Count"/> is read directly from the root /Pages node's /Count
/// entry — it does not require traversing the tree.
///
/// PDF 32000-1:2008 §7.7.3 — Page tree.
/// </remarks>
public sealed class PdfPageCollection : IReadOnlyList<PdfPage>
{
    /// <summary>
    /// Maximum depth of recursion through the page tree. PDF 32000-1 does
    /// not mandate a maximum, but real-world documents use depth 1–5; even
    /// large balanced trees stay well under this limit. Any document that
    /// exceeds it is either malformed (cyclic /Kids reference) or pathological
    /// (deliberately deep to exhaust the stack). Either way we reject it.
    /// </summary>
    private const int MaxPageTreeDepth = 1024;

    private readonly PdfDictionary _pagesRoot;
    private readonly IPdfObjectResolver _resolver;
    private readonly Dictionary<int, PdfPage> _cache = new Dictionary<int, PdfPage>();
    private readonly int _count;
    private readonly Func<OptionalContentVisibility>? _optionalContent;
    private readonly Func<PdfDictionary?>? _structTreeRoot;
    private readonly Func<PdfDictionary?>? _acroForm;
    private readonly Action<string>? _warn;

    // 3.34.0 (#52g): the pages found by walking a page tree that loops back
    // on itself, when the document was opened with RepairIfDamaged; null
    // otherwise (pages are found through /Count).
    private readonly List<PdfDictionary>? _walked;

    // 3.34.0 (#52g): the warning for a /Kids entry that leads back to one of
    // its own ancestors.
    private const string LoopWarning =
        "The page tree loops back on itself: a /Kids entry leads to one of its own ancestors. That entry was skipped.";

    private const string NoKidsWarning =
        "A page tree node has no /Kids array; it holds no pages.";

    private static string BadKidWarning(int index) =>
        string.Create(CultureInfo.InvariantCulture, $"Page tree /Kids[{index}] is not a dictionary; that entry was skipped.");

    internal PdfPageCollection(
        PdfDictionary pagesRoot, IPdfObjectResolver resolver,
        Func<OptionalContentVisibility>? optionalContent = null,
        Func<PdfDictionary?>? structTreeRoot = null,
        Func<PdfDictionary?>? acroForm = null,
        Action<string>? warn = null,
        bool walkIfLooped = false,
        int objectCeiling = 0)
    {
        _structTreeRoot = structTreeRoot;
        _acroForm = acroForm;
        _pagesRoot = pagesRoot ?? throw new ArgumentNullException(nameof(pagesRoot));
        _resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
        _optionalContent = optionalContent;
        _warn = warn;

        // /Count is untrusted input: a negative value counts as no pages, and
        // nothing is allocated per page until it is accessed.
        _count = Math.Max(0, CountOf(_pagesRoot));

        // IO-02 (3.37.0, D-434): /Count is attacker-controlled and Count is
        // reported from it without traversing the tree. A file cannot hold more
        // page leaves than it declares indirect objects, so a /Count above that
        // object ceiling (the trailer /Size) is provably false — without this a
        // tiny file claiming /Count 5000000 has callers allocate for five
        // million pages. When the claim exceeds the ceiling the real count comes
        // from walking the tree once (bounded by the depth guard and the cycle
        // check), the same correction the loop case makes. Honest files (/Count
        // within the ceiling) never walk here, so lazy open is preserved.
        bool countExceedsCeiling = objectCeiling > 0 && _count > objectCeiling;

        if (walkIfLooped || countExceedsCeiling)
        {
            // 3.34.0 (#52g): with RepairIfDamaged the tree is walked once;
            // when it loops, the pages found are the document's pages and
            // /Count is not used. 3.37.0 (IO-02): the same single walk also
            // corrects an implausibly large /Count.
            bool looped = false;
            List<PdfDictionary> leaves = new List<PdfDictionary>();
            try
            {
                foreach (PdfDictionary leaf in WalkPageDictionaries(_pagesRoot, 0, new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance), () => looped = true))
                {
                    leaves.Add(leaf);
                }
            }
            catch (Exception ex) when (ex is PdfCorruptionException or PdfParseException)
            {
                // Damaged in another way: pages are found through /Count, as
                // without RepairIfDamaged, and fail when they are reached.
                // 3.35.0 (B8): a kid whose object cannot be read is such a
                // case too; before, it failed the open (stressful-0123).
                looped = false;
            }

            if (looped)
            {
                _walked = leaves;
                _warn?.Invoke(string.Create(CultureInfo.InvariantCulture,
                    $"The page tree loops back on itself; the looping /Kids entries were skipped and the pages counted by walking the tree: {leaves.Count} page(s), where /Count says {_count}."));
                _count = leaves.Count;
            }
            else if (countExceedsCeiling)
            {
                // IO-02: the walk reached the real pages (the reachable count,
                // never the fabricated number). If the walk was cut short by
                // damage this is the reachable prefix — still fail-closed, as it
                // never over-reports.
                _walked = leaves;
                _warn?.Invoke(string.Create(CultureInfo.InvariantCulture,
                    $"The page tree's /Count ({_count}) exceeds the {objectCeiling} object(s) the file declares; counted {leaves.Count} page(s) by walking the tree."));
                _count = leaves.Count;
            }
        }
    }

    /// <summary>Gets the total number of pages in the document.</summary>
    public int Count => _count;

    /// <summary>
    /// Gets the page at the given zero-based index.
    /// Pages are loaded lazily from the page tree.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <paramref name="index"/> is outside [0, Count).
    /// </exception>
    public PdfPage this[int index]
    {
        get
        {
            if (index < 0 || index >= Count)
            {
                throw new ArgumentOutOfRangeException(nameof(index),
                    $"Page index {index} is out of range [0, {Count}).");
            }

            if (!_cache.TryGetValue(index, out PdfPage? page))
            {
                page = _walked is not null
                    ? NewPage(_walked[index], index)
                    : FindPage(_pagesRoot, index, 0, 0, new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance));
                _cache[index] = page;
            }

            return page;
        }
    }

    /// <inheritdoc/>
    public IEnumerator<PdfPage> GetEnumerator()
    {
        for (int i = 0; i < Count; i++)
        {
            yield return this[i];
        }
    }

    /// <summary>
    /// Enumerates every page in document order <b>without retaining them</b>,
    /// for constant-memory traversal of very large documents.
    /// </summary>
    /// <remarks>
    /// Unlike <see cref="GetEnumerator"/> and the indexer — which cache each
    /// page so repeated access is cheap — this method walks the page tree once
    /// and yields freshly-constructed <see cref="PdfPage"/> instances that are
    /// not stored in the collection's cache. A full pass over a 10,000-page
    /// document therefore holds only the current page in memory rather than all
    /// of them. Use it for one-shot streaming work (export every page, extract
    /// all text) where you do not need random access afterwards; use the
    /// indexer when you will revisit pages.
    /// </remarks>
    /// <returns>The document's pages, in order, one at a time.</returns>
    public IEnumerable<PdfPage> EnumerateStreaming()
    {
        int index = 0;
        IEnumerable<PdfDictionary> leaves = _walked
            ?? WalkPageDictionaries(_pagesRoot, 0, new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance), () => _warn?.Invoke(LoopWarning));
        foreach (PdfDictionary leaf in leaves)
        {
            yield return NewPage(leaf, index);
            index++;
        }
    }

    private PdfPage NewPage(PdfDictionary dict, int index) =>
        new PdfPage(dict, _resolver, index, _optionalContent, _structTreeRoot, _acroForm, _warn);

    /// <summary>
    /// Yields the leaf /Page dictionaries under <paramref name="node"/> in
    /// document order, recursing through intermediate /Pages nodes. Mirrors the
    /// traversal in <see cref="FindPage"/> but streams every leaf instead of
    /// stopping at one index, and allocates nothing per page.
    /// </summary>
    private IEnumerable<PdfDictionary> WalkPageDictionaries(
        PdfDictionary node, int depth, HashSet<PdfDictionary> ancestors, Action onLoop)
    {
        // 3.36.0 (D-430): iterative with an explicit stack instead of recursive
        // yield, so a deep page tree cannot exhaust the call stack. Same document
        // order, self/ancestor cycle guard, depth bound, warnings and exception
        // as the former recursion.
        if (depth > MaxPageTreeDepth)
        {
            throw new PdfCorruptionException(
                $"Page tree depth exceeds maximum ({MaxPageTreeDepth}); " +
                "document may contain a cyclic /Kids reference.");
        }

        // 3.34.0 (Phase B N9): a node without /Kids holds no pages, and a
        // kid that is not a dictionary is skipped, each with a warning; before,
        // either failed the page lookup, as Poppler and MuPDF do not.
        PdfArray? rootKids = KidsOf(node);
        if (rootKids is null)
        {
            _warn?.Invoke(NoKidsWarning);
            yield break;
        }

        Stack<PageWalkFrame> stack = new Stack<PageWalkFrame>();
        stack.Push(new PageWalkFrame(node, rootKids, depth, null));

        while (stack.Count > 0)
        {
            PageWalkFrame frame = stack.Peek();

            if (frame.Index >= frame.Kids.Count)
            {
                if (frame.ParentNode is not null)
                {
                    ancestors.Remove(frame.ParentNode);
                }

                stack.Pop();
                continue;
            }

            int i = frame.Index;
            frame.Index++;

            PdfPrimitive kidRef = frame.Kids.GetAs<PdfPrimitive>(i) ?? PdfNull.Value;
            PdfPrimitive kid = _resolver.Resolve(kidRef);

            if (kid is not PdfDictionary kidDict)
            {
                _warn?.Invoke(BadKidWarning(i));
                continue;
            }

            PageNodeKind kind = Classify(kidDict);

            if (kind == PageNodeKind.Leaf)
            {
                yield return kidDict;
            }
            else if (kind == PageNodeKind.Intermediate)
            {
                // 3.34.0 (#52g): a node that is its own ancestor is skipped.
                if (ReferenceEquals(kidDict, frame.Node) || ancestors.Contains(kidDict))
                {
                    onLoop();
                    continue;
                }

                int childDepth = frame.Depth + 1;
                if (childDepth > MaxPageTreeDepth)
                {
                    throw new PdfCorruptionException(
                        $"Page tree depth exceeds maximum ({MaxPageTreeDepth}); " +
                        "document may contain a cyclic /Kids reference.");
                }

                ancestors.Add(frame.Node);

                PdfArray? subKids = KidsOf(kidDict);
                if (subKids is null)
                {
                    _warn?.Invoke(NoKidsWarning);
                    ancestors.Remove(frame.Node);
                    continue;
                }

                stack.Push(new PageWalkFrame(kidDict, subKids, childDepth, frame.Node));
            }
        }
    }

    // One /Pages node being walked: its /Kids array, its depth, the index of the
    // next kid to visit, and the parent node added to the ancestor set when this
    // frame was pushed (removed when it is popped) — null for the root frame.
    private sealed class PageWalkFrame
    {
        internal PageWalkFrame(PdfDictionary node, PdfArray kids, int depth, PdfDictionary? parentNode)
        {
            Node = node;
            Kids = kids;
            Depth = depth;
            ParentNode = parentNode;
        }

        internal PdfDictionary Node { get; }

        internal PdfArray Kids { get; }

        internal int Depth { get; }

        internal PdfDictionary? ParentNode { get; }

        internal int Index { get; set; }
    }

    /// <inheritdoc/>
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    // 3.35.0 (B8, N9): /Kids and /Count may be indirect references, as any
    // value may (PDF 32000-1:2008 §7.3.10); they are resolved. Before, an
    // indirect /Kids read as missing, so the page could not be found
    // (stressful-0370, where Poppler and MuPDF draw the page).
    private PdfArray? KidsOf(PdfDictionary node) =>
        node.TryGetValue(PdfName.Kids, out PdfPrimitive? kids) ? _resolver.Resolve(kids ?? PdfNull.Value) as PdfArray : null;

    private int CountOf(PdfDictionary node) =>
        node.TryGetValue(PdfName.Count, out PdfPrimitive? count) && _resolver.Resolve(count ?? PdfNull.Value) is PdfInteger value
            ? value.Value
            : 0;

    // DOC-03 (3.37.0, D-434): /Type is required on page tree nodes, but real
    // files omit it. Rather than dropping such a page (the former behaviour:
    // a missing /Type counted toward the offset but was never returned, so the
    // page could not be reached), classify a node by structure when /Type is
    // absent — a node with /Kids is an intermediate /Pages node, otherwise a
    // /Page leaf. A node carrying some other /Type is left unclassified and
    // handled as before.
    private PageNodeKind Classify(PdfDictionary node)
    {
        PdfName? type = node.Type;
        if (type == PdfName.Page)
        {
            return PageNodeKind.Leaf;
        }

        if (type == PdfName.Pages)
        {
            return PageNodeKind.Intermediate;
        }

        if (type is null)
        {
            return KidsOf(node) is not null ? PageNodeKind.Intermediate : PageNodeKind.Leaf;
        }

        return PageNodeKind.Other;
    }

    // How a page tree node is treated during traversal: a page leaf, an
    // intermediate /Pages node to descend into, or some other dictionary that
    // is neither (skipped).
    private enum PageNodeKind
    {
        Leaf,
        Intermediate,
        Other,
    }

    // ── Private: page tree traversal ──────────────────────────────────────

    /// <summary>
    /// Recursively finds the page at document index (<paramref name="targetIndex"/>)
    /// within the subtree rooted at <paramref name="node"/>.
    /// <paramref name="offset"/> is the number of pages before this subtree.
    /// <paramref name="depth"/> is the recursion depth from the page-tree root;
    /// guarded by <see cref="MaxPageTreeDepth"/> to defend against cyclic or
    /// pathologically-deep page trees in malformed input.
    /// PDF 32000-1:2008 §7.7.3 — Page tree nodes.
    /// </summary>
    private PdfPage FindPage(PdfDictionary node, int targetIndex, int offset, int depth, HashSet<PdfDictionary> ancestors)
    {
        // 3.36.0 (D-430): iterative descent (the former recursion was a tail
        // call into the one subtree containing the target), so a deep page tree
        // cannot exhaust the call stack. Same /Count-guided descent, cycle
        // guard, depth bound, warnings and exceptions as before.
        while (true)
        {
            if (depth > MaxPageTreeDepth)
            {
                throw new PdfCorruptionException(
                    $"Page tree depth exceeds maximum ({MaxPageTreeDepth}); " +
                    "document may contain a cyclic /Kids reference.");
            }

            PdfArray? kids = KidsOf(node);
            if (kids is null)
            {
                _warn?.Invoke(NoKidsWarning);
                throw new PdfCorruptionException(
                    $"Page index {targetIndex} not found in page tree (a page tree node has no /Kids array).");
            }

            int localOffset = offset;
            bool descended = false;

            for (int i = 0; i < kids.Count; i++)
            {
                PdfPrimitive kidRef = kids.GetAs<PdfPrimitive>(i) ?? PdfNull.Value;
                PdfPrimitive kid = _resolver.Resolve(kidRef);

                if (kid is not PdfDictionary kidDict)
                {
                    _warn?.Invoke(BadKidWarning(i));
                    continue;
                }

                PageNodeKind kind = Classify(kidDict);

                if (kind == PageNodeKind.Leaf)
                {
                    if (localOffset == targetIndex)
                    {
                        return NewPage(kidDict, targetIndex);
                    }

                    localOffset++;
                }
                else if (kind == PageNodeKind.Intermediate)
                {
                    // 3.34.0 (#52g): a node that is its own ancestor is skipped
                    // and holds no pages.
                    if (ReferenceEquals(kidDict, node) || ancestors.Contains(kidDict))
                    {
                        _warn?.Invoke(LoopWarning);
                        continue;
                    }

                    int subtreeCount = CountOf(kidDict);

                    if (targetIndex < localOffset + subtreeCount)
                    {
                        ancestors.Add(node);
                        node = kidDict;
                        offset = localOffset;
                        depth++;
                        descended = true;
                        break;
                    }

                    localOffset += subtreeCount;
                }
                else
                {
                    // Unknown node type — skip.
                    localOffset++;
                }
            }

            if (descended)
            {
                continue;
            }

            throw new PdfCorruptionException(
                $"Page index {targetIndex} not found in page tree (offset={offset}).");
        }
    }
}
