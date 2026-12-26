// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  OpenType 'cmap' table — segment-mapped format 4 and segmented-coverage
//        format 12 (the two Unicode subtable formats the Noto CJK faces use).
//
// A minimal, read-only Unicode cmap lookup over a source OpenType font. It chooses the
// best Unicode subtable (preferring a full-repertoire format 12 over a BMP format 4) and
// maps a code point to a source glyph id. Only what the subsetter needs to resolve the
// requested characters; it never enumerates the whole table.

using System;

namespace Chuvadi.Pdf.Tools.CjkSubset;

/// <summary>Read-only Unicode cmap lookup over a source OpenType font.</summary>
internal sealed class OpenTypeCmap
{
    // Format 4 state.
    private readonly int[] _endCodes;
    private readonly int[] _startCodes;
    private readonly int[] _idDeltas;
    private readonly int[] _idRangeOffsets;
    private readonly int[] _glyphIds; // the glyphIdArray, flattened after the segments
    private readonly int _segCount;

    // Format 12 groups (startChar, endChar, startGid), or null for format 4.
    private readonly int[]? _groupStart;
    private readonly int[]? _groupEnd;
    private readonly int[]? _groupGid;

    private OpenTypeCmap(
        int[] endCodes, int[] startCodes, int[] idDeltas, int[] idRangeOffsets, int[] glyphIds, int segCount,
        int[]? groupStart, int[]? groupEnd, int[]? groupGid)
    {
        _endCodes = endCodes;
        _startCodes = startCodes;
        _idDeltas = idDeltas;
        _idRangeOffsets = idRangeOffsets;
        _glyphIds = glyphIds;
        _segCount = segCount;
        _groupStart = groupStart;
        _groupEnd = groupEnd;
        _groupGid = groupGid;
    }

    /// <summary>
    /// Reads the best Unicode subtable from <paramref name="sfnt"/>.
    /// </summary>
    /// <param name="sfnt">The source OpenType font bytes.</param>
    /// <param name="cmap">The parsed lookup when one is found.</param>
    /// <returns><see langword="true"/> when a usable format-4 or format-12 subtable was read.</returns>
    internal static bool TryRead(byte[] sfnt, out OpenTypeCmap? cmap)
    {
        cmap = null;
        if (sfnt.Length < 12)
        {
            return false;
        }

        int cmapOffset = FindTable(sfnt, 'c', 'm', 'a', 'p');
        if (cmapOffset <= 0 || cmapOffset + 4 > sfnt.Length)
        {
            return false;
        }

        int numSubtables = U16(sfnt, cmapOffset + 2);
        int bestOffset = -1;
        int bestScore = -1;
        for (int i = 0; i < numSubtables; i++)
        {
            int record = cmapOffset + 4 + (i * 8);
            if (record + 8 > sfnt.Length)
            {
                break;
            }

            int platform = U16(sfnt, record);
            int encoding = U16(sfnt, record + 2);
            int subOffset = cmapOffset + (int)U32(sfnt, record + 4);
            if (subOffset + 2 > sfnt.Length)
            {
                continue;
            }

            int format = U16(sfnt, subOffset);
            int score = ScoreSubtable(platform, encoding, format);
            if (score > bestScore)
            {
                bestScore = score;
                bestOffset = subOffset;
            }
        }

        if (bestOffset < 0)
        {
            return false;
        }

        int bestFormat = U16(sfnt, bestOffset);
        cmap = bestFormat == 12 ? ReadFormat12(sfnt, bestOffset) : ReadFormat4(sfnt, bestOffset);
        return cmap != null;
    }

    /// <summary>Maps a Unicode code point to a source glyph id, or 0 when unmapped.</summary>
    /// <param name="codePoint">The code point.</param>
    /// <returns>The glyph id, or 0 (<c>.notdef</c>) when the code point is not mapped.</returns>
    internal int Lookup(int codePoint)
    {
        if (_groupStart != null)
        {
            for (int i = 0; i < _groupStart.Length; i++)
            {
                if (codePoint >= _groupStart[i] && codePoint <= _groupEnd![i])
                {
                    return _groupGid![i] + (codePoint - _groupStart[i]);
                }
            }

            return 0;
        }

        if (codePoint > 0xFFFF)
        {
            return 0; // Format 4 is BMP-only.
        }

        for (int i = 0; i < _segCount; i++)
        {
            if (codePoint > _endCodes[i] || codePoint < _startCodes[i])
            {
                continue;
            }

            if (_idRangeOffsets[i] == 0)
            {
                return (codePoint + _idDeltas[i]) & 0xFFFF;
            }

            // glyphIdArray index = idRangeOffset/2 + (c - startCode) - (segCount - i).
            int index = (_idRangeOffsets[i] / 2) + (codePoint - _startCodes[i]) - (_segCount - i);
            if (index < 0 || index >= _glyphIds.Length)
            {
                return 0;
            }

            int g = _glyphIds[index];
            return g == 0 ? 0 : (g + _idDeltas[i]) & 0xFFFF;
        }

        return 0;
    }

    // Prefer a Unicode full-repertoire format 12, then a Unicode BMP format 4.
    private static int ScoreSubtable(int platform, int encoding, int format)
    {
        bool unicode = (platform == 3 && (encoding == 1 || encoding == 10)) || platform == 0;
        if (!unicode)
        {
            return -1;
        }

        if (format == 12)
        {
            return 2;
        }

        if (format == 4)
        {
            return 1;
        }

        return -1;
    }

    private static OpenTypeCmap? ReadFormat4(byte[] data, int offset)
    {
        if (offset + 14 > data.Length)
        {
            return null;
        }

        int length = U16(data, offset + 2);
        int end = offset + length;
        if (end > data.Length)
        {
            end = data.Length;
        }

        int segCountX2 = U16(data, offset + 6);
        int segCount = segCountX2 / 2;
        if (segCount <= 0)
        {
            return null;
        }

        int endCodesAt = offset + 14;
        int startCodesAt = endCodesAt + segCountX2 + 2; // +2 reservedPad
        int idDeltasAt = startCodesAt + segCountX2;
        int idRangeOffsetsAt = idDeltasAt + segCountX2;
        int glyphIdsAt = idRangeOffsetsAt + segCountX2;
        if (glyphIdsAt > data.Length)
        {
            return null;
        }

        int[] endCodes = new int[segCount];
        int[] startCodes = new int[segCount];
        int[] idDeltas = new int[segCount];
        int[] idRangeOffsets = new int[segCount];
        for (int i = 0; i < segCount; i++)
        {
            endCodes[i] = U16(data, endCodesAt + (i * 2));
            startCodes[i] = U16(data, startCodesAt + (i * 2));
            idDeltas[i] = S16(data, idDeltasAt + (i * 2));
            idRangeOffsets[i] = U16(data, idRangeOffsetsAt + (i * 2));
        }

        int glyphBytes = Math.Max(0, end - glyphIdsAt);
        int glyphCount = glyphBytes / 2;
        int[] glyphIds = new int[glyphCount];
        for (int i = 0; i < glyphCount; i++)
        {
            glyphIds[i] = U16(data, glyphIdsAt + (i * 2));
        }

        return new OpenTypeCmap(
            endCodes, startCodes, idDeltas, idRangeOffsets, glyphIds, segCount, null, null, null);
    }

    private static OpenTypeCmap? ReadFormat12(byte[] data, int offset)
    {
        if (offset + 16 > data.Length)
        {
            return null;
        }

        long numGroups = U32(data, offset + 12);
        int groupsAt = offset + 16;
        if (numGroups <= 0 || groupsAt + (numGroups * 12) > data.Length)
        {
            return null;
        }

        int count = (int)numGroups;
        int[] groupStart = new int[count];
        int[] groupEnd = new int[count];
        int[] groupGid = new int[count];
        for (int i = 0; i < count; i++)
        {
            int at = groupsAt + (i * 12);
            groupStart[i] = (int)U32(data, at);
            groupEnd[i] = (int)U32(data, at + 4);
            groupGid[i] = (int)U32(data, at + 8);
        }

        return new OpenTypeCmap(
            Array.Empty<int>(), Array.Empty<int>(), Array.Empty<int>(), Array.Empty<int>(), Array.Empty<int>(), 0,
            groupStart, groupEnd, groupGid);
    }

    // Returns the byte offset of a top-level sfnt table, or -1 when absent.
    private static int FindTable(byte[] sfnt, char a, char b, char c, char d)
    {
        int numTables = U16(sfnt, 4);
        for (int i = 0; i < numTables; i++)
        {
            int record = 12 + (i * 16);
            if (record + 16 > sfnt.Length)
            {
                return -1;
            }

            if (sfnt[record] == (byte)a && sfnt[record + 1] == (byte)b
                && sfnt[record + 2] == (byte)c && sfnt[record + 3] == (byte)d)
            {
                int offset = (int)U32(sfnt, record + 8);
                return offset >= 0 && offset < sfnt.Length ? offset : -1;
            }
        }

        return -1;
    }

    private static int U16(byte[] b, int o) => (b[o] << 8) | b[o + 1];

    private static short S16(byte[] b, int o) => (short)((b[o] << 8) | b[o + 1]);

    private static uint U32(byte[] b, int o) =>
        (uint)((b[o] << 24) | (b[o + 1] << 16) | (b[o + 2] << 8) | b[o + 3]);
}
