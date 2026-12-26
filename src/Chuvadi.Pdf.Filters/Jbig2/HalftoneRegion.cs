// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.88 (JBIG2) §6.6 (halftone-region decoding), §7.4.5 (segment),
//        Annex C.5 (grayscale image decoding). CLEAN-ROOM: implemented from T.88
//        only; no third-party JBIG2 source consulted.
// PHASE: 3.37.0 — JBIG2 halftone region. Decodes the grayscale image as HBPP
//        Gray-coded bitplanes — through the arithmetic generic-region decoder (GSMMR 0)
//        or, for GSMMR 1, as consecutive EOFB-separated T.6/MMR planes through the shared
//        CCITT G4 decoder — then stamps a pattern from the referred-to pattern dictionary
//        onto each grid cell.
//
// SPEC-CONSTANT NOTE (confirm against the T.88 conformance corpus): three pieces of
// spec-supplied data are reproduced here — the grayscale generic-region AT pixels
// (A1 = (HTEMPLATE<=1 ? 3 : 2, -1), A2 = (-3,-1), A3 = (2,-2), A4 = (-2,-2)), the
// Gray-to-binary plane order (MSB first, each lower plane XOR the plane above, §C.5),
// and the grid placement formula (§6.6.5.2). The bitplane assembly and grid walk are
// verifiable here; these constants/formulas should be confirmed against a sample.
// HENABLESKIP (skip bitmap) is not yet supported and raises a clear FilterException.

using System;
using System.Collections.Generic;

namespace Chuvadi.Pdf.Filters.Jbig2;

/// <summary>
/// Decodes a JBIG2 halftone-region segment (ITU-T T.88 §6.6): a grayscale image whose
/// values index the patterns of a referred-to pattern dictionary, stamped onto a grid.
/// </summary>
internal static class HalftoneRegion
{
    private const string FilterName = "JBIG2Decode";

    /// <summary>
    /// Decodes the halftone-region segment in [<paramref name="start"/>,
    /// <paramref name="dataEnd"/>) using <paramref name="patterns"/>.
    /// </summary>
    /// <param name="data">The buffer containing the segment data.</param>
    /// <param name="start">Offset of the segment data.</param>
    /// <param name="dataEnd">Exclusive end offset of the segment data.</param>
    /// <param name="patterns">The patterns from the referred-to pattern dictionary.</param>
    /// <returns>The decoded region bitmap and its placement.</returns>
    internal static RegionResult Decode(
        byte[] data, int start, int dataEnd, IReadOnlyList<Jbig2Bitmap> patterns)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(patterns);
        if (patterns.Count == 0)
        {
            throw new FilterException(FilterName, "JBIG2 halftone region: no patterns available.");
        }

        Jbig2Reader reader = new Jbig2Reader(data) { Position = start };

        // Region segment information (§7.4.1).
        int regionWidth = checked((int)reader.ReadUInt32());
        int regionHeight = checked((int)reader.ReadUInt32());
        int regionX = checked((int)reader.ReadUInt32());
        int regionY = checked((int)reader.ReadUInt32());
        int externalCombOp = reader.ReadByte() & 0x07;

        // Halftone region flags (§7.4.5.1.1).
        int flags = reader.ReadByte();
        bool mmr = (flags & 0x01) != 0;
        int template = (flags >> 1) & 0x03;
        bool enableSkip = (flags & 0x08) != 0;
        int combOp = (flags >> 4) & 0x07;
        int defPixel = (flags >> 7) & 0x01;

        int gridWidth = checked((int)reader.ReadUInt32());
        int gridHeight = checked((int)reader.ReadUInt32());
        int gridX = (int)reader.ReadUInt32();
        int gridY = (int)reader.ReadUInt32();
        int gridVectorX = reader.ReadUInt16();
        int gridVectorY = reader.ReadUInt16();

        if (enableSkip)
        {
            throw new FilterException(FilterName, "Halftone skip bitmaps are not yet supported.");
        }

        int bitsPerValue = CeilLog2(patterns.Count);
        int[] gray = DecodeGrayscale(
            data, reader.Position, dataEnd, gridWidth, gridHeight, bitsPerValue, template, mmr);

        Jbig2Bitmap region = new Jbig2Bitmap(regionWidth, regionHeight);
        if (defPixel == 1)
        {
            for (int i = 0; i < region.Data.Length; i++)
            {
                region.Data[i] = 1;
            }
        }

        int lastPattern = patterns.Count - 1;
        for (int m = 0; m < gridHeight; m++)
        {
            for (int n = 0; n < gridWidth; n++)
            {
                int x = (gridX + (m * gridVectorY) + (n * gridVectorX)) >> 8;
                int y = (gridY + (m * gridVectorX) - (n * gridVectorY)) >> 8;
                int value = gray[(m * gridWidth) + n];
                if (value > lastPattern)
                {
                    value = lastPattern;
                }

                Composite(region, patterns[value], x, y, combOp);
            }
        }

        return new RegionResult(region, regionX, regionY, externalCombOp);
    }

    // Decodes the HBPP Gray-coded bitplanes of the grayscale image (Annex C.5) and
    // combines them into one grayscale value per grid cell. The most significant plane is
    // decoded first and each lower plane is XORed with the plane above it (Gray-to-binary).
    // Arithmetic planes (GSMMR = 0) share one MQ decoder and context across all planes;
    // MMR planes (GSMMR = 1) are consecutive T.6 bitplanes in one stream, EOFB-separated
    // and byte-aligned (§6.2.6), decoded through the shared CCITT G4 decoder.
    private static int[] DecodeGrayscale(
        byte[] data, int start, int dataEnd, int gridWidth, int gridHeight, int bitsPerValue, int template, bool mmr)
    {
        int[] gray = new int[gridWidth * gridHeight];
        if (bitsPerValue == 0)
        {
            return gray; // Single pattern: every cell is value 0.
        }

        Jbig2Bitmap[] planes = new Jbig2Bitmap[bitsPerValue];

        if (mmr)
        {
            // The planes arrive most-significant first (plane bitsPerValue-1 down to 0).
            IReadOnlyList<byte[]> packed = CcittFaxFilter.DecodeMmrPlanes(
                data, start, dataEnd, gridWidth, gridHeight, bitsPerValue);
            for (int k = 0; k < bitsPerValue; k++)
            {
                int j = bitsPerValue - 1 - k;
                Jbig2Bitmap plane = Jbig2Bitmap.FromPackedRows(packed[k], gridWidth, gridHeight);
                GrayCodePlane(plane, planes, j, bitsPerValue, gridWidth, gridHeight);
                planes[j] = plane;
            }
        }
        else
        {
            TemplatePixel[] at = GrayscaleTemplate(template);
            MQDecoder mq = new MQDecoder(data, start, dataEnd);
            byte[] cx = new byte[GenericRegion.ContextSize(template, at)];
            for (int j = bitsPerValue - 1; j >= 0; j--)
            {
                Jbig2Bitmap plane = GenericRegion.Decode(mq, cx, gridWidth, gridHeight, template, at, tpgdon: false);
                GrayCodePlane(plane, planes, j, bitsPerValue, gridWidth, gridHeight);
                planes[j] = plane;
            }
        }

        for (int m = 0; m < gridHeight; m++)
        {
            for (int n = 0; n < gridWidth; n++)
            {
                int value = 0;
                for (int j = 0; j < bitsPerValue; j++)
                {
                    value |= planes[j].Get(n, m) << j;
                }

                gray[(m * gridWidth) + n] = value;
            }
        }

        return gray;
    }

    // Gray-to-binary (§C.5): every plane below the most significant is replaced by its
    // XOR with the plane immediately above it (which has already been decoded).
    private static void GrayCodePlane(
        Jbig2Bitmap plane, Jbig2Bitmap[] planes, int j, int bitsPerValue, int gridWidth, int gridHeight)
    {
        if (j >= bitsPerValue - 1)
        {
            return;
        }

        Jbig2Bitmap above = planes[j + 1];
        for (int y = 0; y < gridHeight; y++)
        {
            for (int x = 0; x < gridWidth; x++)
            {
                plane.Set(x, y, plane.Get(x, y) ^ above.Get(x, y));
            }
        }
    }

    // The adaptive-template pixels for the grayscale generic-region decode (§6.6.5.1).
    private static TemplatePixel[] GrayscaleTemplate(int template)
    {
        int a1x = template <= 1 ? 3 : 2;
        return template == 0
            ? new[]
            {
                new TemplatePixel(a1x, -1),
                new TemplatePixel(-3, -1),
                new TemplatePixel(2, -2),
                new TemplatePixel(-2, -2),
            }
            : new[] { new TemplatePixel(a1x, -1) };
    }

    private static void Composite(Jbig2Bitmap target, Jbig2Bitmap source, int x, int y, int op)
    {
        for (int sy = 0; sy < source.Height; sy++)
        {
            int ty = y + sy;
            if (ty < 0 || ty >= target.Height)
            {
                continue;
            }

            for (int sx = 0; sx < source.Width; sx++)
            {
                int tx = x + sx;
                if (tx < 0 || tx >= target.Width)
                {
                    continue;
                }

                int s = source.Get(sx, sy);
                int existing = target.Get(tx, ty);
                int result = op switch
                {
                    0 => existing | s,
                    1 => existing & s,
                    2 => existing ^ s,
                    3 => (existing ^ s) ^ 1,
                    _ => s,
                };
                target.Set(tx, ty, result);
            }
        }
    }

    private static int CeilLog2(int value)
    {
        int bits = 0;
        int remaining = value - 1;
        while (remaining > 0)
        {
            bits++;
            remaining >>= 1;
        }

        return bits;
    }
}
