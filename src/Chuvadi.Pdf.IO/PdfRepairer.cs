// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §7.5 — File structure, §7.5.7 — Object streams,
//        §7.5.8 — Cross-reference streams
// PHASE: Phase 1 — Chuvadi.Pdf.IO; 3.32.1 (D-280) — the repair used by
//        PdfOpenOptions.RepairIfDamaged keeps the encryption entries and adds
//        no metadata.
// Reconstructs a damaged PDF by scanning the raw bytes for every object,
// rebuilding the trailer, and re-emitting a clean classic-xref file.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Chuvadi.Pdf.Filters;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;

namespace Chuvadi.Pdf.IO;

/// <summary>
/// Repairs structurally damaged PDFs that standard readers reject — broken or
/// missing cross-reference tables, wrong <c>startxref</c> offsets, missing or
/// corrupt trailers, leading junk before the header, truncated files, and
/// duplicate objects from incremental updates. The original byte offsets are
/// ignored; every <c>N G obj … endobj</c> is located by scanning, objects inside
/// compressed object streams (/ObjStm) and cross-reference streams are recovered,
/// and a clean file with a freshly built classic cross-reference table is written.
/// Repair is best-effort: it always emits the best file it can and reports what
/// could not be salvaged via <see cref="RepairReport"/> rather than throwing.
/// </summary>
public static class PdfRepairer
{
    // ── 3.36.0 binary-compatibility overloads (D-535, P-1) ──────────────
    /// <summary>Binary-compatibility overload for 3.36.0 callers; forwards to the 3.37.0 signature with its defaults (D-535, P-1).</summary>
    public static RepairReport Repair(Stream input, Stream output) => Repair(input, output, false);

    private static readonly byte[] HeaderMarker = Encoding.ASCII.GetBytes("%PDF-");
    private static readonly byte[] TrailerMarker = Encoding.ASCII.GetBytes("trailer");
    private static readonly byte[] StreamMarker = Encoding.ASCII.GetBytes("stream");
    private static readonly byte[] EndstreamMarker = Encoding.ASCII.GetBytes("endstream");

    /// <summary>
    /// Reconstructs <paramref name="input"/> and writes a repaired PDF to
    /// <paramref name="output"/>.
    /// </summary>
    /// <param name="input">The damaged PDF. Read in full.</param>
    /// <param name="output">Destination for the repaired PDF.</param>
    /// <param name="allowSignatureInvalidation">
    /// When <see langword="false"/> (the default) and the recovered document carries a
    /// digital signature, repair writes <b>no output</b> and returns a report with
    /// <see cref="RepairReport.SignatureRefused"/> set and an explanatory warning,
    /// because repair rewrites and renumbers the whole file, which would invalidate
    /// the signature. Pass <see langword="true"/> to repair it anyway, producing a
    /// file whose signature no longer verifies (the signature dictionary is still
    /// written, over a byte range the rewrite has changed); the report then carries
    /// a warning that the signature was invalidated. Repair keeps its
    /// "report, never throw" contract either way
    /// (3.37.0, D-632, F-2).
    /// </param>
    /// <returns>A report describing what was recovered and rebuilt.</returns>
    public static RepairReport Repair(Stream input, Stream output, bool allowSignatureInvalidation = false)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        return Repair(input, output, forOpening: false, allowSignatureInvalidation);
    }

    /// <summary>
    /// The repair behind <see cref="Repair(Stream, Stream, bool)"/>. With
    /// <paramref name="forOpening"/> (3.32.1, D-280: the in-memory repair of
    /// <c>PdfOpenOptions.RepairIfDamaged</c>) the rebuilt trailer keeps the
    /// file's <c>/Encrypt</c> and <c>/ID</c>, so an encrypted file can still be
    /// decrypted, and no <c>/Info</c> or XMP metadata is added, so the document
    /// opened shows the file's own metadata.
    /// </summary>
    internal static RepairReport Repair(Stream input, Stream output, bool forOpening, bool allowSignatureInvalidation = false)
    {
        byte[] bytes = ReadAllBytes(input);
        List<string> warnings = new List<string>();
        bool signatureRefused = false;

        int headerOffset = IndexOf(bytes, HeaderMarker, 0);
        bool headerRelocated = headerOffset > 0;
        if (headerOffset < 0)
        {
            headerOffset = 0;
            warnings.Add("PDF header (%PDF-) not found; scanning from the start of the file.");
        }

        // Scan for every object definition and parse it; the latest definition of
        // a given number wins, which flattens incremental updates. 3.33.0
        // (ticket 48, D-307): positions are kept, so an object inside an object
        // stream also counts at its stream's position (below).
        Dictionary<int, PdfIndirectObject> objects = new Dictionary<int, PdfIndirectObject>();
        Dictionary<int, long> positions = new Dictionary<int, long>();
        int duplicates = 0;
        bool truncated = false;

        List<long> offsets = ScanObjectOffsets(bytes, headerOffset);
        int oi = 0;
        while (oi < offsets.Count)
        {
            int start = (int)offsets[oi];
            int nextOffset = (oi + 1 < offsets.Count) ? (int)offsets[oi + 1] : bytes.Length;
            int consumedEnd = nextOffset;
            try
            {
                PdfIndirectObject? obj = ParseObject(bytes, start, nextOffset, out bool objTruncated, out consumedEnd);
                if (objTruncated)
                {
                    truncated = true;
                }
                if (obj is not null)
                {
                    int number = obj.Id.ObjectNumber;
                    if (objects.ContainsKey(number))
                    {
                        duplicates++;
                    }
                    objects[number] = obj;
                    positions[number] = start;
                }
            }
            catch (Exception abortCheck) when (!Chuvadi.Pdf.Primitives.PdfWorkScope.IsAbort(abortCheck))
            {
                // Stay permissive: one bad object must not abort the whole repair.
            }

            // Skip any header matches that fell inside a stream just consumed —
            // binary stream data can contain byte runs that look like object headers.
            int next = oi + 1;
            while (next < offsets.Count && offsets[next] < consumedEnd)
            {
                next++;
            }
            oi = next;
        }

        // Recover candidate /Root and /Info from any classic trailer and from any
        // cross-reference stream dictionary.
        TrailerCandidates candidates = new TrailerCandidates();
        ScanClassicTrailers(bytes, candidates);

        // Pull objects out of object streams; capture xref-stream /Root and /Info.
        int fromObjectStreams = 0;
        int objectStreamCount = 0;
        List<PdfIndirectObject> extracted = new List<PdfIndirectObject>();
        List<long> extractedPositions = new List<long>();
        List<int> containerNumbers = new List<int>();
        foreach (KeyValuePair<int, PdfIndirectObject> entry in objects)
        {
            if (entry.Value.Value is not PdfStream stream)
            {
                continue;
            }

            PdfName? type = stream.Dictionary.GetAs<PdfName>(PdfName.Type);
            string typeName = type is null ? string.Empty : type.Value;

            if (string.Equals(typeName, "ObjStm", StringComparison.Ordinal))
            {
                containerNumbers.Add(entry.Key);
                objectStreamCount++;
                int before = extracted.Count;
                ExtractObjectStream(stream, extracted, warnings);
                long containerPosition = positions.TryGetValue(entry.Key, out long p) ? p : 0;
                for (int k = before; k < extracted.Count; k++)
                {
                    extractedPositions.Add(containerPosition);
                }
            }
            else if (string.Equals(typeName, "XRef", StringComparison.Ordinal))
            {
                containerNumbers.Add(entry.Key);
                candidates.Capture(stream.Dictionary);
            }
        }

        // Drop the container objects; a fresh classic xref replaces them.
        for (int i = 0; i < containerNumbers.Count; i++)
        {
            objects.Remove(containerNumbers[i]);
        }

        // Merge extracted objects. 3.33.0 (ticket 48, D-307): every definition
        // is ranked by its position in the file (a compressed object at its
        // object stream's position) and the latest wins, as for direct
        // objects. Incremental updates are appended, so the latest definition
        // is the newest, whether it is direct or compressed. Before 3.33.0 a
        // direct definition always won, even an older one. Within one object
        // stream a later entry wins.
        for (int i = 0; i < containerNumbers.Count; i++)
        {
            positions.Remove(containerNumbers[i]);
        }

        HashSet<int> compressed = new HashSet<int>();
        for (int i = 0; i < extracted.Count; i++)
        {
            int number = extracted[i].Id.ObjectNumber;
            long position = extractedPositions[i];
            if (!positions.TryGetValue(number, out long have)
                || position > have
                || (position == have && compressed.Contains(number)))
            {
                objects[number] = extracted[i];
                positions[number] = position;
                compressed.Add(number);
            }
        }

        foreach (int number in compressed)
        {
            if (objects.ContainsKey(number))
            {
                fromObjectStreams++;
            }
        }

        // Resolve the document catalog.
        bool rootFromCandidate = TryResolveCatalog(candidates.Root, objects, out int rootNumber);
        bool rootRecovered = false;
        if (!rootFromCandidate)
        {
            if (TryFindCatalog(objects, out rootNumber))
            {
                rootRecovered = true;
            }
            else
            {
                rootNumber = -1;
                warnings.Add("No document catalog (/Type /Catalog) was found; the output may not open.");
            }
        }

        // 3.34.0 (#52d): a catalog whose /Pages does not lead to a page tree.
        if (rootNumber >= 0)
        {
            RepairPageTree(objects, positions, rootNumber, warnings);
        }

        // Build a fresh trailer.
        PdfDictionary trailer = new PdfDictionary();
        if (rootNumber >= 0)
        {
            trailer.Set(PdfName.Root, new PdfReference(new PdfObjectId(rootNumber, 0)));
        }

        PdfName infoKey = PdfName.Intern("Info");
        if (candidates.Info is PdfReference infoRef && objects.ContainsKey(infoRef.ObjectId.ObjectNumber))
        {
            trailer.Set(infoKey, new PdfReference(new PdfObjectId(infoRef.ObjectId.ObjectNumber, 0)));
        }

        if (forOpening)
        {
            // Keep the encryption so the objects, copied as they are, can
            // still be decrypted. The /Encrypt dictionary is either direct or
            // an object that was recovered with the rest.
            if (candidates.Encrypt is PdfDictionary
                || (candidates.Encrypt is PdfReference encryptRef && objects.TryGetValue(encryptRef.ObjectId.ObjectNumber, out PdfIndirectObject? encryptObject)
                    && encryptObject.Value is PdfDictionary))
            {
                trailer.Set(PdfName.Intern("Encrypt"), candidates.Encrypt);
                if (objectStreamCount > 0)
                {
                    warnings.Add("The file is encrypted; objects stored in its object streams could not be recovered.");
                }
            }
            else if (candidates.Encrypt is not null)
            {
                // 3.34.0 (#52d): the trailer names an encryption dictionary
                // that is missing or damaged, so nothing can be decrypted.
                // The file is opened as unencrypted; encrypted strings and
                // streams then read as damaged data, and the warning says why.
                warnings.Add("The trailer's /Encrypt does not lead to an encryption dictionary; the file was opened as unencrypted, so any encrypted content cannot be read.");
            }

            if (candidates.Id is PdfArray id)
            {
                trailer.Set(PdfName.Intern("ID"), id);
            }
        }

        List<PdfIndirectObject> finalObjects = new List<PdfIndirectObject>(objects.Values);

        // D-632 (F-2): repair rewrites and renumbers the whole file, which breaks
        // the byte range a signature covers. An explicit repair-to-output of a
        // signed document (never the in-memory repair that merely re-opens a
        // damaged file) refuses by default — writing no output and reporting it —
        // and rewrites only when the caller opts in, mirroring every other write
        // path. Repair keeps its "report, never throw" contract, so the refusal is
        // surfaced through the report (SignatureRefused + a warning), not an
        // exception; the caller's SignedDocumentModificationException on the
        // PdfDocument paths has no counterpart here because repair owns no document.
        if (!forOpening && finalObjects.Count > 0 && PdfWriter.ContainsSignature(finalObjects, trailer))
        {
            if (!allowSignatureInvalidation)
            {
                signatureRefused = true;
                warnings.Add(
                    "The recovered document carries a digital signature; repair rewrites and renumbers the "
                    + "file, which would invalidate it, so no output was written. Pass "
                    + "allowSignatureInvalidation: true to repair it anyway, producing a file whose signature no longer verifies.");
            }
            else
            {
                warnings.Add(
                    "The recovered document carried a digital signature; repair rewrote and renumbered the "
                    + "file and invalidated it.");
            }
        }

        long outStart = output.Position;
        bool wrote = false;
        if (signatureRefused)
        {
            // Refused: leave the output untouched (zero bytes written).
        }
        else if (finalObjects.Count > 0)
        {
            PdfWriter.Write(output, finalObjects, trailer, null, forOpening ? SynthesizedMetadata.None : SynthesizedMetadata.All);
            wrote = true;
        }
        else
        {
            warnings.Add("No objects could be recovered from the input.");
        }

        return new RepairReport
        {
            Repaired = wrote,
            ObjectsRecovered = finalObjects.Count,
            ObjectsFromObjectStreams = fromObjectStreams,
            DuplicateObjectsResolved = duplicates,
            TrailerReconstructed = wrote,
            RootRecovered = rootRecovered,
            CatalogFound = rootNumber >= 0,
            HeaderRelocated = headerRelocated,
            TruncationDetected = truncated,
            SignatureRefused = signatureRefused,
            OriginalByteCount = bytes.Length,
            OutputByteCount = wrote ? output.Position - outStart : 0,
            Warnings = warnings,
        };
    }

    // ── Object scanning ───────────────────────────────────────────────────

    // Finds the byte offset of every "N G obj" header, anchored at a whitespace
    // boundary so binary stream content does not produce false positives.
    private static List<long> ScanObjectOffsets(byte[] b, int start)
    {
        List<long> offsets = new List<long>();
        int i = Math.Max(0, start);
        while (i < b.Length)
        {
            if ((i == 0 || IsWhitespace(b[i - 1])) && IsDigit(b[i])
                && TryMatchObjectHeader(b, i, out int afterObj))
            {
                offsets.Add(i);
                i = afterObj;
            }
            else
            {
                i++;
            }
        }
        return offsets;
    }

    private static bool TryMatchObjectHeader(byte[] b, int i, out int afterObj)
    {
        afterObj = i;
        int p = i;
        if (!ReadDigits(b, ref p))
        {
            return false;
        }
        if (!SkipWhitespace(b, ref p))
        {
            return false;
        }
        if (!ReadDigits(b, ref p))
        {
            return false;
        }
        if (!SkipWhitespace(b, ref p))
        {
            return false;
        }
        if (p + 3 > b.Length || b[p] != (byte)'o' || b[p + 1] != (byte)'b' || b[p + 2] != (byte)'j')
        {
            return false;
        }
        p += 3;
        if (p < b.Length && !IsWhitespace(b[p]) && !IsDelimiter(b[p]))
        {
            return false;
        }
        afterObj = p;
        return true;
    }

    private static bool ReadDigits(byte[] b, ref int p)
    {
        int startDigits = p;
        while (p < b.Length && IsDigit(b[p]) && p - startDigits < 18)
        {
            p++;
        }
        return p > startDigits;
    }

    private static bool SkipWhitespace(byte[] b, ref int p)
    {
        int startWs = p;
        while (p < b.Length && IsWhitespace(b[p]))
        {
            p++;
        }
        return p > startWs;
    }

    // Parses one object at <paramref name="start"/>. Streams are read independently
    // of their declared /Length: the dictionary is parsed in isolation and the raw
    // bytes are taken from after "stream" up to "endstream", scanned without bound.
    // <paramref name="consumedEnd"/> reports the absolute byte position past the
    // object so the caller can prune header matches that fell inside stream binary.
    // True when bytes[from, to) open more dictionaries ("<<") than they close
    // (">>"), so a "stream" keyword at `to` sits inside an open dictionary.
    // Literal strings are skipped; a hex string has no "<<" or ">>".
    private static bool OpensMoreThanItCloses(byte[] bytes, int from, int to)
    {
        int depth = 0;
        int strings = 0;
        for (int i = from; i < to - 1; i++)
        {
            byte b = bytes[i];
            if (b == (byte)'\\')
            {
                i++;
                continue;
            }

            if (b == (byte)'(')
            {
                strings++;
                continue;
            }

            if (b == (byte)')' && strings > 0)
            {
                strings--;
                continue;
            }

            if (strings > 0)
            {
                continue;
            }

            if (b == (byte)'<' && bytes[i + 1] == (byte)'<')
            {
                depth++;
                i++;
            }
            else if (b == (byte)'>' && bytes[i + 1] == (byte)'>')
            {
                depth--;
                i++;
            }
        }

        return depth > 0;
    }

    private static PdfIndirectObject? ParseObject(
        byte[] bytes, int start, int nextOffset, out bool truncated, out int consumedEnd)
    {
        truncated = false;
        consumedEnd = nextOffset;
        int e = Math.Min(nextOffset, bytes.Length);
        int p = start;

        int num = ReadUInt(bytes, ref p);
        if (num < 0)
        {
            return null;
        }
        if (!SkipWhitespace(bytes, ref p))
        {
            return null;
        }
        int gen = ReadUInt(bytes, ref p);
        if (gen < 0)
        {
            return null;
        }
        if (!SkipWhitespace(bytes, ref p))
        {
            return null;
        }
        if (p + 3 > e || bytes[p] != (byte)'o' || bytes[p + 1] != (byte)'b' || bytes[p + 2] != (byte)'j')
        {
            return null;
        }
        p += 3;

        int streamPos = FindStreamKeyword(bytes, p, e);
        if (streamPos < 0)
        {
            // Non-stream object: parse the whole definition within its span.
            using MemoryStream window = new MemoryStream(bytes, start, e - start, writable: false);
            PdfObjectParser parser = new PdfObjectParser(window);
            PdfIndirectObject obj = parser.ReadIndirectObject();
            consumedEnd = nextOffset;
            return obj;
        }

        // Stream object: parse the dictionary in isolation so the parser cannot
        // auto-consume the stream using a corrupt /Length.
        PdfDictionary dict;
        using (MemoryStream dictWindow = new MemoryStream(bytes, p, streamPos - p, writable: false))
        {
            PdfObjectParser dictParser = new PdfObjectParser(dictWindow);
            PdfPrimitive? dictValue;
            try
            {
                dictValue = dictParser.ReadValue();
            }
            catch (PdfParseException)
            {
                dictValue = null;
            }

            if (dictValue is not PdfDictionary parsed || OpensMoreThanItCloses(bytes, p, streamPos))
            {
                // 3.35.0 (52h): the "stream" found belongs to a stream written
                // directly inside the object's dictionary (as Poppler's
                // mask.pdf does), not to the object itself. The whole object is
                // then read as one value, which reads such a stream in place.
                using MemoryStream window = new MemoryStream(bytes, start, e - start, writable: false);
                PdfIndirectObject whole = new PdfObjectParser(window).ReadIndirectObject();
                consumedEnd = nextOffset;
                return whole;
            }

            dict = parsed;
        }

        int dataStart = streamPos + StreamMarker.Length;
        if (dataStart < bytes.Length && bytes[dataStart] == (byte)'\r')
        {
            dataStart++;
        }
        if (dataStart < bytes.Length && bytes[dataStart] == (byte)'\n')
        {
            dataStart++;
        }

        int endPos = IndexOf(bytes, EndstreamMarker, dataStart);
        if (endPos < 0)
        {
            // Truncated stream: salvage whatever bytes remain.
            truncated = true;
            endPos = bytes.Length;
            consumedEnd = bytes.Length;
        }
        else
        {
            consumedEnd = endPos + EndstreamMarker.Length;
        }

        int dataEnd = endPos;
        while (dataEnd > dataStart && (bytes[dataEnd - 1] == (byte)'\n' || bytes[dataEnd - 1] == (byte)'\r'))
        {
            dataEnd--;
        }

        byte[] raw = new byte[dataEnd - dataStart];
        Array.Copy(bytes, dataStart, raw, 0, raw.Length);
        return new PdfIndirectObject(new PdfObjectId(num, gen), new PdfStream(dict, raw));
    }

    private static int ReadUInt(byte[] b, ref int p)
    {
        int startDigits = p;
        long value = 0;
        while (p < b.Length && IsDigit(b[p]) && p - startDigits < 18)
        {
            value = (value * 10) + (b[p] - (byte)'0');
            p++;
        }
        if (p == startDigits || value > int.MaxValue)
        {
            return -1;
        }
        return (int)value;
    }

    // Finds a real "stream" keyword: preceded by whitespace or '>' and followed by
    // an end-of-line, which distinguishes it from the word appearing inside a name
    // or string in the dictionary.
    private static int FindStreamKeyword(byte[] b, int from, int end)
    {
        int limit = Math.Min(end, b.Length);
        for (int i = Math.Max(0, from); i + StreamMarker.Length <= limit; i++)
        {
            bool match = true;
            for (int k = 0; k < StreamMarker.Length; k++)
            {
                if (b[i + k] != StreamMarker[k])
                {
                    match = false;
                    break;
                }
            }
            if (!match)
            {
                continue;
            }
            byte prev = i > 0 ? b[i - 1] : (byte)'\n';
            if (!IsWhitespace(prev) && prev != (byte)'>')
            {
                continue;
            }
            int after = i + StreamMarker.Length;
            if (after < b.Length && (b[after] == (byte)'\r' || b[after] == (byte)'\n'))
            {
                return i;
            }
        }
        return -1;
    }

    // ── Trailer / catalog recovery ────────────────────────────────────────

    private static void ScanClassicTrailers(byte[] bytes, TrailerCandidates candidates)
    {
        int from = 0;
        using MemoryStream view = new MemoryStream(bytes, writable: false);
        while (true)
        {
            int at = IndexOf(bytes, TrailerMarker, from);
            if (at < 0)
            {
                break;
            }
            from = at + TrailerMarker.Length;
            try
            {
                PdfObjectParser parser = new PdfObjectParser(view);
                parser.Seek(at + TrailerMarker.Length);
                PdfPrimitive value = parser.ReadValue();
                if (value is PdfDictionary dict)
                {
                    candidates.Capture(dict);
                }
            }
            catch (Exception abortCheck) when (!Chuvadi.Pdf.Primitives.PdfWorkScope.IsAbort(abortCheck))
            {
                // Damaged trailer dictionary: ignore and keep scanning.
            }
        }
    }

    // The last /Root, /Info, /Encrypt and /ID seen in any trailer or
    // cross-reference stream dictionary.
    private sealed class TrailerCandidates
    {
        internal PdfPrimitive? Root { get; private set; }

        internal PdfPrimitive? Info { get; private set; }

        internal PdfPrimitive? Encrypt { get; private set; }

        internal PdfPrimitive? Id { get; private set; }

        internal void Capture(PdfDictionary dict)
        {
            if (dict.TryGetValue(PdfName.Root, out PdfPrimitive? rootValue) && rootValue is PdfReference)
            {
                Root = rootValue;
            }

            if (dict.TryGetValue(PdfName.Intern("Info"), out PdfPrimitive? infoValue) && infoValue is PdfReference)
            {
                Info = infoValue;
            }

            if (dict.TryGetValue(PdfName.Intern("Encrypt"), out PdfPrimitive? encryptValue) && encryptValue is PdfReference or PdfDictionary)
            {
                Encrypt = encryptValue;
            }

            if (dict.TryGetValue(PdfName.Intern("ID"), out PdfPrimitive? idValue) && idValue is PdfArray)
            {
                Id = idValue;
            }
        }
    }

    private static bool TryResolveCatalog(
        PdfPrimitive? candidate, Dictionary<int, PdfIndirectObject> objects, out int number)
    {
        number = -1;
        if (candidate is not PdfReference reference)
        {
            return false;
        }
        if (!objects.TryGetValue(reference.ObjectId.ObjectNumber, out PdfIndirectObject? obj))
        {
            return false;
        }
        if (obj.Value is PdfDictionary dict && IsCatalog(dict))
        {
            number = reference.ObjectId.ObjectNumber;
            return true;
        }
        return false;
    }

    private static bool TryFindCatalog(Dictionary<int, PdfIndirectObject> objects, out int number)
    {
        number = -1;
        foreach (KeyValuePair<int, PdfIndirectObject> entry in objects)
        {
            if (entry.Value.Value is PdfDictionary dict && IsCatalog(dict))
            {
                if (entry.Key > number)
                {
                    number = entry.Key;
                }
            }
        }
        return number >= 0;
    }

    // The page-tree entries a page inherits (PDF 32000-1:2008 Table 30).
    private static readonly string[] InheritableKeys = ["Resources", "MediaBox", "CropBox", "Rotate"];

    // Points a catalog whose /Pages does not resolve to a page-tree node at
    // the file's only parentless /Pages node, or else at a new node listing
    // every /Page object in file order (each page first takes the entries it
    // inherited from its old parents).
    private static void RepairPageTree(
        Dictionary<int, PdfIndirectObject> objects, Dictionary<int, long> positions, int rootNumber, List<string> warnings)
    {
        if (objects[rootNumber].Value is not PdfDictionary catalog)
        {
            return;
        }

        PdfDictionary? Resolve(PdfPrimitive? p) =>
            p is PdfReference r && objects.TryGetValue(r.ObjectId.ObjectNumber, out PdfIndirectObject? o) ? o.Value as PdfDictionary : p as PdfDictionary;
        bool IsType(PdfDictionary d, string type) => d.GetAs<PdfName>(PdfName.Type)?.Value == type;

        catalog.TryGetValue(PdfName.Pages, out PdfPrimitive? pagesPrim);
        if (Resolve(pagesPrim) is PdfDictionary existing && IsType(existing, "Pages"))
        {
            return;
        }

        List<int> roots = new List<int>();
        List<(long Position, int Number)> pages = new List<(long, int)>();
        foreach (KeyValuePair<int, PdfIndirectObject> entry in objects)
        {
            if (entry.Value.Value is not PdfDictionary d)
            {
                continue;
            }

            if (IsType(d, "Pages") && Resolve(d.TryGetValue(PdfName.Parent, out PdfPrimitive? pp) ? pp : null) is null)
            {
                roots.Add(entry.Key);
            }
            else if (IsType(d, "Page"))
            {
                pages.Add((positions.TryGetValue(entry.Key, out long at) ? at : 0, entry.Key));
            }
        }

        if (roots.Count == 1)
        {
            catalog.Set(PdfName.Pages, new PdfReference(new PdfObjectId(roots[0], 0)));
            warnings.Add(string.Create(CultureInfo.InvariantCulture,
                $"The catalog's /Pages did not lead to a page tree; the page tree at object {roots[0]} was used."));
            return;
        }

        if (pages.Count == 0)
        {
            return;
        }

        pages.Sort();
        int newNumber = 1;
        foreach (int n in objects.Keys)
        {
            newNumber = Math.Max(newNumber, n + 1);
        }

        PdfObjectId newId = new PdfObjectId(newNumber, 0);
        PdfArray kids = new PdfArray();
        foreach ((long _, int number) in pages)
        {
            PdfDictionary page = (PdfDictionary)objects[number].Value;
            HashSet<PdfDictionary> seen = new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance);
            PdfDictionary? parent = Resolve(page.TryGetValue(PdfName.Parent, out PdfPrimitive? pp) ? pp : null);
            while (parent is not null && seen.Add(parent))
            {
                foreach (string key in InheritableKeys)
                {
                    PdfName name = PdfName.Intern(key);
                    if (!page.ContainsKey(name) && parent.TryGetValue(name, out PdfPrimitive? value))
                    {
                        page.Set(name, value);
                    }
                }

                parent = Resolve(parent.TryGetValue(PdfName.Parent, out PdfPrimitive? up) ? up : null);
            }

            page.Set(PdfName.Parent, new PdfReference(newId));
            kids.Add(new PdfReference(new PdfObjectId(number, 0)));
        }

        PdfDictionary root = new PdfDictionary();
        root.Set(PdfName.Type, PdfName.Intern("Pages"));
        root.Set(PdfName.Kids, kids);
        root.Set(PdfName.Count, kids.Count);
        objects[newNumber] = new PdfIndirectObject(newId, root);
        positions[newNumber] = long.MaxValue;
        catalog.Set(PdfName.Pages, new PdfReference(newId));
        warnings.Add(string.Create(CultureInfo.InvariantCulture,
            $"The catalog's /Pages did not lead to a page tree; a new one lists the {kids.Count} page objects found, in file order."));
    }

    private static bool IsCatalog(PdfDictionary dict)
    {
        PdfName? type = dict.GetAs<PdfName>(PdfName.Type);
        return type is not null && string.Equals(type.Value, "Catalog", StringComparison.Ordinal);
    }

    // ── Object-stream recovery ────────────────────────────────────────────

    private static void ExtractObjectStream(
        PdfStream stream, List<PdfIndirectObject> output, List<string> warnings)
    {
        try
        {
            byte[] payload;
            try
            {
                payload = ObjectStreamReader.Decode(stream.Dictionary, stream.RawBytes);
            }
            catch (FilterException damaged) when (damaged.PartialOutput is { Length: > 0 } partial)
            {
                // 3.34.0 (#52d): recover the objects stored in the part that
                // decoded; each one is read separately below, and one cut
                // short by the damage is skipped.
                payload = partial;
                warnings.Add("An object stream (/ObjStm) is damaged; the objects stored before the damage were recovered. " + damaged.Message);
            }

            PdfInteger? countValue = stream.Dictionary.GetAs<PdfInteger>(PdfName.Intern("N"));
            PdfInteger? firstValue = stream.Dictionary.GetAs<PdfInteger>(PdfName.Intern("First"));
            if (countValue is null || firstValue is null)
            {
                return;
            }

            int count = countValue.Value;
            int first = firstValue.Value;
            if (count <= 0 || first < 0 || first > payload.Length)
            {
                return;
            }

            using MemoryStream view = new MemoryStream(payload, writable: false);
            PdfObjectParser headerParser = new PdfObjectParser(view);
            headerParser.Seek(0);

            int[] numbers = new int[count];
            int[] relativeOffsets = new int[count];
            for (int i = 0; i < count; i++)
            {
                PdfPrimitive numValue = headerParser.ReadValue();
                PdfPrimitive offValue = headerParser.ReadValue();
                if (numValue is not PdfInteger num || offValue is not PdfInteger off)
                {
                    return;
                }
                numbers[i] = num.Value;
                relativeOffsets[i] = off.Value;
            }

            for (int i = 0; i < count; i++)
            {
                long absolute = (long)first + relativeOffsets[i];
                if (absolute < 0 || absolute > payload.Length)
                {
                    continue;
                }
                try
                {
                    PdfObjectParser valueParser = new PdfObjectParser(view);
                    valueParser.Seek(absolute);
                    PdfPrimitive value = valueParser.ReadValue();
                    output.Add(new PdfIndirectObject(new PdfObjectId(numbers[i], 0), value));
                }
                catch (Exception abortCheck) when (!Chuvadi.Pdf.Primitives.PdfWorkScope.IsAbort(abortCheck))
                {
                    // Skip an unreadable compressed object; recover the rest.
                }
            }
        }
        catch (Exception abortCheck) when (!Chuvadi.Pdf.Primitives.PdfWorkScope.IsAbort(abortCheck))
        {
            warnings.Add("An object stream (/ObjStm) could not be decoded; its objects were not recovered.");
        }
    }

    // ── Byte helpers ──────────────────────────────────────────────────────

    private static byte[] ReadAllBytes(Stream input)
    {
        if (input is MemoryStream existing)
        {
            return existing.ToArray();
        }

        using MemoryStream buffer = new MemoryStream();
        input.CopyTo(buffer);
        return buffer.ToArray();
    }

    private static int IndexOf(byte[] haystack, byte[] needle, int start)
    {
        if (needle.Length == 0 || haystack.Length < needle.Length)
        {
            return -1;
        }
        int last = haystack.Length - needle.Length;
        for (int i = Math.Max(0, start); i <= last; i++)
        {
            int j = 0;
            while (j < needle.Length && haystack[i + j] == needle[j])
            {
                j++;
            }
            if (j == needle.Length)
            {
                return i;
            }
        }
        return -1;
    }

    private static bool IsDigit(byte b)
    {
        return b >= (byte)'0' && b <= (byte)'9';
    }

    private static bool IsWhitespace(byte b)
    {
        return b == 0x00 || b == 0x09 || b == 0x0A || b == 0x0C || b == 0x0D || b == 0x20;
    }

    private static bool IsDelimiter(byte b)
    {
        return b == (byte)'(' || b == (byte)')' || b == (byte)'<' || b == (byte)'>'
            || b == (byte)'[' || b == (byte)']' || b == (byte)'{' || b == (byte)'}'
            || b == (byte)'/' || b == (byte)'%';
    }
}
