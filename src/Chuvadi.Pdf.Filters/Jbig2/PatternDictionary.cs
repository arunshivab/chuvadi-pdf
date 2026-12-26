// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.88 (JBIG2) §6.7 (pattern-dictionary decoding) and §7.4.5 (segment).
// CLEAN-ROOM: implemented from T.88 only; no third-party JBIG2 source consulted.
// PHASE: 3.37.0 — JBIG2 pattern dictionary. Decodes one collective bitmap through the
//        existing arithmetic generic-region decoder, then slices it into the fixed-size
//        patterns a halftone region indexes by grayscale value.
//
// SPEC-CONSTANT NOTE (confirm against the T.88 conformance corpus): the adaptive-template
// pixels used for the collective bitmap are fixed by §6.7.5 — A1 = (-HDPW, 0) and, for
// template 0, A2 = (-3, -1), A3 = (2, -2), A4 = (-2, -2). The decode engine and slicing are
// verifiable here; these four coordinates are the only spec-supplied data and should be
// confirmed against a conformance sample.

using System;
using System.Collections.Generic;

namespace Chuvadi.Pdf.Filters.Jbig2;

/// <summary>
/// Decodes a JBIG2 pattern-dictionary segment (ITU-T T.88 §6.7): a run of equal-size
/// bit patterns, produced as one wide collective bitmap and sliced into
/// <c>GRAYMAX + 1</c> patterns indexed 0..GRAYMAX.
/// </summary>
internal static class PatternDictionary
{
    private const string FilterName = "JBIG2Decode";

    /// <summary>
    /// Decodes the pattern-dictionary segment in [<paramref name="start"/>,
    /// <paramref name="dataEnd"/>).
    /// </summary>
    /// <param name="data">The buffer containing the segment data.</param>
    /// <param name="start">Offset of the segment data.</param>
    /// <param name="dataEnd">Exclusive end offset of the segment data.</param>
    /// <returns>The decoded patterns, indexed by grayscale value.</returns>
    internal static IReadOnlyList<Jbig2Bitmap> Decode(byte[] data, int start, int dataEnd)
    {
        ArgumentNullException.ThrowIfNull(data);

        Jbig2Reader reader = new Jbig2Reader(data) { Position = start };

        int flags = reader.ReadByte();
        bool mmr = (flags & 0x01) != 0;
        int template = (flags >> 1) & 0x03;
        int patternWidth = reader.ReadByte();
        int patternHeight = reader.ReadByte();
        long grayMax = reader.ReadUInt32();

        if (patternWidth == 0 || patternHeight == 0)
        {
            throw new FilterException(FilterName, "JBIG2 pattern dictionary: zero pattern size.");
        }

        long patternCount = grayMax + 1;
        long collectiveWidth = patternCount * patternWidth;
        if (grayMax < 0 || collectiveWidth > 1 << 24)
        {
            throw new FilterException(FilterName, "JBIG2 pattern dictionary: implausible pattern count.");
        }

        Jbig2Bitmap collective;
        if (mmr)
        {
            // MMR-coded collective bitmap (§6.7.5): no adaptive-template pixels; the
            // remaining segment data is one T.6 (Group 4) bitmap.
            byte[] mmrData = new byte[dataEnd - reader.Position];
            Array.Copy(data, reader.Position, mmrData, 0, mmrData.Length);
            byte[] packed = CcittFaxFilter.DecodeMmr(mmrData, (int)collectiveWidth, patternHeight);
            collective = Jbig2Bitmap.FromPackedRows(packed, (int)collectiveWidth, patternHeight);
        }
        else
        {
            // Adaptive-template pixels for the collective bitmap (§6.7.5).
            TemplatePixel[] at = template == 0
                ? new[]
                {
                    new TemplatePixel(-patternWidth, 0),
                    new TemplatePixel(-3, -1),
                    new TemplatePixel(2, -2),
                    new TemplatePixel(-2, -2),
                }
                : new[] { new TemplatePixel(-patternWidth, 0) };

            MQDecoder mq = new MQDecoder(data, reader.Position, dataEnd);
            byte[] cx = new byte[GenericRegion.ContextSize(template, at)];
            collective = GenericRegion.Decode(
                mq, cx, (int)collectiveWidth, patternHeight, template, at, tpgdon: false);
        }

        List<Jbig2Bitmap> patterns = new List<Jbig2Bitmap>((int)patternCount);
        for (int i = 0; i < patternCount; i++)
        {
            Jbig2Bitmap pattern = new Jbig2Bitmap(patternWidth, patternHeight);
            int baseX = i * patternWidth;
            for (int y = 0; y < patternHeight; y++)
            {
                for (int x = 0; x < patternWidth; x++)
                {
                    pattern.Set(x, y, collective.Get(baseX + x, y));
                }
            }

            patterns.Add(pattern);
        }

        return patterns;
    }
}
