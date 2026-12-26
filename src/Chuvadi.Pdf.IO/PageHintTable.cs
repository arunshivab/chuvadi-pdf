// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ISO 32000-1:2008 Annex F.4 — Hint tables: F.4.1 page offset hint table
//        (Tables F.3, F.4) and F.4.2 shared object hint table (Tables F.5, F.6)
// PHASE: Phase 1.1.6 — Chuvadi.Pdf.IO linearization; rewritten 3.37.0 (D-520)
//
// Encodes and decodes the two tables that make up the body of a linearized
// file's primary hint stream. Each table is a fixed-format header of 32-bit and
// 16-bit big-endian integers followed by bit-packed per-page (or per-group)
// entries. The entries are stored item by item: item 1 for every page, then
// item 2 for every page, and so on; each item's run of values starts on a byte
// boundary, and so each table ends on one.

using System;
using System.Collections.Generic;
using System.IO;

namespace Chuvadi.Pdf.IO;

/// <summary>
/// One per-page entry of the page offset hint table (ISO 32000-1 Table F.4).
/// </summary>
internal sealed class PageHintEntry
{
    /// <summary>Number of objects in the page (item 1, before the minimum is taken off).</summary>
    public int ObjectCount { get; set; }

    /// <summary>Length of the page in bytes (item 2).</summary>
    public int LengthInBytes { get; set; }

    /// <summary>Shared object identifiers referenced by the page (items 3 and 4).</summary>
    public List<int> SharedObjectIdentifiers { get; set; } = new();

    /// <summary>Offset of the page's content stream from the start of the page (item 6).</summary>
    public int ContentStreamOffset { get; set; }

    /// <summary>Length of the page's content stream (item 7).</summary>
    public int ContentStreamLength { get; set; }
}

/// <summary>
/// One per-group entry of the shared object hint table (ISO 32000-1 Table F.6).
/// </summary>
internal sealed class SharedObjectGroupEntry
{
    /// <summary>Length of the object group in bytes (item 1).</summary>
    public int LengthInBytes { get; set; }

    /// <summary>Number of objects in the group, at least 1 (item 4 stores this minus 1).</summary>
    public int ObjectCount { get; set; } = 1;
}

/// <summary>The decoded header of a page offset hint table (ISO 32000-1 Table F.3).</summary>
internal sealed class PageOffsetHintHeader
{
    public uint LeastObjectCount { get; set; }
    public uint FirstPageObjectLocation { get; set; }
    public int ObjectCountBits { get; set; }
    public uint LeastPageLength { get; set; }
    public int PageLengthBits { get; set; }
    public uint LeastContentStreamOffset { get; set; }
    public int ContentStreamOffsetBits { get; set; }
    public uint LeastContentStreamLength { get; set; }
    public int ContentStreamLengthBits { get; set; }
    public int SharedReferenceCountBits { get; set; }
    public int SharedIdentifierBits { get; set; }
    public int NumeratorBits { get; set; }
    public int Denominator { get; set; }
}

/// <summary>The decoded header of a shared object hint table (ISO 32000-1 Table F.5).</summary>
internal sealed class SharedObjectHintHeader
{
    public uint FirstSharedObjectNumber { get; set; }
    public uint FirstSharedObjectLocation { get; set; }
    public uint FirstPageEntryCount { get; set; }
    public uint TotalEntryCount { get; set; }
    public int GroupObjectCountBits { get; set; }
    public uint LeastGroupLength { get; set; }
    public int GroupLengthBits { get; set; }
}

/// <summary>
/// Encoder/decoder for the page offset and shared object hint tables
/// (ISO 32000-1 Annex F.4).
/// </summary>
internal static class PageHintTable
{
    /// <summary>Size in bytes of the page offset hint table header (Table F.3).</summary>
    public const int PageOffsetHeaderLength = 36;

    /// <summary>Size in bytes of the shared object hint table header (Table F.5).</summary>
    public const int SharedObjectHeaderLength = 24;

    // The shared-object position numerator (Table F.4 item 5) is not used: zero
    // bits are written for it, so the denominator only has to be non-zero.
    private const int FixedDenominator = 1;

    /// <summary>
    /// Encodes a page offset hint table (Tables F.3 and F.4), one entry per page
    /// in document order, page 1 first.
    /// </summary>
    /// <param name="pages">Per-page hint data.</param>
    /// <param name="firstPageObjectOffset">
    /// Byte offset of the first page's page object (Table F.3 item 2).
    /// </param>
    /// <returns>The encoded table, ending on a byte boundary; empty when there are no pages.</returns>
    public static byte[] Encode(IReadOnlyList<PageHintEntry> pages, long firstPageObjectOffset)
    {
        ArgumentNullException.ThrowIfNull(pages);

        if (pages.Count == 0)
        {
            return Array.Empty<byte>();
        }

        long minObjects = long.MaxValue;
        long maxObjects = 0;
        long minLength = long.MaxValue;
        long maxLength = 0;
        long minContentOffset = long.MaxValue;
        long maxContentOffset = 0;
        long minContentLength = long.MaxValue;
        long maxContentLength = 0;
        long maxSharedCount = 0;
        long maxSharedIdentifier = 0;

        foreach (PageHintEntry p in pages)
        {
            minObjects = Math.Min(minObjects, p.ObjectCount);
            maxObjects = Math.Max(maxObjects, p.ObjectCount);
            minLength = Math.Min(minLength, p.LengthInBytes);
            maxLength = Math.Max(maxLength, p.LengthInBytes);
            minContentOffset = Math.Min(minContentOffset, p.ContentStreamOffset);
            maxContentOffset = Math.Max(maxContentOffset, p.ContentStreamOffset);
            minContentLength = Math.Min(minContentLength, p.ContentStreamLength);
            maxContentLength = Math.Max(maxContentLength, p.ContentStreamLength);
            maxSharedCount = Math.Max(maxSharedCount, p.SharedObjectIdentifiers.Count);
            foreach (int id in p.SharedObjectIdentifiers)
            {
                if (id < 0)
                {
                    throw new ArgumentException("A shared object identifier cannot be negative.", nameof(pages));
                }

                maxSharedIdentifier = Math.Max(maxSharedIdentifier, id);
            }
        }

        if (minObjects < 0 || minLength < 0 || minContentOffset < 0 || minContentLength < 0)
        {
            throw new ArgumentException("Page hint values cannot be negative.", nameof(pages));
        }

        int bitsObjects = BitsNeeded(maxObjects - minObjects);
        int bitsLength = BitsNeeded(maxLength - minLength);
        int bitsContentOffset = BitsNeeded(maxContentOffset - minContentOffset);
        int bitsContentLength = BitsNeeded(maxContentLength - minContentLength);
        int bitsSharedCount = BitsNeeded(maxSharedCount);
        int bitsSharedIdentifier = BitsNeeded(maxSharedIdentifier);

        using MemoryStream ms = new MemoryStream();

        // Header, Table F.3.
        WriteUInt32(ms, minObjects);                  // 1: least number of objects in a page
        WriteUInt32(ms, firstPageObjectOffset);       // 2: location of the first page's page object
        WriteUInt16(ms, bitsObjects);                 // 3: bits for (objects - least)
        WriteUInt32(ms, minLength);                   // 4: least page length
        WriteUInt16(ms, bitsLength);                  // 5: bits for (length - least)
        WriteUInt32(ms, minContentOffset);            // 6: least content stream offset
        WriteUInt16(ms, bitsContentOffset);           // 7: bits for (content offset - least)
        WriteUInt32(ms, minContentLength);            // 8: least content stream length
        WriteUInt16(ms, bitsContentLength);           // 9: bits for (content length - least)
        WriteUInt16(ms, bitsSharedCount);             // 10: bits for the number of shared object references
        WriteUInt16(ms, bitsSharedIdentifier);        // 11: bits for a shared object identifier
        WriteUInt16(ms, 0);                           // 12: bits for the fractional position numerator
        WriteUInt16(ms, FixedDenominator);            // 13: denominator of the fractional position

        // Per-page entries, Table F.4, stored item by item: item 1 for every
        // page, then item 2 for every page, and so on. Each item's run starts
        // on a byte boundary.
        BitWriter bw = new BitWriter();
        foreach (PageHintEntry p in pages)
        {
            bw.WriteBits(p.ObjectCount - minObjects, bitsObjects);                   // item 1
        }

        bw.AlignToByte();
        foreach (PageHintEntry p in pages)
        {
            bw.WriteBits(p.LengthInBytes - minLength, bitsLength);                   // item 2
        }

        bw.AlignToByte();
        foreach (PageHintEntry p in pages)
        {
            bw.WriteBits(p.SharedObjectIdentifiers.Count, bitsSharedCount);          // item 3
        }

        bw.AlignToByte();
        foreach (PageHintEntry p in pages)
        {
            foreach (int id in p.SharedObjectIdentifiers)
            {
                bw.WriteBits(id, bitsSharedIdentifier);                             // item 4
            }
        }

        // Item 5 (numerators) occupies zero bits per reference.
        bw.AlignToByte();
        foreach (PageHintEntry p in pages)
        {
            bw.WriteBits(p.ContentStreamOffset - minContentOffset, bitsContentOffset); // item 6
        }

        bw.AlignToByte();
        foreach (PageHintEntry p in pages)
        {
            bw.WriteBits(p.ContentStreamLength - minContentLength, bitsContentLength); // item 7
        }

        byte[] packed = bw.ToArray();
        ms.Write(packed, 0, packed.Length);
        return ms.ToArray();
    }

    /// <summary>
    /// Decodes a page offset hint table written by <see cref="Encode"/> (or any
    /// conforming writer), starting at the beginning of <paramref name="data"/>.
    /// </summary>
    /// <param name="data">The table bytes.</param>
    /// <param name="pageCount">The number of pages (the parameter dictionary's /N).</param>
    /// <returns>Per-page entries with the minima added back; empty when the input is too short.</returns>
    public static List<PageHintEntry> Decode(byte[] data, int pageCount)
    {
        return Decode(data, pageCount, out _);
    }

    /// <summary>
    /// Decodes a page offset hint table and returns its header as well.
    /// </summary>
    /// <param name="data">The table bytes.</param>
    /// <param name="pageCount">The number of pages.</param>
    /// <param name="header">The decoded header, or null when the input is too short.</param>
    /// <returns>Per-page entries with the minima added back.</returns>
    public static List<PageHintEntry> Decode(byte[] data, int pageCount, out PageOffsetHintHeader? header)
    {
        ArgumentNullException.ThrowIfNull(data);

        header = null;
        List<PageHintEntry> result = new List<PageHintEntry>();
        if (pageCount <= 0 || data.Length < PageOffsetHeaderLength)
        {
            return result;
        }

        int p = 0;
        PageOffsetHintHeader h = new PageOffsetHintHeader
        {
            LeastObjectCount = ReadUInt32(data, ref p),
            FirstPageObjectLocation = ReadUInt32(data, ref p),
            ObjectCountBits = ReadUInt16(data, ref p),
            LeastPageLength = ReadUInt32(data, ref p),
            PageLengthBits = ReadUInt16(data, ref p),
            LeastContentStreamOffset = ReadUInt32(data, ref p),
            ContentStreamOffsetBits = ReadUInt16(data, ref p),
            LeastContentStreamLength = ReadUInt32(data, ref p),
            ContentStreamLengthBits = ReadUInt16(data, ref p),
            SharedReferenceCountBits = ReadUInt16(data, ref p),
            SharedIdentifierBits = ReadUInt16(data, ref p),
            NumeratorBits = ReadUInt16(data, ref p),
            Denominator = ReadUInt16(data, ref p),
        };
        header = h;

        byte[] body = new byte[data.Length - p];
        Buffer.BlockCopy(data, p, body, 0, body.Length);
        BitReader br = new BitReader(body);

        for (int i = 0; i < pageCount; i++)
        {
            result.Add(new PageHintEntry());
        }

        foreach (PageHintEntry e in result)
        {
            e.ObjectCount = (int)(br.ReadBits(h.ObjectCountBits) + h.LeastObjectCount);
        }

        br.AlignToByte();
        foreach (PageHintEntry e in result)
        {
            e.LengthInBytes = (int)(br.ReadBits(h.PageLengthBits) + h.LeastPageLength);
        }

        br.AlignToByte();
        List<int> sharedCounts = new List<int>(pageCount);
        foreach (PageHintEntry _ in result)
        {
            sharedCounts.Add((int)br.ReadBits(h.SharedReferenceCountBits));
        }

        br.AlignToByte();
        for (int i = 0; i < pageCount; i++)
        {
            for (int s = 0; s < sharedCounts[i]; s++)
            {
                result[i].SharedObjectIdentifiers.Add((int)br.ReadBits(h.SharedIdentifierBits));
            }
        }

        br.AlignToByte();
        for (int i = 0; i < pageCount; i++)
        {
            for (int s = 0; s < sharedCounts[i]; s++)
            {
                _ = br.ReadBits(h.NumeratorBits);
            }
        }

        br.AlignToByte();
        foreach (PageHintEntry e in result)
        {
            e.ContentStreamOffset = (int)(br.ReadBits(h.ContentStreamOffsetBits) + h.LeastContentStreamOffset);
        }

        br.AlignToByte();
        foreach (PageHintEntry e in result)
        {
            e.ContentStreamLength = (int)(br.ReadBits(h.ContentStreamLengthBits) + h.LeastContentStreamLength);
        }

        return result;
    }

    /// <summary>
    /// Encodes a shared object hint table (Tables F.5 and F.6).
    /// </summary>
    /// <param name="firstSharedObjectNumber">Object number of the first object in the shared objects section (item 1), 0 when that section is empty.</param>
    /// <param name="firstSharedObjectLocation">Location of that object (item 2), 0 when the section is empty.</param>
    /// <param name="firstPageEntryCount">Number of entries that describe the first page section (item 3).</param>
    /// <param name="groups">Every entry: the first-page entries first, then the shared objects section's.</param>
    /// <returns>The encoded table, ending on a byte boundary.</returns>
    public static byte[] EncodeShared(
        int firstSharedObjectNumber,
        long firstSharedObjectLocation,
        int firstPageEntryCount,
        IReadOnlyList<SharedObjectGroupEntry> groups)
    {
        ArgumentNullException.ThrowIfNull(groups);

        if (firstPageEntryCount < 0 || firstPageEntryCount > groups.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(firstPageEntryCount));
        }

        long minLength = groups.Count == 0 ? 0 : long.MaxValue;
        long maxLength = 0;
        long maxObjectsMinusOne = 0;
        foreach (SharedObjectGroupEntry g in groups)
        {
            if (g.ObjectCount < 1 || g.LengthInBytes < 0)
            {
                throw new ArgumentException("A shared object group needs at least one object and a non-negative length.", nameof(groups));
            }

            minLength = Math.Min(minLength, g.LengthInBytes);
            maxLength = Math.Max(maxLength, g.LengthInBytes);
            maxObjectsMinusOne = Math.Max(maxObjectsMinusOne, g.ObjectCount - 1);
        }

        int bitsLength = BitsNeeded(maxLength - minLength);
        int bitsObjects = BitsNeeded(maxObjectsMinusOne);

        using MemoryStream ms = new MemoryStream();

        // Header, Table F.5.
        WriteUInt32(ms, firstSharedObjectNumber);     // 1: object number of the first shared-section object
        WriteUInt32(ms, firstSharedObjectLocation);   // 2: its location
        WriteUInt32(ms, firstPageEntryCount);         // 3: entries for the first page
        WriteUInt32(ms, groups.Count);                // 4: entries in total (including item 3's)
        WriteUInt16(ms, bitsObjects);                 // 5: bits for (objects in a group - 1)
        WriteUInt32(ms, minLength);                   // 6: least group length
        WriteUInt16(ms, bitsLength);                  // 7: bits for (group length - least)

        // Per-group entries, Table F.6, stored item by item, each item's run
        // starting on a byte boundary.
        BitWriter bw = new BitWriter();
        foreach (SharedObjectGroupEntry g in groups)
        {
            bw.WriteBits(g.LengthInBytes - minLength, bitsLength);   // item 1
        }

        bw.AlignToByte();
        foreach (SharedObjectGroupEntry _ in groups)
        {
            bw.WriteBits(0, 1);                                     // item 2: no MD5 signature (item 3 absent)
        }

        bw.AlignToByte();
        foreach (SharedObjectGroupEntry g in groups)
        {
            bw.WriteBits(g.ObjectCount - 1, bitsObjects);           // item 4
        }

        byte[] packed = bw.ToArray();
        ms.Write(packed, 0, packed.Length);
        return ms.ToArray();
    }

    /// <summary>
    /// Decodes a shared object hint table, starting at <paramref name="offset"/>.
    /// </summary>
    /// <param name="data">The hint stream body.</param>
    /// <param name="offset">Offset of the table within <paramref name="data"/> (the hint stream's /S).</param>
    /// <param name="header">The decoded header, or null when the input is too short.</param>
    /// <returns>Every group entry; empty when the input is too short.</returns>
    public static List<SharedObjectGroupEntry> DecodeShared(byte[] data, int offset, out SharedObjectHintHeader? header)
    {
        ArgumentNullException.ThrowIfNull(data);

        header = null;
        List<SharedObjectGroupEntry> result = new List<SharedObjectGroupEntry>();
        if (offset < 0 || data.Length - offset < SharedObjectHeaderLength)
        {
            return result;
        }

        int p = offset;
        SharedObjectHintHeader h = new SharedObjectHintHeader
        {
            FirstSharedObjectNumber = ReadUInt32(data, ref p),
            FirstSharedObjectLocation = ReadUInt32(data, ref p),
            FirstPageEntryCount = ReadUInt32(data, ref p),
            TotalEntryCount = ReadUInt32(data, ref p),
            GroupObjectCountBits = ReadUInt16(data, ref p),
            LeastGroupLength = ReadUInt32(data, ref p),
            GroupLengthBits = ReadUInt16(data, ref p),
        };
        header = h;

        // Each entry needs at least its one-bit MD5 flag, which bounds the count
        // a damaged header can ask for.
        long available = (long)(data.Length - p) * 8;
        if (h.TotalEntryCount > available)
        {
            return result;
        }

        byte[] body = new byte[data.Length - p];
        Buffer.BlockCopy(data, p, body, 0, body.Length);
        BitReader br = new BitReader(body);
        int count = (int)h.TotalEntryCount;

        for (int i = 0; i < count; i++)
        {
            result.Add(new SharedObjectGroupEntry
            {
                LengthInBytes = (int)(br.ReadBits(h.GroupLengthBits) + h.LeastGroupLength),
            });
        }

        br.AlignToByte();
        List<bool> hasSignature = new List<bool>(count);
        for (int i = 0; i < count; i++)
        {
            hasSignature.Add(br.ReadBits(1) == 1);
        }

        br.AlignToByte();
        for (int i = 0; i < count; i++)
        {
            if (hasSignature[i])
            {
                for (int b = 0; b < 4; b++)
                {
                    _ = br.ReadBits(32);
                }
            }
        }

        br.AlignToByte();
        foreach (SharedObjectGroupEntry g in result)
        {
            g.ObjectCount = (int)br.ReadBits(h.GroupObjectCountBits) + 1;
        }

        return result;
    }

    /// <summary>
    /// Encodes a generic hint table (ISO 32000-1 F.4.6, used for the outline
    /// hint table): four 32-bit items describing one contiguous object group.
    /// </summary>
    /// <param name="firstObjectNumber">Object number of the group's first object (item 1).</param>
    /// <param name="firstObjectLocation">Location of that object (item 2).</param>
    /// <param name="objectCount">Number of objects in the group (item 3).</param>
    /// <param name="groupLength">Length of the group in bytes (item 4).</param>
    /// <returns>The 16-byte table.</returns>
    public static byte[] EncodeGeneric(int firstObjectNumber, long firstObjectLocation, int objectCount, long groupLength)
    {
        using MemoryStream ms = new MemoryStream();
        WriteUInt32(ms, firstObjectNumber);
        WriteUInt32(ms, firstObjectLocation);
        WriteUInt32(ms, objectCount);
        WriteUInt32(ms, groupLength);
        return ms.ToArray();
    }

    /// <summary>Decodes a generic hint table written by <see cref="EncodeGeneric"/>.</summary>
    /// <param name="data">The hint stream body.</param>
    /// <param name="offset">Offset of the table within <paramref name="data"/>.</param>
    /// <returns>The four items, or null when the input is too short.</returns>
    public static (uint FirstObjectNumber, uint FirstObjectLocation, uint ObjectCount, uint GroupLength)? DecodeGeneric(byte[] data, int offset)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (offset < 0 || data.Length - offset < 16)
        {
            return null;
        }

        int p = offset;
        uint number = ReadUInt32(data, ref p);
        uint location = ReadUInt32(data, ref p);
        uint count = ReadUInt32(data, ref p);
        uint length = ReadUInt32(data, ref p);
        return (number, location, count, length);
    }

    // ── Helpers ───────────────────────────────────────────────────────────

    // Bits needed to hold every value from 0 to range; 0 when range is 0, so a
    // column whose values are all equal takes no space (Annex F.4).
    internal static int BitsNeeded(long range)
    {
        int bits = 0;
        while (bits < 32 && (1L << bits) <= range)
        {
            bits++;
        }

        return bits;
    }

    private static void WriteUInt32(Stream s, long value)
    {
        if (value < 0 || value > uint.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(value), "A hint table field must fit in 32 bits.");
        }

        uint v = (uint)value;
        s.WriteByte((byte)((v >> 24) & 0xFF));
        s.WriteByte((byte)((v >> 16) & 0xFF));
        s.WriteByte((byte)((v >> 8) & 0xFF));
        s.WriteByte((byte)(v & 0xFF));
    }

    private static void WriteUInt16(Stream s, int value)
    {
        s.WriteByte((byte)((value >> 8) & 0xFF));
        s.WriteByte((byte)(value & 0xFF));
    }

    private static uint ReadUInt32(byte[] data, ref int pos)
    {
        uint v = ((uint)data[pos] << 24) | ((uint)data[pos + 1] << 16) |
                 ((uint)data[pos + 2] << 8) | data[pos + 3];
        pos += 4;
        return v;
    }

    private static int ReadUInt16(byte[] data, ref int pos)
    {
        int v = (data[pos] << 8) | data[pos + 1];
        pos += 2;
        return v;
    }
}
