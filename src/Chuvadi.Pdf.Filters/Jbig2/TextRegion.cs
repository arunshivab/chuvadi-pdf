// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.88 (JBIG2) §6.4 (text region decoding), §7.4.4 (segment).
// PHASE: Phase 2 — item 22, JBIG2 decode.
//
// Arithmetic text-region decoding: symbol instances are placed strip by strip at
// arithmetic-decoded (S, T) coordinates and composited onto the region bitmap. The
// reference corner and the S advance follow §6.4.5. Non-transposed: S is horizontal,
// right-reference corners advance S before drawing and left-reference corners after,
// so S ends at the symbol's far edge either way. Transposed: S is vertical and the
// axes swap — the corner pixel sits at (T, S), bottom-reference corners advance S
// (by height) before drawing and top-reference corners after. When SBREFINE is set
// (§6.4.11), each arithmetic instance may refine its base symbol via the generic
// refinement procedure (§6.3). Huffman-coded text regions (SBHUFF, §6.4.6-6.4.10) are
// decoded with the standard Huffman tables and the inline symbol-ID table; Huffman
// coding with refinement, and user-supplied Huffman tables, are not yet done.

using System;
using System.Collections.Generic;
using Chuvadi.Pdf.Primitives;

namespace Chuvadi.Pdf.Filters.Jbig2;

/// <summary>The result of decoding a region segment: its bitmap and placement.</summary>
/// <param name="Bitmap">The decoded region bitmap.</param>
/// <param name="X">Region X on the page.</param>
/// <param name="Y">Region Y on the page.</param>
/// <param name="CombinationOperator">External combination operator (§7.4.1).</param>
internal readonly record struct RegionResult(Jbig2Bitmap Bitmap, int X, int Y, int CombinationOperator);

/// <summary>
/// Decodes a JBIG2 text-region segment (ITU-T T.88 §6.4): it places instances of
/// the symbols exported by referred-to symbol dictionaries.
/// </summary>
internal static class TextRegion
{
    private const string FilterName = "JBIG2Decode";

    /// <summary>
    /// Decodes the text-region segment in [<paramref name="start"/>,
    /// <paramref name="dataEnd"/>), placing instances of <paramref name="symbols"/>.
    /// </summary>
    /// <param name="data">The buffer containing the segment data.</param>
    /// <param name="start">Offset of the segment data.</param>
    /// <param name="dataEnd">Exclusive end offset of the segment data.</param>
    /// <param name="symbols">All symbols available from referred-to dictionaries.</param>
    /// <returns>The decoded region bitmap and its placement.</returns>
    internal static RegionResult Decode(
        byte[] data, int start, int dataEnd, IReadOnlyList<Jbig2Bitmap> symbols) =>
        Decode(data, start, dataEnd, symbols, Array.Empty<HuffmanTable>());

    /// <summary>
    /// Decodes the text-region segment in [<paramref name="start"/>,
    /// <paramref name="dataEnd"/>), resolving any user-supplied Huffman table selections
    /// from <paramref name="userTables"/> (the referred-to code-table segments, in order).
    /// </summary>
    /// <param name="data">The buffer containing the segment data.</param>
    /// <param name="start">Offset of the segment data.</param>
    /// <param name="dataEnd">Exclusive end offset of the segment data.</param>
    /// <param name="symbols">All symbols available from referred-to dictionaries.</param>
    /// <param name="userTables">User-supplied Huffman tables, in reference order.</param>
    /// <returns>The decoded region bitmap and its placement.</returns>
    internal static RegionResult Decode(
        byte[] data, int start, int dataEnd, IReadOnlyList<Jbig2Bitmap> symbols,
        IReadOnlyList<HuffmanTable> userTables)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(symbols);
        ArgumentNullException.ThrowIfNull(userTables);

        Jbig2Reader reader = new Jbig2Reader(data) { Position = start };

        // Region segment information (§7.4.1).
        int regionWidth = checked((int)reader.ReadUInt32());
        int regionHeight = checked((int)reader.ReadUInt32());
        int regionX = checked((int)reader.ReadUInt32());
        int regionY = checked((int)reader.ReadUInt32());
        int externalCombOp = reader.ReadByte() & 0x07;

        // Text region flags (§7.4.4.1.1).
        int flags = reader.ReadUInt16();
        bool sbHuff = (flags & 0x0001) != 0;
        bool sbRefine = (flags & 0x0002) != 0;
        int logStrips = (flags >> 2) & 0x03;
        int refCorner = (flags >> 4) & 0x03;
        bool transposed = (flags & 0x0040) != 0;
        int sbCombOp = (flags >> 7) & 0x03;
        int sbDefPixel = (flags >> 9) & 0x01;
        int sbDsOffset = (flags >> 10) & 0x1F;
        if (sbDsOffset > 15)
        {
            sbDsOffset -= 32; // 5-bit signed.
        }

        int sbRTemplate = (flags >> 15) & 0x01;

        // Text region Huffman flags (§7.4.3.1.2): present only when SBHUFF is set.
        int huffFlags = sbHuff ? reader.ReadUInt16() : 0;

        // Refinement AT flags (§7.4.3.1.3): present only when SBREFINE and SBRTEMPLATE 0.
        TemplatePixel[] sbrAt = RefinementRegion.DefaultAt(sbRTemplate);
        if (sbRefine && sbRTemplate == 0)
        {
            int ra1x = reader.ReadSByte();
            int ra1y = reader.ReadSByte();
            int ra2x = reader.ReadSByte();
            int ra2y = reader.ReadSByte();
            sbrAt = new[] { new TemplatePixel(ra1x, ra1y), new TemplatePixel(ra2x, ra2y) };
        }

        int strips = 1 << logStrips;
        int symCodeLen = Math.Max(1, CeilLog2(symbols.Count));

        // SBNUMINSTANCES follows the flags (and the refinement AT flags, when present).
        int numInstances = checked((int)reader.ReadUInt32());

        Jbig2Bitmap region = new Jbig2Bitmap(regionWidth, regionHeight);
        if (sbDefPixel == 1)
        {
            for (int i = 0; i < region.Data.Length; i++)
            {
                region.Data[i] = 1;
            }
        }

        if (sbHuff)
        {
            DecodeHuffmanInstances(
                data, reader.Position, dataEnd, symbols, region, huffFlags, strips, numInstances,
                sbDsOffset, refCorner, sbCombOp, transposed, sbRefine, sbRTemplate, sbrAt, userTables);
            return new RegionResult(region, regionX, regionY, externalCombOp);
        }

        MQDecoder mq = new MQDecoder(data, reader.Position, dataEnd);
        byte[] iadt = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iafs = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iads = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iait = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iaid = new byte[1 << (symCodeLen + 1)];
        byte[] iari = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iardw = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iardh = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iardx = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iardy = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] refinementCx = new byte[RefinementRegion.ContextSize(sbRTemplate)];

        DecodeArithmeticInstances(
            mq, region, symbols, symCodeLen, numInstances, strips, sbRefine, sbRTemplate, sbrAt,
            refCorner, sbCombOp, sbDsOffset, transposed,
            iadt, iafs, iads, iait, iaid, iari, iardw, iardh, iardx, iardy, refinementCx);

        return new RegionResult(region, regionX, regionY, externalCombOp);
    }

    // The arithmetic symbol-instance decoding loop (§6.4.5): places up to
    // <paramref name="numInstances"/> symbol instances, strip by strip, onto
    // <paramref name="region"/>. Shared by the text-region segment decode and the
    // symbol-dictionary REFAGGNINST>1 aggregate decode (§6.5.8.2.3), which pass their own
    // MQ decoder and integer-arithmetic contexts so decoding continues in the same stream.
    internal static void DecodeArithmeticInstances(
        MQDecoder mq, Jbig2Bitmap region, IReadOnlyList<Jbig2Bitmap> symbols, int symCodeLen,
        int numInstances, int strips, bool sbRefine, int sbRTemplate, TemplatePixel[] sbrAt,
        int refCorner, int sbCombOp, int sbDsOffset, bool transposed,
        byte[] iadt, byte[] iafs, byte[] iads, byte[] iait, byte[] iaid, byte[] iari,
        byte[] iardw, byte[] iardh, byte[] iardx, byte[] iardy, byte[] refinementCx)
    {
        int? initialDt = ArithmeticIntegerCoder.Decode(mq, iadt);
        int stripT = -(initialDt ?? 0);
        int firstS = 0;
        int instances = 0;
        bool warnedIdClamp = false;

        while (instances < numInstances)
        {
            PdfWorkScope.ThrowIfCancellationRequested(); // 3.34.0 (#20)
            int? dt = ArithmeticIntegerCoder.Decode(mq, iadt);
            if (dt is null)
            {
                break;
            }

            stripT += dt.Value;

            int? dfs = ArithmeticIntegerCoder.Decode(mq, iafs);
            if (dfs is null)
            {
                break;
            }

            firstS += dfs.Value;
            int curS = firstS;
            bool firstInStrip = true;

            while (true)
            {
                if (!firstInStrip)
                {
                    int? ids = ArithmeticIntegerCoder.Decode(mq, iads);
                    if (ids is null)
                    {
                        break; // End of strip.
                    }

                    curS += ids.Value + sbDsOffset;
                }

                firstInStrip = false;

                if (instances >= numInstances)
                {
                    break;
                }

                int curT = strips == 1 ? 0 : (ArithmeticIntegerCoder.Decode(mq, iait) ?? 0);
                int t = (stripT * strips) + curT;

                int id = ArithmeticIntegerCoder.DecodeId(mq, iaid, symCodeLen);
                if (id < 0 || id >= symbols.Count)
                {
                    if (symbols.Count == 0)
                    {
                        // No symbols are available at all (e.g. a text region whose referred
                        // dictionary is missing, such as a stream decoded without its globals).
                        // This is a clear decode failure, not a recoverable desync.
                        throw new FilterException(FilterName, "Text-region symbol id out of range.");
                    }

                    // LENIENT RECOVERY (D-480): a desynced malformed stream can yield an
                    // out-of-range symbol id; clamp it into the symbol set so the decode
                    // continues best-effort. A valid stream never references a missing symbol.
                    if (!warnedIdClamp)
                    {
                        PdfWorkScope.ReportWarning(new PdfWarning(
                            PdfWarningKind.Jbig2RecoveryApplied,
                            null,
                            "JBIG2 text region",
                            "symbol id out of range; clamped into the symbol set."));
                        warnedIdClamp = true;
                    }

                    id = Math.Clamp(id, 0, symbols.Count - 1);
                }

                Jbig2Bitmap symbol = sbRefine
                    ? DecodeInstanceBitmap(mq, symbols[id], sbRTemplate, sbrAt, refinementCx, iari, iardw, iardh, iardx, iardy)
                    : symbols[id];
                curS = transposed
                    ? PlaceSymbolTransposed(region, symbol, curS, t, refCorner, sbCombOp)
                    : PlaceSymbol(region, symbol, curS, t, refCorner, sbCombOp);

                instances++;
            }
        }
    }

    // Determines a symbol instance's bitmap when SBREFINE is set (§6.4.11): decodes the
    // refine flag RI; when 1, decodes the refinement deltas and refines the base symbol
    // via the generic refinement procedure with the Table 12 parameter mapping.
    private static Jbig2Bitmap DecodeInstanceBitmap(
        MQDecoder mq, Jbig2Bitmap baseSymbol, int sbRTemplate, TemplatePixel[] sbrAt, byte[] refinementCx,
        byte[] iari, byte[] iardw, byte[] iardh, byte[] iardx, byte[] iardy)
    {
        int refine = ArithmeticIntegerCoder.Decode(mq, iari) ?? 0;
        if (refine == 0)
        {
            return baseSymbol;
        }

        int rdw = ArithmeticIntegerCoder.Decode(mq, iardw) ?? 0;
        int rdh = ArithmeticIntegerCoder.Decode(mq, iardh) ?? 0;
        int rdx = ArithmeticIntegerCoder.Decode(mq, iardx) ?? 0;
        int rdy = ArithmeticIntegerCoder.Decode(mq, iardy) ?? 0;

        int grw = baseSymbol.Width + rdw;
        int grh = baseSymbol.Height + rdh;
        if (grw <= 0 || grh <= 0)
        {
            // LENIENT RECOVERY (D-480): a desynced malformed stream can decode refinement
            // deltas that give a non-positive refined size (e.g. the ITU codeStreamTest2
            // TT6 / codeStreamTest3 TT8 fixtures). Fall back to the unrefined base symbol so
            // the decode continues best-effort. A valid stream never refines to a size <= 0.
            PdfWorkScope.ReportWarning(new PdfWarning(
                PdfWarningKind.Jbig2RecoveryApplied,
                null,
                "JBIG2 text region",
                "refined symbol instance had non-positive size; used the unrefined symbol."));
            return baseSymbol;
        }

        // GRREFERENCEDX/DY = floor(RD/2) + RDX/RDY (Table 12); floor-by-2 is arithmetic >>1.
        int grdx = (rdw >> 1) + rdx;
        int grdy = (rdh >> 1) + rdy;
        return RefinementRegion.Decode(
            mq, refinementCx, grw, grh, sbRTemplate, baseSymbol, grdx, grdy, tpgron: false, sbrAt);
    }

    // Decodes the symbol instances of a Huffman-coded text region (§6.4.5 with the
    // SBHUFF variants of §6.4.6-6.4.10). S/T deltas and the first-S coordinate use the
    // Huffman tables selected by the Huffman flags; symbol IDs use the inline symbol-ID
    // Huffman table (§7.4.3.1.7). When SBREFINE is set each instance may carry a refinement
    // (§6.4.11): a one-bit refine flag, then the RDW/RDH/RDX/RDY deltas and a BMSIZE byte
    // count from their Huffman tables, then an arithmetic-coded refinement over BMSIZE bytes.
    private static void DecodeHuffmanInstances(
        byte[] data, int start, int dataEnd, IReadOnlyList<Jbig2Bitmap> symbols, Jbig2Bitmap region,
        int huffFlags, int strips, int numInstances, int sbDsOffset, int refCorner, int sbCombOp,
        bool transposed, bool sbRefine, int sbRTemplate, TemplatePixel[] sbrAt,
        IReadOnlyList<HuffmanTable> userTables)
    {
        // User-supplied tables are consumed in selection-field order (§7.4.3.1.2): SBHUFFFS,
        // SBHUFFDS, SBHUFFDT, then (only when SBREFINE) SBHUFFRDW, SBHUFFRDH, SBHUFFRDX,
        // SBHUFFRDY, SBHUFFRSIZE.
        int userCursor = 0;
        HuffmanTable fsTable = PickTable(huffFlags & 0x03, 6, 7, -1, userTables, ref userCursor);
        HuffmanTable dsTable = PickTable((huffFlags >> 2) & 0x03, 8, 9, 10, userTables, ref userCursor);
        HuffmanTable dtTable = PickTable((huffFlags >> 4) & 0x03, 11, 12, 13, userTables, ref userCursor);

        HuffmanTable? rdwTable = null;
        HuffmanTable? rdhTable = null;
        HuffmanTable? rdxTable = null;
        HuffmanTable? rdyTable = null;
        HuffmanTable? rsizeTable = null;
        if (sbRefine)
        {
            // RDW/RDH/RDX/RDY: 0 = B.14, 1 = B.15, 3 = user (2 is not permitted). RSIZE is a
            // one-bit field: 0 = B.1, 1 = user.
            rdwTable = PickTable((huffFlags >> 6) & 0x03, 14, 15, -1, userTables, ref userCursor);
            rdhTable = PickTable((huffFlags >> 8) & 0x03, 14, 15, -1, userTables, ref userCursor);
            rdxTable = PickTable((huffFlags >> 10) & 0x03, 14, 15, -1, userTables, ref userCursor);
            rdyTable = PickTable((huffFlags >> 12) & 0x03, 14, 15, -1, userTables, ref userCursor);
            rsizeTable = ((huffFlags >> 14) & 0x01) == 0
                ? StandardHuffmanTables.B1
                : NextUserTable(userTables, ref userCursor);
        }

        Jbig2Reader reader = new Jbig2Reader(data) { Position = start };
        HuffmanTable symbolIdTable = ReadSymbolIdTable(data, dataEnd, reader, symbols.Count);

        HuffmanReader bits = new HuffmanReader(data, reader.Position, dataEnd - reader.Position);

        // The text-region segment selects its symbol IDs from the inline run-coded symbol-ID
        // table (§7.4.3.1.7), so symCodeLen is unused here (0).
        PlaceHuffmanInstances(
            data, dataEnd, bits, region, symbols, symbolIdTable, symCodeLen: 0,
            fsTable, dsTable, dtTable, strips, numInstances, sbDsOffset, refCorner, sbCombOp, transposed,
            sbRefine, sbRTemplate, sbrAt, rdwTable, rdhTable, rdxTable, rdyTable, rsizeTable);
    }

    // The shared Huffman symbol-instance placement loop (§6.4.5 with the SBHUFF variants of
    // §6.4.6-6.4.11). Used by the Huffman text-region segment (symbol IDs decoded from the
    // inline run-coded symbol-ID table passed in <paramref name="symbolIdTable"/>) and by the
    // symbol-dictionary Huffman aggregate decode (§6.5.8.2.3, which passes a null
    // <paramref name="symbolIdTable"/> so the id is read as a fixed-length <paramref
    // name="symCodeLen"/>-bit code, and shares the dictionary's own bit reader so decoding
    // continues in the same Huffman stream). The reader must already be positioned at the
    // instance data.
    internal static void PlaceHuffmanInstances(
        byte[] data, int dataEnd, HuffmanReader bits, Jbig2Bitmap region,
        IReadOnlyList<Jbig2Bitmap> symbols, HuffmanTable? symbolIdTable, int symCodeLen,
        HuffmanTable fsTable, HuffmanTable dsTable, HuffmanTable dtTable,
        int strips, int numInstances, int sbDsOffset, int refCorner, int sbCombOp, bool transposed,
        bool sbRefine, int sbRTemplate, TemplatePixel[] sbrAt,
        HuffmanTable? rdwTable, HuffmanTable? rdhTable, HuffmanTable? rdxTable,
        HuffmanTable? rdyTable, HuffmanTable? rsizeTable)
    {
        int tBits = CeilLog2(strips);
        int stripT = -(int)dtTable.DecodeValue(bits).Value;
        int firstS = 0;
        int instances = 0;
        bool warnedRefineSize = false;

        while (instances < numInstances)
        {
            PdfWorkScope.ThrowIfCancellationRequested(); // 3.34.0 (#20)
            stripT += (int)dtTable.DecodeValue(bits).Value;
            firstS += (int)fsTable.DecodeValue(bits).Value;
            int curS = firstS;
            bool firstInStrip = true;

            while (true)
            {
                if (!firstInStrip)
                {
                    HuffmanTable.DecodeResult ds = dsTable.DecodeValue(bits);
                    if (ds.IsOutOfBand)
                    {
                        break; // End of strip.
                    }

                    curS += (int)ds.Value + sbDsOffset;
                }

                firstInStrip = false;

                if (instances >= numInstances)
                {
                    break;
                }

                int curT = tBits == 0 ? 0 : (int)bits.ReadBits(tBits);
                int t = (stripT * strips) + curT;

                int id = symbolIdTable is null
                    ? (int)bits.ReadBits(symCodeLen)
                    : (int)symbolIdTable.DecodeValue(bits).Value;
                if (id < 0 || id >= symbols.Count)
                {
                    throw new FilterException(FilterName, "Text-region symbol id out of range.");
                }

                Jbig2Bitmap symbol = symbols[id];
                if (sbRefine)
                {
                    symbol = RefineHuffmanInstance(
                        data, dataEnd, bits, symbol, sbRTemplate, sbrAt,
                        rdwTable!, rdhTable!, rdxTable!, rdyTable!, rsizeTable!, ref warnedRefineSize);
                }

                curS = transposed
                    ? PlaceSymbolTransposed(region, symbol, curS, t, refCorner, sbCombOp)
                    : PlaceSymbol(region, symbol, curS, t, refCorner, sbCombOp);

                instances++;
            }
        }
    }

    // Refines a Huffman-coded symbol instance (§6.4.11, SBHUFF path): reads the one-bit
    // refine flag; when set, reads the RDW/RDH/RDX/RDY deltas and the BMSIZE byte count from
    // their Huffman tables, byte-aligns, decodes the arithmetic-coded refinement over the
    // BMSIZE bytes (Table 12 parameter mapping), then advances past those bytes.
    private static Jbig2Bitmap RefineHuffmanInstance(
        byte[] data, int dataEnd, HuffmanReader bits, Jbig2Bitmap baseSymbol, int sbRTemplate,
        TemplatePixel[] sbrAt, HuffmanTable rdwTable, HuffmanTable rdhTable, HuffmanTable rdxTable,
        HuffmanTable rdyTable, HuffmanTable rsizeTable, ref bool warnedRefineSize)
    {
        if (bits.ReadBit() == 0)
        {
            return baseSymbol;
        }

        int rdw = (int)rdwTable.DecodeValue(bits).Value;
        int rdh = (int)rdhTable.DecodeValue(bits).Value;
        int rdx = (int)rdxTable.DecodeValue(bits).Value;
        int rdy = (int)rdyTable.DecodeValue(bits).Value;
        long bmSize = rsizeTable.DecodeValue(bits).Value;
        bits.AlignToByte();

        int refStart = bits.BytePosition;
        int refEnd = bmSize > 0 ? Math.Min(dataEnd, refStart + (int)bmSize) : dataEnd;

        int grw = baseSymbol.Width + rdw;
        int grh = baseSymbol.Height + rdh;
        Jbig2Bitmap refined;
        if (grw > 0 && grh > 0)
        {
            MQDecoder mq = new MQDecoder(data, refStart, refEnd);
            byte[] refinementCx = new byte[RefinementRegion.ContextSize(sbRTemplate)];

            // GRREFERENCEDX/DY = floor(RD/2) + RDX/RDY (Table 12); floor-by-2 is arithmetic >>1.
            int grdx = (rdw >> 1) + rdx;
            int grdy = (rdh >> 1) + rdy;
            refined = RefinementRegion.Decode(
                mq, refinementCx, grw, grh, sbRTemplate, baseSymbol, grdx, grdy, tpgron: false, sbrAt);
        }
        else
        {
            // LENIENT RECOVERY (D-480): a desynced malformed stream can decode deltas that give
            // a non-positive refined size; fall back to the unrefined base symbol. A valid
            // stream never refines to a size <= 0.
            if (!warnedRefineSize)
            {
                PdfWorkScope.ReportWarning(new PdfWarning(
                    PdfWarningKind.Jbig2RecoveryApplied,
                    null,
                    "JBIG2 text region",
                    "refined symbol instance had non-positive size; used the unrefined symbol."));
                warnedRefineSize = true;
            }

            refined = baseSymbol;
        }

        // Advance the bit reader past the refinement data (§6.4.11 requires BMSIZE in Huffman
        // mode precisely so the reader knows how far to skip).
        if (bmSize > 0)
        {
            bits.ReadAlignedBytes((int)bmSize);
        }

        return refined;
    }

    // Selects a Huffman table from a two-bit selection field: 0/1/2 map to the given standard
    // table numbers (table2 of -1 means value 2 is not permitted), and 3 takes the next
    // user-supplied table (§B.2), advancing the shared cursor.
    private static HuffmanTable PickTable(
        int selection, int table0, int table1, int table2,
        IReadOnlyList<HuffmanTable> userTables, ref int userCursor)
    {
        return selection switch
        {
            0 => StandardHuffmanTables.GetStandardTable(table0),
            1 => StandardHuffmanTables.GetStandardTable(table1),
            2 when table2 > 0 => StandardHuffmanTables.GetStandardTable(table2),
            3 => NextUserTable(userTables, ref userCursor),
            _ => throw new FilterException(FilterName, "Invalid Huffman table selection."),
        };
    }

    // Returns the next user-supplied Huffman table in reference order, advancing the cursor.
    private static HuffmanTable NextUserTable(IReadOnlyList<HuffmanTable> userTables, ref int userCursor)
    {
        if (userCursor >= userTables.Count)
        {
            throw new FilterException(
                FilterName, "A Huffman table selection names a user-supplied table, but none remain.");
        }

        return userTables[userCursor++];
    }

    // Reads and builds the symbol-ID Huffman table (§7.4.3.1.7): 35 run-code lengths,
    // then run-length-coded + run-code-Huffman-coded symbol-ID code lengths, byte-aligned
    // at the end. Each table line maps the decoded value (the symbol index) to itself.
    private static HuffmanTable ReadSymbolIdTable(byte[] data, int dataEnd, Jbig2Reader reader, int numSyms)
    {
        HuffmanReader bits = new HuffmanReader(data, reader.Position, dataEnd - reader.Position);

        List<HuffmanLine> runLines = new List<HuffmanLine>(35);
        for (int i = 0; i < 35; i++)
        {
            runLines.Add(new HuffmanLine((int)bits.ReadBits(4), 0, i));
        }

        HuffmanTable runCodeTable = new HuffmanTable(runLines);

        int[] codeLengths = new int[numSyms];
        int previous = 0;
        int index = 0;
        while (index < numSyms)
        {
            int code = (int)runCodeTable.DecodeValue(bits).Value;
            if (code < 32)
            {
                codeLengths[index++] = code;
                previous = code;
            }
            else if (code == 32)
            {
                int repeat = (int)bits.ReadBits(2) + 3;
                for (int k = 0; k < repeat && index < numSyms; k++)
                {
                    codeLengths[index++] = previous;
                }
            }
            else
            {
                int repeat = code == 33 ? (int)bits.ReadBits(3) + 3 : (int)bits.ReadBits(7) + 11;
                for (int k = 0; k < repeat && index < numSyms; k++)
                {
                    codeLengths[index++] = 0;
                }

                previous = 0;
            }
        }

        bits.AlignToByte();
        reader.Position = bits.BytePosition;

        List<HuffmanLine> symbolLines = new List<HuffmanLine>(numSyms);
        for (int i = 0; i < numSyms; i++)
        {
            symbolLines.Add(new HuffmanLine(codeLengths[i], 0, i));
        }

        return new HuffmanTable(symbolLines);
    }

    // Places one symbol for the non-transposed layout and returns the advanced S.
    private static int PlaceSymbol(
        Jbig2Bitmap region, Jbig2Bitmap symbol, int curS, int t, int refCorner, int combOp)
    {
        int width = symbol.Width;
        int height = symbol.Height;
        bool right = refCorner == 2 || refCorner == 3;   // BOTTOMRIGHT or TOPRIGHT.
        bool bottom = refCorner == 0 || refCorner == 2;  // BOTTOMLEFT or BOTTOMRIGHT.

        if (right)
        {
            curS += width - 1;
        }

        int left = right ? curS - width + 1 : curS;
        int top = bottom ? t - height + 1 : t;

        Composite(region, symbol, left, top, combOp);

        if (!right)
        {
            curS += width - 1;
        }

        return curS;
    }

    // Places one symbol for the transposed layout (§6.4.5) and returns the advanced S.
    // S is the vertical coordinate here; the along-strip advance uses the symbol
    // height, bottom corners advancing before the draw and top corners after.
    private static int PlaceSymbolTransposed(
        Jbig2Bitmap region, Jbig2Bitmap symbol, int curS, int t, int refCorner, int combOp)
    {
        int width = symbol.Width;
        int height = symbol.Height;
        bool right = refCorner == 2 || refCorner == 3;   // BOTTOMRIGHT or TOPRIGHT.
        bool bottom = refCorner == 0 || refCorner == 2;  // BOTTOMLEFT or BOTTOMRIGHT.

        if (bottom)
        {
            curS += height - 1;
        }

        int left = right ? t - width + 1 : t;
        int top = bottom ? curS - height + 1 : curS;

        Composite(region, symbol, left, top, combOp);

        if (!bottom)
        {
            curS += height - 1;
        }

        return curS;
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
