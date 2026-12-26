// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.37.0 (D-522) — test-only tool
//
// Greedy reduction of a PDF object graph. Each step makes one small change to
// the input — empties a stream, drops a dictionary entry, or drops an array
// element — and keeps it only if the oracle still says the property holds.
// Steps repeat until a full pass changes nothing. The engine knows nothing
// about qpdf; Program.cs supplies the oracle.

using System;
using System.Collections.Generic;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;

namespace Chuvadi.Pdf.Tools.LinearizeShrink;

/// <summary>A graph of indirect objects rooted at the catalog.</summary>
internal sealed class ObjectGraph
{
    public ObjectGraph(PdfReference root, Dictionary<PdfObjectId, PdfPrimitive> objects)
    {
        Root = root;
        Objects = objects;
    }

    public PdfReference Root { get; }

    public Dictionary<PdfObjectId, PdfPrimitive> Objects { get; }

    /// <summary>The objects reachable from the root, in object-number order.</summary>
    public List<PdfIndirectObject> Reachable()
    {
        HashSet<PdfObjectId> seen = new HashSet<PdfObjectId>();
        Stack<PdfPrimitive> stack = new Stack<PdfPrimitive>();
        stack.Push(Root);
        while (stack.Count > 0)
        {
            PdfPrimitive value = stack.Pop();
            switch (value)
            {
                case PdfReference r:
                    if (Objects.TryGetValue(r.ObjectId, out PdfPrimitive? target) && seen.Add(r.ObjectId))
                    {
                        stack.Push(target);
                    }

                    break;
                case PdfArray a:
                    foreach (PdfPrimitive item in a)
                    {
                        stack.Push(item);
                    }

                    break;
                case PdfDictionary d:
                    foreach (KeyValuePair<PdfName, PdfPrimitive> kvp in d)
                    {
                        stack.Push(kvp.Value);
                    }

                    break;
                case PdfStream s:
                    stack.Push(s.Dictionary);
                    break;
            }
        }

        List<PdfObjectId> ids = new List<PdfObjectId>(seen);
        ids.Sort((x, y) => x.CompareTo(y));
        List<PdfIndirectObject> result = new List<PdfIndirectObject>(ids.Count);
        foreach (PdfObjectId id in ids)
        {
            result.Add(new PdfIndirectObject(id, Objects[id]));
        }

        return result;
    }
}

/// <summary>Greedy one-step reducer over an <see cref="ObjectGraph"/>.</summary>
internal sealed class Shrinker
{
    // Entries whose removal breaks the page tree rather than narrowing a
    // finding: a reduced file must still be a document with pages.
    private static readonly HashSet<string> TreeKeys = new HashSet<string>(StringComparer.Ordinal)
    {
        "Type", "Pages", "Kids", "Count", "Length",
    };

    // Arrays whose elements are coordinates, not references worth dropping.
    private static readonly HashSet<string> NumericArrayKeys = new HashSet<string>(StringComparer.Ordinal)
    {
        "MediaBox", "CropBox", "BBox", "Rect", "Matrix", "Kids",
    };

    private readonly Func<ObjectGraph, bool> _stillFails;
    private readonly int _maxTrials;

    public Shrinker(Func<ObjectGraph, bool> stillFails, int maxTrials)
    {
        _stillFails = stillFails;
        _maxTrials = maxTrials;
    }

    public int Trials { get; private set; }

    public int Kept { get; private set; }

    /// <summary>Reduces the graph in place; returns the number of passes made.</summary>
    public int Run(ObjectGraph graph, Action<string> log)
    {
        int pass = 0;
        bool changed = true;
        while (changed && Trials < _maxTrials)
        {
            changed = false;
            pass++;
            List<PdfObjectId> ids = new List<PdfObjectId>(graph.Objects.Keys);
            ids.Sort((x, y) => x.CompareTo(y));
            foreach (PdfObjectId id in ids)
            {
                if (!graph.Objects.ContainsKey(id) || graph.Root.ObjectId == id)
                {
                    continue;
                }

                changed |= EmptyStream(graph, id);
                changed |= DropEntries(graph, id);
                changed |= DropArrayElements(graph, id);
            }

            // The catalog last: its entries are the widest cuts.
            changed |= DropEntries(graph, graph.Root.ObjectId);
            log($"pass {pass}: {graph.Reachable().Count} objects reachable, {Trials} trials, {Kept} steps kept");
        }

        return pass;
    }

    private bool Try(ObjectGraph graph, PdfObjectId id, PdfPrimitive candidate)
    {
        if (Trials >= _maxTrials)
        {
            return false;
        }

        Trials++;
        PdfPrimitive before = graph.Objects[id];
        graph.Objects[id] = candidate;
        if (_stillFails(graph))
        {
            Kept++;
            return true;
        }

        graph.Objects[id] = before;
        return false;
    }

    private bool EmptyStream(ObjectGraph graph, PdfObjectId id)
    {
        if (graph.Objects[id] is not PdfStream s || s.RawBytes.Length == 0)
        {
            return false;
        }

        PdfDictionary d = new PdfDictionary();
        foreach (KeyValuePair<PdfName, PdfPrimitive> kvp in s.Dictionary)
        {
            if (kvp.Key.Value != "Filter" && kvp.Key.Value != "DecodeParms")
            {
                d.Set(kvp.Key, kvp.Value);
            }
        }

        return Try(graph, id, new PdfStream(d, Array.Empty<byte>()));
    }

    private bool DropEntries(ObjectGraph graph, PdfObjectId id)
    {
        bool changed = false;
        PdfDictionary? dict = DictionaryOf(graph.Objects[id]);
        if (dict is null)
        {
            return false;
        }

        bool treeNode = IsTreeNode(dict);
        foreach (PdfName key in new List<PdfName>(dict.Keys))
        {
            if (TreeKeys.Contains(key.Value) || (treeNode && key.Value == "Parent"))
            {
                continue;
            }

            changed |= Try(graph, id, Replace(graph.Objects[id], d => _ = d.Remove(key)));
        }

        return changed;
    }

    private bool DropArrayElements(ObjectGraph graph, PdfObjectId id)
    {
        bool changed = false;
        if (graph.Objects[id] is PdfArray)
        {
            for (int i = ((PdfArray)graph.Objects[id]).Count - 1; i >= 0; i--)
            {
                PdfArray current = (PdfArray)graph.Objects[id];
                if (i < current.Count)
                {
                    changed |= Try(graph, id, Without(current, i));
                }
            }

            return changed;
        }

        PdfDictionary? dict = DictionaryOf(graph.Objects[id]);
        if (dict is null)
        {
            return false;
        }

        foreach (PdfName key in new List<PdfName>(dict.Keys))
        {
            if (NumericArrayKeys.Contains(key.Value) || dict[key] is not PdfArray inner)
            {
                continue;
            }

            for (int i = inner.Count - 1; i >= 0; i--)
            {
                PdfDictionary currentDict = DictionaryOf(graph.Objects[id])!;
                if (currentDict.GetArray(key) is not PdfArray currentArray || i >= currentArray.Count)
                {
                    continue;
                }

                PdfArray reduced = Without(currentArray, i);
                changed |= Try(graph, id, Replace(graph.Objects[id], d => d.Set(key, reduced)));
            }
        }

        return changed;
    }

    private static bool IsTreeNode(PdfDictionary d)
    {
        PdfName? type = d.Type;
        return type is not null && (type.Value == "Page" || type.Value == "Pages");
    }

    private static PdfDictionary? DictionaryOf(PdfPrimitive value)
    {
        return value is PdfStream s ? s.Dictionary : value as PdfDictionary;
    }

    // A copy of the object with its (stream) dictionary changed by edit.
    private static PdfPrimitive Replace(PdfPrimitive value, Action<PdfDictionary> edit)
    {
        PdfDictionary source = DictionaryOf(value)!;
        PdfDictionary copy = new PdfDictionary(source.Count);
        foreach (KeyValuePair<PdfName, PdfPrimitive> kvp in source)
        {
            copy.Set(kvp.Key, kvp.Value);
        }

        edit(copy);
        return value is PdfStream s ? new PdfStream(copy, s.RawBytes) : copy;
    }

    private static PdfArray Without(PdfArray array, int index)
    {
        PdfArray copy = new PdfArray(array.Count);
        for (int i = 0; i < array.Count; i++)
        {
            if (i != index)
            {
                copy.Add(array[i]);
            }
        }

        return copy;
    }
}
