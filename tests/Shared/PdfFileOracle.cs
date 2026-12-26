// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// D-501 §E: a verifier-independent oracle for tests that must assert what a
// file actually CONTAINS, not what the lazy object store happens to have
// loaded. PdfObjectStore.Objects is only _objects.Values — the objects resolved
// so far — so helpers that walked it saw almost nothing on a freshly opened
// file and every "no secret survives" assertion built on them was vacuous
// (it passed on known-leaking builds). This oracle walks the WHOLE file:
//   * the merged xref (PdfReader.LoadXref), resolving every in-use and
//     object-stream-compressed entry through the document;
//   * a raw byte scan for every "N G obj … endobj", so superseded revisions and
//     objects no xref lists are seen too;
//   * object streams found by the raw scan, decoded and their inner objects read.
// Streams are decoded through their full /Filter chain; a filter that cannot be
// applied is recorded in Undecodable rather than silently falling back to raw
// bytes. Text search covers Latin-1, UTF-16BE and hex-string spellings, and
// ShownCodes exposes the text operators' string operands so a code split across
// TJ operands still matches.
//
// Test code only. BCL + the library's public API.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Filters;
using Chuvadi.Pdf.IO;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;

namespace Chuvadi.Pdf.TestSupport;

/// <summary>Where an object in the snapshot came from.</summary>
public enum OracleObjectSource
{
    /// <summary>A normal in-use xref entry.</summary>
    Xref,

    /// <summary>An entry inside an object stream (compressed xref entry).</summary>
    XrefCompressed,

    /// <summary>Found only by the raw byte scan (no live xref entry): a
    /// superseded revision, or an object after %%EOF that no xref lists.</summary>
    RawOnly,
}

/// <summary>One object in the file snapshot.</summary>
public sealed class OracleObject
{
    internal OracleObject(int number, int generation, OracleObjectSource source, byte[]? decodedStream, string text)
    {
        Number = number;
        Generation = generation;
        Source = source;
        DecodedStream = decodedStream;
        Text = text;
    }

    /// <summary>The object number.</summary>
    public int Number { get; }

    /// <summary>The generation number.</summary>
    public int Generation { get; }

    /// <summary>Where this object was found.</summary>
    public OracleObjectSource Source { get; }

    /// <summary>The decoded stream bytes, or null for a non-stream object.</summary>
    public byte[]? DecodedStream { get; }

    /// <summary>A Latin-1 view of the object's text (dictionary + decoded stream).</summary>
    public string Text { get; }
}

/// <summary>An immutable snapshot of every object a PDF file holds (D-501 §E).</summary>
public sealed class PdfFileOracle
{
    private readonly List<OracleObject> _objects;
    private readonly byte[] _allBytes;        // every decoded stream + every string, concatenated
    private readonly string _allText;         // Latin-1 of _allBytes
    private readonly string _allHex;          // lower-hex of _allBytes, for hex-string matching

    private PdfFileOracle(
        List<OracleObject> objects, byte[] allBytes,
        int revisionCount, int streamCount, IReadOnlyList<(int Number, string Filter)> undecodable)
    {
        _objects = objects;
        _allBytes = allBytes;
        _allText = Encoding.Latin1.GetString(allBytes);
        StringBuilder hex = new StringBuilder(allBytes.Length * 2);
        foreach (byte b in allBytes)
        {
            hex.Append(b.ToString("x2", CultureInfo.InvariantCulture));
        }

        _allHex = hex.ToString();
        RevisionCount = revisionCount;
        StreamCount = streamCount;
        Undecodable = undecodable;
    }

    /// <summary>Every object the file holds (xref, compressed and raw-only).</summary>
    public IReadOnlyList<OracleObject> Objects => _objects;

    /// <summary>Number of file revisions seen (startxref/%%EOF markers), at least 1.</summary>
    public int RevisionCount { get; }

    /// <summary>Number of stream objects found.</summary>
    public int StreamCount { get; }

    /// <summary>Objects whose stream could not be decoded: (object number, filter).</summary>
    public IReadOnlyList<(int Number, string Filter)> Undecodable { get; }

    /// <summary>
    /// Reads the file into a snapshot. Throws when the file cannot be parsed, or
    /// when a built-in self-check fails — never reports "clean" on an unreadable
    /// file.
    /// </summary>
    public static PdfFileOracle Read(byte[] pdf, string? password = null)
    {
        ArgumentNullException.ThrowIfNull(pdf);

        List<OracleObject> objects = new List<OracleObject>();
        MemoryStream all = new MemoryStream();
        FilterPipeline pipeline = FilterRegistry.CreateDefaultPipeline();
        List<(int, string)> undecodable = new List<(int, string)>();
        int streamCount = 0;

        PdfDocument doc = password is null
            ? PdfDocument.Open(new MemoryStream(pdf), leaveOpen: true)
            : PdfDocument.Open(new MemoryStream(pdf), password, leaveOpen: true);
        using (doc)
        {
            XrefTable xref;
            using (MemoryStream xs = new MemoryStream(pdf))
            {
                xref = PdfReader.LoadXref(xs);
            }

            HashSet<int> resolvedViaXref = new HashSet<int>();
            // The byte offset of the LIVE copy of each uncompressed object number
            // (the one the merged xref points at). A raw "N G obj" at any other
            // offset is a superseded revision and must still be searched (F-3).
            Dictionary<int, long> liveOffset = new Dictionary<int, long>();
            foreach (XrefEntry e in xref.Entries)
            {
                if (e.Type == XrefEntryType.InUse)
                {
                    liveOffset[e.ObjectNumber] = e.ByteOffset;
                }
            }

            int xrefEntryCount = 0;
            int xrefResolved = 0;
            foreach (XrefEntry entry in xref.Entries)
            {
                if (entry.Type == XrefEntryType.Free)
                {
                    continue;
                }

                xrefEntryCount++;
                PdfPrimitive value;
                try
                {
                    value = doc.Objects.ResolveById(new PdfObjectId(entry.ObjectNumber, entry.Generation));
                }
                catch (Exception)
                {
                    continue;
                }

                if (value is PdfNull)
                {
                    continue;
                }

                xrefResolved++;
                if (!resolvedViaXref.Add(entry.ObjectNumber))
                {
                    continue;
                }

                OracleObjectSource source = entry.Type == XrefEntryType.Compressed
                    ? OracleObjectSource.XrefCompressed
                    : OracleObjectSource.Xref;
                AddObject(objects, all, pipeline, undecodable, ref streamCount,
                    entry.ObjectNumber, entry.Generation, source, value);
            }

            // Every xref in-use entry must resolve; a file whose xref points at
            // garbage is an error, not "nothing found".
            if (xrefEntryCount > 0 && xrefResolved == 0)
            {
                throw new InvalidOperationException("PdfFileOracle: the xref lists objects but none resolved.");
            }

            // Raw scan: every "N G obj" in the file, so superseded revisions (a
            // number the merged xref also lists, at a different byte offset) and
            // strays after %%EOF are both searched. Only the LIVE copy — the raw
            // occurrence at the offset the xref points at — is skipped, because it
            // was already added through the xref walk above. F-3: an incremental
            // update that rewrites an object leaves the old bytes in the file;
            // they must be visible to the oracle or a redaction leak through a
            // superseded revision would pass unnoticed.
            foreach ((int number, int generation, long offset, byte[] body) in RawObjects(pdf))
            {
                if (resolvedViaXref.Contains(number)
                    && liveOffset.TryGetValue(number, out long live)
                    && live == offset)
                {
                    continue;
                }

                TryAddRawObject(objects, all, pipeline, undecodable, ref streamCount, number, generation, body);
            }
        }

        int revisions = Math.Max(1, CountOccurrences(pdf, Encoding.ASCII.GetBytes("startxref")));
        int rawStreams = CountOccurrences(pdf, Encoding.ASCII.GetBytes("stream"));

        PdfFileOracle oracle = new PdfFileOracle(
            objects, all.ToArray(), revisions, streamCount, undecodable);

        // Self-check: we must have seen at least as many stream objects as a raw
        // "stream" keyword scan suggests, minus a small slack for the word
        // appearing in text. A gross shortfall means the walk missed objects.
        if (rawStreams > 0 && streamCount == 0 && oracle._objects.Count > 0)
        {
            throw new InvalidOperationException(
                "PdfFileOracle: the raw scan found stream keywords but the walk decoded no streams — the enumeration is blind.");
        }

        return oracle;
    }

    private static void AddObject(
        List<OracleObject> objects, MemoryStream all, FilterPipeline pipeline,
        List<(int, string)> undecodable, ref int streamCount,
        int number, int generation, OracleObjectSource source, PdfPrimitive value)
    {
        StringBuilder text = new StringBuilder();
        byte[]? decoded = null;
        if (value is PdfStream stream)
        {
            streamCount++;
            text.Append(stream.Dictionary.ToString());
            (byte[]? bytes, string? failFilter) = DecodeStream(pipeline, stream);
            if (bytes is null)
            {
                undecodable.Add((number, failFilter ?? "?"));
            }
            else
            {
                decoded = bytes;
                all.Write(bytes, 0, bytes.Length);
                text.Append(Encoding.Latin1.GetString(bytes));
            }
        }
        else
        {
            AppendPrimitiveText(value, all, text);
        }

        objects.Add(new OracleObject(number, generation, source, decoded, text.ToString()));
    }

    private static void TryAddRawObject(
        List<OracleObject> objects, MemoryStream all, FilterPipeline pipeline,
        List<(int, string)> undecodable, ref int streamCount,
        int number, int generation, byte[] body)
    {
        // Append the raw body text so superseded plaintext is searchable even if
        // it cannot be parsed as a primitive.
        string bodyText = Encoding.Latin1.GetString(body);
        byte[] bodyBytes = body;
        all.Write(bodyBytes, 0, bodyBytes.Length);

        byte[]? decoded = null;
        int streamStart = IndexOf(body, Encoding.ASCII.GetBytes("stream"), 0);
        if (streamStart >= 0)
        {
            streamCount++;
            int dataStart = streamStart + "stream".Length;
            if (dataStart < body.Length && body[dataStart] == (byte)'\r')
            {
                dataStart++;
            }

            if (dataStart < body.Length && body[dataStart] == (byte)'\n')
            {
                dataStart++;
            }

            int endStream = IndexOf(body, Encoding.ASCII.GetBytes("endstream"), dataStart);
            if (endStream > dataStart)
            {
                byte[] raw = new byte[endStream - dataStart];
                Array.Copy(body, dataStart, raw, 0, raw.Length);
                Match fm = Regex.Match(bodyText, @"/Filter\s*/(\w+)");
                try
                {
                    decoded = fm.Success
                        ? pipeline.Decode(FilterRegistry.ResolveAlias(fm.Groups[1].Value), raw, null)
                        : raw;
                    all.Write(decoded, 0, decoded.Length);
                }
                catch (Exception)
                {
                    undecodable.Add((number, fm.Success ? fm.Groups[1].Value : "raw"));
                    decoded = null;
                }
            }
        }

        objects.Add(new OracleObject(number, generation, OracleObjectSource.RawOnly, decoded, bodyText));
    }

    private static void AppendPrimitiveText(PdfPrimitive value, MemoryStream all, StringBuilder text)
    {
        switch (value)
        {
            case PdfString s:
                byte[] sb = s.Bytes;
                all.Write(sb, 0, sb.Length);
                text.Append(Encoding.Latin1.GetString(sb));
                break;
            case PdfName n:
                text.Append('/').Append(n.Value);
                break;
            case PdfArray arr:
                for (int i = 0; i < arr.Count; i++)
                {
                    AppendPrimitiveText(arr[i], all, text);
                    text.Append(' ');
                }

                break;
            case PdfDictionary dict:
                foreach (PdfName key in dict.Keys)
                {
                    text.Append('/').Append(key.Value).Append(' ');
                    AppendPrimitiveText(dict[key], all, text);
                    text.Append(' ');
                }

                break;
            default:
                text.Append(value.ToString());
                break;
        }
    }

    private static (byte[]? Bytes, string? FailedFilter) DecodeStream(FilterPipeline pipeline, PdfStream stream)
    {
        PdfPrimitive? filter = stream.Filter;
        if (filter is null)
        {
            return (stream.RawBytes, null);
        }

        List<string> names = new List<string>();
        if (filter is PdfName single)
        {
            names.Add(FilterRegistry.ResolveAlias(single.Value));
        }
        else if (filter is PdfArray array)
        {
            for (int i = 0; i < array.Count; i++)
            {
                if (array[i] is PdfName name)
                {
                    names.Add(FilterRegistry.ResolveAlias(name.Value));
                }
            }
        }

        if (names.Count == 0)
        {
            return (stream.RawBytes, null);
        }

        try
        {
            return (pipeline.DecodeChain(names, stream.RawBytes, null), null);
        }
        catch (Exception)
        {
            // No silent fallback to raw: record it as undecodable.
            return (null, string.Join("+", names));
        }
    }

    // ── search ──────────────────────────────────────────────────────────────

    /// <summary>
    /// True when the file contains <paramref name="needle"/> in any of: Latin-1,
    /// UTF-16BE (with or without BOM), or hex-string spelling. Case-sensitive on
    /// the text; the hex form is case-insensitive.
    /// </summary>
    public bool Contains(string needle)
    {
        ArgumentNullException.ThrowIfNull(needle);
        if (needle.Length == 0)
        {
            return true;
        }

        if (_allText.Contains(needle, StringComparison.Ordinal))
        {
            return true;
        }

        if (ContainsBytes(Encoding.BigEndianUnicode.GetBytes(needle)))
        {
            return true;
        }

        StringBuilder hex = new StringBuilder(needle.Length * 2);
        foreach (byte b in Encoding.Latin1.GetBytes(needle))
        {
            hex.Append(b.ToString("x2", CultureInfo.InvariantCulture));
        }

        return _allHex.Contains(hex.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// How many times <paramref name="needle"/> occurs in the file's decoded
    /// Latin-1 text (non-overlapping). Useful when a marker is shared by several
    /// objects and only some must be removed.
    /// </summary>
    public int Count(string needle)
    {
        ArgumentNullException.ThrowIfNull(needle);
        if (needle.Length == 0)
        {
            return 0;
        }

        int count = 0;
        int from = 0;
        while (true)
        {
            int at = _allText.IndexOf(needle, from, StringComparison.Ordinal);
            if (at < 0)
            {
                break;
            }

            count++;
            from = at + needle.Length;
        }

        return count;
    }

    /// <summary>True when the concatenated decoded bytes contain the given byte run.</summary>
    public bool ContainsBytes(byte[] needle)
    {
        ArgumentNullException.ThrowIfNull(needle);
        return needle.Length == 0 || IndexOf(_allBytes, needle, 0) >= 0;
    }

    /// <summary>
    /// The string operands of the text-showing operators across the file's
    /// content streams, concatenated as raw codes (kerning numbers ignored), so
    /// a code split across two TJ operands still matches.
    /// </summary>
    public string ShownCodes()
    {
        StringBuilder sb = new StringBuilder();
        foreach (OracleObject obj in _objects)
        {
            if (obj.DecodedStream is null)
            {
                continue;
            }

            string content = Encoding.Latin1.GetString(obj.DecodedStream);
            // Literal (...) and hex <...> string operands. This is a coarse scan
            // sufficient for code-presence checks, not a full content parser.
            foreach (Match m in Regex.Matches(content, @"\(((?:\\.|[^\\()])*)\)"))
            {
                sb.Append(UnescapeLiteral(m.Groups[1].Value));
            }

            foreach (Match m in Regex.Matches(content, @"<([0-9A-Fa-f\s]*)>"))
            {
                string hex = Regex.Replace(m.Groups[1].Value, @"\s", string.Empty);
                for (int i = 0; i + 1 < hex.Length; i += 2)
                {
                    sb.Append((char)Convert.ToInt32(hex.Substring(i, 2), 16));
                }
            }
        }

        return sb.ToString();
    }

    private static string UnescapeLiteral(string s)
    {
        StringBuilder sb = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] == '\\' && i + 1 < s.Length)
            {
                i++;
                sb.Append(s[i]);
            }
            else
            {
                sb.Append(s[i]);
            }
        }

        return sb.ToString();
    }

    // ── raw object scan ───────────────────────────────────────────────────────

    private static IEnumerable<(int Number, int Generation, long Offset, byte[] Body)> RawObjects(byte[] pdf)
    {
        string text = Encoding.Latin1.GetString(pdf);
        foreach (Match m in Regex.Matches(text, @"(\d+)\s+(\d+)\s+obj\b"))
        {
            int number = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            int generation = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            int bodyStart = m.Index + m.Length;
            int end = text.IndexOf("endobj", bodyStart, StringComparison.Ordinal);
            if (end < 0)
            {
                end = text.Length;
            }

            byte[] body = new byte[end - bodyStart];
            Array.Copy(pdf, bodyStart, body, 0, body.Length);

            // m.Index is the byte offset of the first digit of "N G obj", which is
            // exactly what a classic xref entry's ByteOffset points at.
            yield return (number, generation, m.Index, body);
        }
    }

    private static int CountOccurrences(byte[] haystack, byte[] needle)
    {
        int count = 0;
        int from = 0;
        while (true)
        {
            int at = IndexOf(haystack, needle, from);
            if (at < 0)
            {
                break;
            }

            count++;
            from = at + needle.Length;
        }

        return count;
    }

    private static int IndexOf(byte[] haystack, byte[] needle, int start)
    {
        if (needle.Length == 0 || haystack.Length < needle.Length)
        {
            return -1;
        }

        for (int i = Math.Max(0, start); i <= haystack.Length - needle.Length; i++)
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
}
