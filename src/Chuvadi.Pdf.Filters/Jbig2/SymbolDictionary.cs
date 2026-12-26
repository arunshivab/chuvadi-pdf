// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.88 (JBIG2) §6.5 (symbol dictionary decoding), §7.4.3 (segment).
// PHASE: Phase 2 — item 22, JBIG2 decode.
//
// Arithmetic symbol-dictionary decoding: each new symbol is a small bitmap decoded
// by the generic-region procedure, organised into height classes whose heights and
// widths are arithmetic integers (IADH, IADW). When SDREFAGG is set (§6.5.8.2), a new
// symbol is coded as a refinement of a previously-defined symbol (REFAGGNINST = 1,
// §6.5.8.2.2, via the generic refinement procedure §6.3), or as an aggregate of
// REFAGGNINST > 1 instances decoded as a text region (§6.5.8.2.3). An export run (IAEX)
// selects which of the input + new symbols the dictionary exports. Huffman-coded
// dictionaries (SDHUFF, §6.5.5 with the Huffman height-class/width tables and the §6.5.9
// collective bitmap) are supported for both the uncompressed and the MMR-coded
// collective-bitmap cases; user-supplied Huffman tables are not yet supported.

using System;
using System.Collections.Generic;
using System.Globalization;
using Chuvadi.Pdf.Primitives;

namespace Chuvadi.Pdf.Filters.Jbig2;

/// <summary>
/// Decodes a JBIG2 symbol-dictionary segment (ITU-T T.88 §6.5) into the list of
/// symbol bitmaps it exports.
/// </summary>
internal static class SymbolDictionary
{
    private const string FilterName = "JBIG2Decode";

    /// <summary>
    /// Decodes the symbol-dictionary segment whose data occupies
    /// [<paramref name="start"/>, <paramref name="dataEnd"/>) in
    /// <paramref name="data"/>, given the symbols exported by referred-to
    /// dictionaries.
    /// </summary>
    /// <param name="data">The buffer containing the segment data.</param>
    /// <param name="start">Offset of the segment data.</param>
    /// <param name="dataEnd">Exclusive end offset of the segment data.</param>
    /// <param name="inputSymbols">Symbols from referred-to dictionaries.</param>
    /// <returns>The exported symbol bitmaps, in export order.</returns>
    internal static List<Jbig2Bitmap> Decode(
        byte[] data, int start, int dataEnd, IReadOnlyList<Jbig2Bitmap> inputSymbols) =>
        Decode(data, start, dataEnd, inputSymbols, Array.Empty<HuffmanTable>());

    /// <summary>
    /// Decodes the symbol dictionary, resolving any user-supplied Huffman table selections
    /// from <paramref name="userTables"/> (the referred-to code-table segments, in order).
    /// </summary>
    /// <param name="data">The buffer containing the segment data.</param>
    /// <param name="start">Offset of the segment data.</param>
    /// <param name="dataEnd">Exclusive end offset of the segment data.</param>
    /// <param name="inputSymbols">The symbols of the referred-to dictionaries.</param>
    /// <param name="userTables">User-supplied Huffman tables, in reference order.</param>
    /// <returns>The exported symbol bitmaps, in export order.</returns>
    internal static List<Jbig2Bitmap> Decode(
        byte[] data, int start, int dataEnd, IReadOnlyList<Jbig2Bitmap> inputSymbols,
        IReadOnlyList<HuffmanTable> userTables)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(inputSymbols);
        ArgumentNullException.ThrowIfNull(userTables);

        Jbig2Reader reader = new Jbig2Reader(data) { Position = start };

        int flags = reader.ReadUInt16();
        bool sdHuff = (flags & 0x0001) != 0;
        bool sdRefAgg = (flags & 0x0002) != 0;
        int sdTemplate = (flags >> 10) & 0x03;
        bool sdrTemplate = (flags & 0x1000) != 0;
        int sdRTemplate = sdrTemplate ? 1 : 0;

        if (sdHuff)
        {
            // Generic-region AT flags are absent (§7.4.2.1.2) when SDHUFF is set, but the
            // refinement AT flags (§7.4.2.1.3) are still present when SDREFAGG and SDRTEMPLATE
            // is 0, and must be consumed before the symbol counts.
            TemplatePixel[] huffSdrAt = RefinementRegion.DefaultAt(sdRTemplate);
            if (sdRefAgg && !sdrTemplate)
            {
                int hra1x = reader.ReadSByte();
                int hra1y = reader.ReadSByte();
                int hra2x = reader.ReadSByte();
                int hra2y = reader.ReadSByte();
                huffSdrAt = new[] { new TemplatePixel(hra1x, hra1y), new TemplatePixel(hra2x, hra2y) };
            }

            return DecodeHuffmanDictionary(
                data, reader, dataEnd, inputSymbols, flags, userTables, sdRefAgg, sdRTemplate, huffSdrAt);
        }

        // Adaptive template pixels (one pair for templates 1-3, four for template 0).
        // Present whenever SDHUFF is 0, even when SDREFAGG is set (§7.4.2.1.2).
        int atCount = sdTemplate == 0 ? 4 : 1;
        TemplatePixel[] at = new TemplatePixel[atCount];
        for (int i = 0; i < atCount; i++)
        {
            int ax = reader.ReadSByte();
            int ay = reader.ReadSByte();
            at[i] = new TemplatePixel(ax, ay);
        }

        // Refinement AT flags (§7.4.2.1.3): present only when SDREFAGG and SDRTEMPLATE 0.
        TemplatePixel[] sdrAt = RefinementRegion.DefaultAt(sdRTemplate);
        if (sdRefAgg && !sdrTemplate)
        {
            int ra1x = reader.ReadSByte();
            int ra1y = reader.ReadSByte();
            int ra2x = reader.ReadSByte();
            int ra2y = reader.ReadSByte();
            sdrAt = new[] { new TemplatePixel(ra1x, ra1y), new TemplatePixel(ra2x, ra2y) };
        }

        uint numExSyms = reader.ReadUInt32();
        uint numNewSyms = reader.ReadUInt32();

        int newCount = checked((int)numNewSyms);
        Jbig2Bitmap[] newSymbols = new Jbig2Bitmap[newCount];
        int totalSyms = inputSymbols.Count + newCount;
        int symCodeLen = Math.Max(1, CeilLog2(totalSyms));

        MQDecoder mq = new MQDecoder(data, reader.Position, dataEnd);
        byte[] iadh = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iadw = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iaex = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iaai = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iardx = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iardy = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iaid = new byte[1 << (symCodeLen + 1)];
        byte[] gb = new byte[GenericRegion.ContextSize(sdTemplate, at)];
        byte[] refinementCx = new byte[RefinementRegion.ContextSize(sdRTemplate)];

        // Extra contexts for REFAGGNINST>1 aggregate symbols, decoded as a text region
        // (§6.5.8.2.3). Allocated once so they persist across the dictionary's symbols.
        byte[] iadt = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iafs = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iads = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iait = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iari = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iardw = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iardh = new byte[ArithmeticIntegerCoder.IntegerContextSize];

        int hcHeight = 0;
        int decoded = 0;
        bool malformed = false;

        while (decoded < newCount && !malformed)
        {
            PdfWorkScope.ThrowIfCancellationRequested(); // 3.34.0 (#20)
            int hcdh = ArithmeticIntegerCoder.Decode(mq, iadh)
                ?? throw new FilterException(FilterName, "Unexpected OOB decoding symbol height class.");

            hcHeight += hcdh;
            int symWidth = 0;

            while (true)
            {
                int? dw = ArithmeticIntegerCoder.Decode(mq, iadw);
                if (dw is null)
                {
                    break; // End of this height class.
                }

                symWidth += dw.Value;

                if (decoded >= newCount || symWidth <= 0 || hcHeight <= 0)
                {
                    // LENIENT RECOVERY (D-480): the symbol dimensions are out of range, which
                    // only happens when an arithmetic-refinement decode has desynced on a
                    // malformed stream (e.g. the ITU codeStreamTest1 TT5 fixture). Stop
                    // decoding this dictionary and keep the symbols decoded so far; a spec-valid
                    // dictionary always has positive dimensions within its declared count, so
                    // this never changes the output of a valid stream.
                    PdfWorkScope.ReportWarning(new PdfWarning(
                        PdfWarningKind.Jbig2RecoveryApplied,
                        null,
                        "JBIG2 symbol dictionary",
                        "malformed symbol dimensions; stopped after "
                            + decoded.ToString(CultureInfo.InvariantCulture) + " of "
                            + newCount.ToString(CultureInfo.InvariantCulture) + " new symbols."));
                    malformed = true;
                    break;
                }

                newSymbols[decoded] = sdRefAgg
                    ? DecodeRefAggSymbol(
                        mq, symWidth, hcHeight, sdRTemplate, sdrAt, inputSymbols, newSymbols, decoded,
                        symCodeLen, iaai, iaid, iardx, iardy, refinementCx,
                        iadt, iafs, iads, iait, iari, iardw, iardh)
                    : GenericRegion.Decode(mq, gb, symWidth, hcHeight, sdTemplate, at, tpgdon: false);

                decoded++;
            }
        }

        // After a recovery some new symbols were never decoded; give them an empty bitmap so
        // export selection and later references never hit a null.
        for (int i = decoded; i < newCount; i++)
        {
            newSymbols[i] ??= new Jbig2Bitmap(1, 1);
        }

        return SelectExportedSymbols(mq, iaex, inputSymbols, newSymbols, checked((int)numExSyms));
    }

    // Decodes a new symbol coded by refinement/aggregation (§6.5.8.2). For a single
    // instance (REFAGGNINST = 1, §6.5.8.2.2) the symbol is a refinement of a
    // previously-defined symbol selected by an arithmetic symbol ID, at the decoded
    // (RDX, RDY) offset (Table 18). For REFAGGNINST > 1 (§6.5.8.2.3) the symbol's bitmap
    // is decoded as a text region placing that many instances of the symbols available so
    // far onto the SYMWIDTH × HCHEIGHT bitmap, sharing the dictionary's arithmetic stream
    // and contexts.
    private static Jbig2Bitmap DecodeRefAggSymbol(
        MQDecoder mq, int symWidth, int hcHeight, int sdRTemplate, TemplatePixel[] sdrAt,
        IReadOnlyList<Jbig2Bitmap> inputSymbols, Jbig2Bitmap[] newSymbols, int decoded, int symCodeLen,
        byte[] iaai, byte[] iaid, byte[] iardx, byte[] iardy, byte[] refinementCx,
        byte[] iadt, byte[] iafs, byte[] iads, byte[] iait, byte[] iari, byte[] iardw, byte[] iardh)
    {
        int refAggInst = ArithmeticIntegerCoder.Decode(mq, iaai)
            ?? throw new FilterException(FilterName, "Unexpected OOB decoding aggregation instance count.");

        int available = inputSymbols.Count + decoded;

        if (refAggInst == 1)
        {
            int id = ArithmeticIntegerCoder.DecodeId(mq, iaid, symCodeLen);
            int rdx = ArithmeticIntegerCoder.Decode(mq, iardx) ?? 0;
            int rdy = ArithmeticIntegerCoder.Decode(mq, iardy) ?? 0;

            if (id < 0 || id >= available)
            {
                // LENIENT RECOVERY (D-480): a desynced malformed stream can produce a
                // refinement id outside the decoded symbol set; clamp it into range so the
                // decode continues best-effort. A valid stream references only a prior symbol.
                PdfWorkScope.ReportWarning(new PdfWarning(
                    PdfWarningKind.Jbig2RecoveryApplied,
                    null,
                    "JBIG2 symbol dictionary",
                    "refinement symbol id out of range; clamped into the available set."));
                id = available <= 0 ? 0 : Math.Clamp(id, 0, available - 1);
            }

            if (available <= 0)
            {
                return new Jbig2Bitmap(symWidth, hcHeight);
            }

            Jbig2Bitmap reference = id < inputSymbols.Count ? inputSymbols[id] : newSymbols[id - inputSymbols.Count];
            return RefinementRegion.Decode(
                mq, refinementCx, symWidth, hcHeight, sdRTemplate, reference, rdx, rdy, tpgron: false, sdrAt);
        }

        if (refAggInst < 1)
        {
            throw new FilterException(FilterName, "Invalid aggregation instance count.");
        }

        // REFAGGNINST > 1 (§6.5.8.2.3): the symbol set is the input symbols plus the new
        // symbols decoded so far (SBNUMSYMS = SDNUMINSYMS + NSYMSDECODED).
        List<Jbig2Bitmap> symbolsSoFar = new List<Jbig2Bitmap>(available);
        for (int i = 0; i < inputSymbols.Count; i++)
        {
            symbolsSoFar.Add(inputSymbols[i]);
        }

        for (int i = 0; i < decoded; i++)
        {
            symbolsSoFar.Add(newSymbols[i]);
        }

        Jbig2Bitmap symbol = new Jbig2Bitmap(symWidth, hcHeight);
        TextRegion.DecodeArithmeticInstances(
            mq, symbol, symbolsSoFar, symCodeLen, refAggInst, strips: 1, sbRefine: true, sdRTemplate, sdrAt,
            refCorner: 1 /* TOPLEFT */, sbCombOp: 0 /* OR */, sbDsOffset: 0, transposed: false,
            iadt, iafs, iads, iait, iaid, iari, iardw, iardh, iardx, iardy, refinementCx);
        return symbol;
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

    // Decodes a Huffman-coded symbol dictionary (SDHUFF, SDREFAGG 0): each height class
    // decodes its delta height (SDHUFFDH) and per-symbol delta widths (SDHUFFDW) via
    // standard Huffman tables, then a single height-class collective bitmap (§6.5.9) that
    // is sliced column-by-column into the class's symbols. Export flags use Table B.1.
    private static List<Jbig2Bitmap> DecodeHuffmanDictionary(
        byte[] data, Jbig2Reader reader, int dataEnd, IReadOnlyList<Jbig2Bitmap> inputSymbols, int flags,
        IReadOnlyList<HuffmanTable> userTables, bool sdRefAgg, int sdRTemplate, TemplatePixel[] sdrAt)
    {
        // User-supplied tables are consumed in the fixed order of their selection fields
        // (§7.4.3.1.2 by analogy, §B.2 tables): SDHUFFDH, SDHUFFDW, SDHUFFBMSIZE, SDHUFFAGGINST.
        // A shared cursor advances once per selection that names a user table.
        int userCursor = 0;
        HuffmanTable dhTable = PickTable((flags >> 2) & 0x03, 4, 5, userTables, ref userCursor);
        HuffmanTable dwTable = PickTable((flags >> 4) & 0x03, 2, 3, userTables, ref userCursor);
        HuffmanTable bmSizeTable = ((flags >> 6) & 0x01) == 0
            ? StandardHuffmanTables.B1
            : NextUserTable(userTables, ref userCursor);
        HuffmanTable aggInstTable = ((flags >> 7) & 0x01) == 0
            ? StandardHuffmanTables.B1
            : NextUserTable(userTables, ref userCursor);

        // No symbol-dictionary AT flags are present when SDHUFF is set (§7.4.2.1.2); the
        // next fields are the export/new symbol counts.
        int numExSyms = checked((int)reader.ReadUInt32());
        int newCount = checked((int)reader.ReadUInt32());
        Jbig2Bitmap[] newSymbols = new Jbig2Bitmap[newCount];
        int[] widths = new int[newCount];

        HuffmanReader bits = new HuffmanReader(data, reader.Position, dataEnd - reader.Position);

        // SBSYMCODELEN for the refinement/aggregate symbol-ID field (§6.5.8.2.3): a fixed-length
        // code over the input symbols plus all new symbols.
        int symCodeLen = Math.Max(1, CeilLog2(inputSymbols.Count + newCount));
        int hcHeight = 0;
        int decoded = 0;

        while (decoded < newCount)
        {
            PdfWorkScope.ThrowIfCancellationRequested(); // 3.34.0 (#20)
            int decodedBefore = decoded;
            hcHeight += (int)dhTable.DecodeValue(bits).Value;
            int symWidth = 0;
            int totWidth = 0;
            int firstSym = decoded;

            while (true)
            {
                HuffmanTable.DecodeResult dw = dwTable.DecodeValue(bits);
                if (dw.IsOutOfBand)
                {
                    break; // End of this height class.
                }

                symWidth += (int)dw.Value;
                if (decoded >= newCount || symWidth <= 0 || hcHeight <= 0)
                {
                    throw new FilterException(FilterName, "Malformed Huffman symbol dictionary dimensions.");
                }

                if (sdRefAgg)
                {
                    // Refinement/aggregate: each symbol is coded individually (§6.5.8.2), not
                    // sliced from a height-class collective bitmap.
                    newSymbols[decoded] = DecodeHuffmanRefAggSymbol(
                        data, dataEnd, bits, symWidth, hcHeight, sdRTemplate, sdrAt,
                        inputSymbols, newSymbols, decoded, symCodeLen, aggInstTable);
                    decoded++;
                    continue;
                }

                widths[decoded] = symWidth;
                totWidth += symWidth;
                decoded++;
            }

            if (!sdRefAgg)
            {
                Jbig2Bitmap collective = DecodeHeightClassCollectiveBitmap(bits, bmSizeTable, totWidth, hcHeight);

                int xOffset = 0;
                for (int i = firstSym; i < decoded; i++)
                {
                    Jbig2Bitmap symbol = new Jbig2Bitmap(widths[i], hcHeight);
                    for (int y = 0; y < hcHeight; y++)
                    {
                        for (int x = 0; x < widths[i]; x++)
                        {
                            symbol.Set(x, y, collective.Get(xOffset + x, y));
                        }
                    }

                    newSymbols[i] = symbol;
                    xOffset += widths[i];
                }
            }

            if (decoded == decodedBefore)
            {
                // A height class that decodes no symbols cannot terminate the dictionary;
                // guard against a malformed stream spinning the outer loop forever.
                throw new FilterException(FilterName, "Malformed Huffman symbol dictionary: empty height class.");
            }
        }

        return SelectExportedSymbolsHuffman(bits, inputSymbols, newSymbols, numExSyms);
    }

    // Decodes one refinement/aggregate symbol of a Huffman symbol dictionary (§6.5.8.2,
    // SDHUFF path). For a single instance (REFAGGNINST = 1, §6.5.8.2.2) the symbol is a
    // generic refinement of a previously-defined symbol selected by a fixed-length symbol ID
    // at the (RDX, RDY) offset: the deltas use the fixed table B.15 and the byte count uses
    // B.1, then the refinement bitmap is arithmetic-coded over BMSIZE bytes. For more than
    // one instance (§6.5.8.2.3) the symbol is decoded as a one-strip Huffman text region
    // placing REFAGGNINST instances of the symbols available so far.
    private static Jbig2Bitmap DecodeHuffmanRefAggSymbol(
        byte[] data, int dataEnd, HuffmanReader bits, int symWidth, int hcHeight, int sdRTemplate,
        TemplatePixel[] sdrAt, IReadOnlyList<Jbig2Bitmap> inputSymbols, Jbig2Bitmap[] newSymbols,
        int decoded, int symCodeLen, HuffmanTable aggInstTable)
    {
        long refAggInst = aggInstTable.DecodeValue(bits).Value;
        if (refAggInst < 1)
        {
            throw new FilterException(FilterName, "Invalid aggregation instance count.");
        }

        if (refAggInst > 1)
        {
            return DecodeHuffmanAggregateSymbol(
                data, dataEnd, bits, symWidth, hcHeight, sdRTemplate, sdrAt,
                inputSymbols, newSymbols, decoded, symCodeLen, (int)refAggInst);
        }

        int available = inputSymbols.Count + decoded;
        int id = (int)bits.ReadBits(symCodeLen);
        int rdx = (int)StandardHuffmanTables.GetStandardTable(15).DecodeValue(bits).Value;
        int rdy = (int)StandardHuffmanTables.GetStandardTable(15).DecodeValue(bits).Value;
        long bmSize = StandardHuffmanTables.GetStandardTable(1).DecodeValue(bits).Value;
        bits.AlignToByte();

        int refStart = bits.BytePosition;
        int refEnd = bmSize > 0 ? Math.Min(dataEnd, refStart + (int)bmSize) : dataEnd;

        if (id < 0 || id >= available)
        {
            // LENIENT RECOVERY (D-480): a desynced malformed stream can produce a refinement id
            // outside the decoded symbol set; clamp it so the decode continues best-effort. A
            // valid stream references only a prior symbol.
            PdfWorkScope.ReportWarning(new PdfWarning(
                PdfWarningKind.Jbig2RecoveryApplied,
                null,
                "JBIG2 symbol dictionary",
                "refinement symbol id out of range; clamped into the available set."));
            id = available <= 0 ? 0 : Math.Clamp(id, 0, available - 1);
        }

        Jbig2Bitmap result;
        if (available <= 0)
        {
            result = new Jbig2Bitmap(symWidth, hcHeight);
        }
        else
        {
            Jbig2Bitmap reference = id < inputSymbols.Count
                ? inputSymbols[id]
                : newSymbols[id - inputSymbols.Count];
            MQDecoder mq = new MQDecoder(data, refStart, refEnd);
            byte[] refinementCx = new byte[RefinementRegion.ContextSize(sdRTemplate)];
            result = RefinementRegion.Decode(
                mq, refinementCx, symWidth, hcHeight, sdRTemplate, reference, rdx, rdy, tpgron: false, sdrAt);
        }

        // Advance the bit reader past the refinement data (BMSIZE delimits it in Huffman mode).
        if (bmSize > 0)
        {
            bits.ReadAlignedBytes((int)bmSize);
        }

        return result;
    }

    // Decodes an aggregate symbol with more than one instance (§6.5.8.2.3, Huffman path): the
    // symbol's SYMWIDTH x HCHEIGHT bitmap is produced by a one-strip SBHUFF + SBREFINE text
    // region that places REFAGGNINST instances of the symbols available so far, sharing the
    // dictionary's Huffman bit reader. Table 17 fixes the tables (FS = B.6, DS = B.8,
    // DT = B.11, RDW/RDH/RDX/RDY = B.15, RSIZE = B.1), the symbol ID as a fixed-length
    // SBSYMCODELEN code, REFCORNER = TOPLEFT and SBCOMBOP = OR.
    private static Jbig2Bitmap DecodeHuffmanAggregateSymbol(
        byte[] data, int dataEnd, HuffmanReader bits, int symWidth, int hcHeight, int sdRTemplate,
        TemplatePixel[] sdrAt, IReadOnlyList<Jbig2Bitmap> inputSymbols, Jbig2Bitmap[] newSymbols,
        int decoded, int symCodeLen, int refAggInst)
    {
        Jbig2Bitmap symbol = new Jbig2Bitmap(symWidth, hcHeight);

        int available = inputSymbols.Count + decoded;
        if (available <= 0)
        {
            return symbol;
        }

        List<Jbig2Bitmap> symbolsSoFar = new List<Jbig2Bitmap>(available);
        for (int i = 0; i < inputSymbols.Count; i++)
        {
            symbolsSoFar.Add(inputSymbols[i]);
        }

        for (int i = 0; i < decoded; i++)
        {
            symbolsSoFar.Add(newSymbols[i]);
        }

        TextRegion.PlaceHuffmanInstances(
            data, dataEnd, bits, symbol, symbolsSoFar, symbolIdTable: null, symCodeLen,
            StandardHuffmanTables.GetStandardTable(6), StandardHuffmanTables.GetStandardTable(8),
            StandardHuffmanTables.GetStandardTable(11), strips: 1, refAggInst, sbDsOffset: 0,
            refCorner: 1 /* TOPLEFT */, sbCombOp: 0 /* OR */, transposed: false,
            sbRefine: true, sdRTemplate, sdrAt,
            StandardHuffmanTables.GetStandardTable(15), StandardHuffmanTables.GetStandardTable(15),
            StandardHuffmanTables.GetStandardTable(15), StandardHuffmanTables.GetStandardTable(15),
            StandardHuffmanTables.GetStandardTable(1));
        return symbol;
    }

    // Decodes a height-class collective bitmap (§6.5.9): a BMSIZE byte count (via the
    // SDHUFFBMSIZE table), then either an uncompressed TOTWIDTH x HCHEIGHT bitmap (BMSIZE
    // zero, rows byte-padded) or an MMR-coded bitmap (BMSIZE > 0, Table 19).
    private static Jbig2Bitmap DecodeHeightClassCollectiveBitmap(
        HuffmanReader bits, HuffmanTable bmSizeTable, int totWidth, int hcHeight)
    {
        long bmSize = bmSizeTable.DecodeValue(bits).Value;
        bits.AlignToByte();

        if (bmSize != 0)
        {
            // MMR-coded collective bitmap (§6.5.9, Table 19): BMSIZE bytes of T.6
            // (Group 4) data, decoded by the shared CCITT G4 decoder.
            byte[] mmrData = bits.ReadAlignedBytes(checked((int)bmSize));
            byte[] packed = CcittFaxFilter.DecodeMmr(mmrData, totWidth, hcHeight);
            return Jbig2Bitmap.FromPackedRows(packed, totWidth, hcHeight);
        }

        Jbig2Bitmap collective = new Jbig2Bitmap(totWidth, hcHeight);
        for (int y = 0; y < hcHeight; y++)
        {
            for (int x = 0; x < totWidth; x++)
            {
                collective.Set(x, y, bits.ReadBit());
            }

            bits.AlignToByte(); // Each uncompressed row is padded to a byte boundary.
        }

        return collective;
    }

    // Selects a Huffman table from a two-bit selection: 0/1 map to the given standard
    // table numbers; 3 takes the next user-supplied table (§B.2); other values are invalid.
    private static HuffmanTable PickTable(
        int selection, int table0, int table1, IReadOnlyList<HuffmanTable> userTables, ref int userCursor)
    {
        return selection switch
        {
            0 => StandardHuffmanTables.GetStandardTable(table0),
            1 => StandardHuffmanTables.GetStandardTable(table1),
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

    // Selects the exported symbols for a Huffman dictionary (§6.5.10): export run lengths
    // are decoded with standard Table B.1 rather than the IAEX arithmetic coder.
    private static List<Jbig2Bitmap> SelectExportedSymbolsHuffman(
        HuffmanReader bits, IReadOnlyList<Jbig2Bitmap> inputSymbols, Jbig2Bitmap[] newSymbols, int expectedExportCount)
    {
        int total = inputSymbols.Count + newSymbols.Length;
        List<Jbig2Bitmap> exported = new List<Jbig2Bitmap>(expectedExportCount);

        int index = 0;
        bool exportFlag = false;
        int runs = 0;
        while (index < total)
        {
            long runLength = StandardHuffmanTables.B1.DecodeValue(bits).Value;
            if (runLength < 0)
            {
                throw new FilterException(FilterName, "Invalid symbol-dictionary export run length.");
            }

            // Guard a malformed stream of all-zero runs from spinning forever.
            if (++runs > (2 * total) + 2)
            {
                throw new FilterException(FilterName, "Malformed symbol-dictionary export flags.");
            }

            for (long i = 0; i < runLength && index < total; i++, index++)
            {
                if (exportFlag)
                {
                    exported.Add(index < inputSymbols.Count
                        ? inputSymbols[index]
                        : newSymbols[index - inputSymbols.Count]);
                }
            }

            exportFlag = !exportFlag;
        }

        return exported;
    }

    private static List<Jbig2Bitmap> SelectExportedSymbols(
        MQDecoder mq,
        byte[] iaex,
        IReadOnlyList<Jbig2Bitmap> inputSymbols,
        Jbig2Bitmap[] newSymbols,
        int expectedExportCount)
    {
        int total = inputSymbols.Count + newSymbols.Length;
        List<Jbig2Bitmap> exported = new List<Jbig2Bitmap>(expectedExportCount);

        int index = 0;
        bool exportFlag = false;
        bool capped = false;
        while (index < total)
        {
            long run = ArithmeticIntegerCoder.Decode(mq, iaex)
                ?? throw new FilterException(FilterName, "Invalid symbol-dictionary export run length.");

            // LENIENT RECOVERY (D-477): a malformed export run that decodes to a negative
            // (32-bit-overflow) length is capped to the symbols that remain. The ITU
            // codeStreamTest1 TT3/TT4/TT7 fixtures decode this run as 0xFFFFFFF5
            // (= -11 signed); an independent decoder (jbig2dec) reads the same unsigned
            // 4294967285 and caps to the available count. A spec-valid stream can never
            // emit a run that overruns the input+new symbol total, so capping here only
            // changes the output of an already-malformed stream and never a valid one.
            // Strict spec behaviour (export every run exactly as decoded) is preserved
            // for all non-overflowing runs. See chuvadi-jbig2-conformance-findings.md.
            if (run < 0)
            {
                run = total - index;
                capped = true;
            }

            for (long i = 0; i < run && index < total; i++, index++)
            {
                if (exportFlag)
                {
                    exported.Add(index < inputSymbols.Count
                        ? inputSymbols[index]
                        : newSymbols[index - inputSymbols.Count]);
                }
            }

            exportFlag = !exportFlag;
        }

        if (capped)
        {
            PdfWorkScope.ReportWarning(new PdfWarning(
                PdfWarningKind.Jbig2RecoveryApplied,
                null,
                "JBIG2 symbol dictionary",
                "an export run length decoded out of range; capped to the "
                    + total.ToString(CultureInfo.InvariantCulture)
                    + " symbols available."));
        }

        return exported;
    }
}
