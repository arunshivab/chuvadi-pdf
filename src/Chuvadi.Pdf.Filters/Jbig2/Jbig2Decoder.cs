// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.88 (JBIG2) §7 (segments), §7.4.1 (region info),
//        §7.4.6 (generic region), §7.4.8 (page information).
// PHASE: Phase 2 — item 22, JBIG2 decode (generic-region path).
//
// Embedded-organisation decoder: parses a sequence of segments, builds the page
// bitmap from the page-information segment, decodes generic, symbol-dictionary,
// text, pattern-dictionary and halftone-region segments, and composites the regions
// onto the page. Arithmetic and MMR (T.6 Group 4) generic regions are both handled.

using System;
using System.Collections.Generic;
using System.Globalization;
using Chuvadi.Pdf.Primitives;

namespace Chuvadi.Pdf.Filters.Jbig2;

/// <summary>
/// Decodes an embedded-organisation JBIG2 stream into its page bitmap, handling
/// page-information, arithmetic generic-region, symbol-dictionary, text-region,
/// pattern-dictionary, and halftone-region segments (ITU-T T.88 §7).
/// </summary>
internal sealed class Jbig2Decoder
{
    private const uint UnknownLength = 0xFFFFFFFF;
    private const string FilterName = "JBIG2Decode";

    private readonly Dictionary<uint, List<Jbig2Bitmap>> _symbolDictionaries = new();
    private readonly List<uint> _symbolDictionaryOrder = new();
    private readonly Dictionary<uint, IReadOnlyList<Jbig2Bitmap>> _patternDictionaries = new();
    private readonly Dictionary<uint, HuffmanTable> _customTables = new();

    // Auxiliary-buffer page model (§8.2): each region segment's decoded bitmap is kept,
    // keyed by its segment number, so a later generic refinement region can refine a
    // referred region's buffer. When a refinement region refers to no such buffer, the
    // reference is the page bitmap under the region (§6.3.2 / §7.4.7.5).
    private readonly Dictionary<uint, Jbig2Bitmap> _regionBuffers = new();

    // Completed pages, in order, for a multi-page stream (§7.4.8): each page-information
    // segment starts a new page, so the previous page is kept here before the current one
    // is replaced. Decode returns the first page (the embedded PDF image is one page, and
    // a JBIG2 file's page 0 is the conformance reference).
    private readonly List<Jbig2Bitmap> _pages = new();
    private Jbig2Bitmap? _page;
    private int _pageDefaultPixel;

    /// <summary>
    /// Decodes <paramref name="data"/> (optionally preceded by shared
    /// <paramref name="globals"/> segments) into the page bitmap.
    /// </summary>
    /// <param name="data">The page segments of the embedded JBIG2 stream.</param>
    /// <param name="globals">Shared global segments, or null.</param>
    /// <returns>The assembled page bitmap (1 = black, JBIG2 convention).</returns>
    internal Jbig2Bitmap Decode(byte[] data, byte[]? globals)
    {
        ArgumentNullException.ThrowIfNull(data);

        if (globals is not null && globals.Length > 0)
        {
            ProcessSegments(globals);
        }

        ProcessSegments(data);

        // The first page: an earlier page is in _pages, a single page is still in _page.
        if (_pages.Count > 0)
        {
            return _pages[0];
        }

        return _page ?? new Jbig2Bitmap(0, 0);
    }

    private void ProcessSegments(byte[] data)
    {
        Jbig2Reader reader = new Jbig2Reader(data);

        while (reader.HasBytes(11))
        {
            PdfWorkScope.ThrowIfCancellationRequested(); // 3.34.0 (#20)
            SegmentHeader header = SegmentHeader.Read(reader);

            int dataEnd = header.DataLength == UnknownLength
                ? reader.Length
                : header.DataStart + (int)header.DataLength;
            if (dataEnd > reader.Length)
            {
                dataEnd = reader.Length;
            }

            ProcessSegment(header, data, dataEnd);

            reader.Position = dataEnd;
        }
    }

    private void ProcessSegment(SegmentHeader header, byte[] data, int dataEnd)
    {
        switch (header.Type)
        {
            case SegmentHeader.TypePageInformation:
                ReadPageInformation(data, header.DataStart);
                break;

            case SegmentHeader.TypeIntermediateGenericRegion:
            case SegmentHeader.TypeImmediateGenericRegion:
            case SegmentHeader.TypeImmediateLosslessGenericRegion:
                _regionBuffers[header.Number] = DecodeGenericRegion(data, header.DataStart, dataEnd);
                break;

            case SegmentHeader.TypeSymbolDictionary:
                DecodeSymbolDictionary(header, data, dataEnd);
                break;

            case SegmentHeader.TypeIntermediateTextRegion:
            case SegmentHeader.TypeImmediateTextRegion:
            case SegmentHeader.TypeImmediateLosslessTextRegion:
                _regionBuffers[header.Number] = DecodeTextRegion(header, data, dataEnd);
                break;

            case SegmentHeader.TypePatternDictionary:
                DecodePatternDictionary(header, data, dataEnd);
                break;

            case SegmentHeader.TypeIntermediateHalftoneRegion:
            case SegmentHeader.TypeImmediateHalftoneRegion:
            case SegmentHeader.TypeImmediateLosslessHalftoneRegion:
                _regionBuffers[header.Number] = DecodeHalftoneRegion(header, data, dataEnd);
                break;

            case SegmentHeader.TypeIntermediateGenericRefinementRegion:
            case SegmentHeader.TypeImmediateGenericRefinementRegion:
            case SegmentHeader.TypeImmediateLosslessGenericRefinementRegion:
                _regionBuffers[header.Number] = DecodeGenericRefinementRegion(header, data, dataEnd);
                break;

            case SegmentHeader.TypeTables:
                _customTables[header.Number] = CustomCodeTable.Parse(
                    new HuffmanReader(data, header.DataStart, dataEnd - header.DataStart));
                break;

            default:
                // Page-end / stripe-end / file-end and segments outside the
                // PR-1 scope carry no page geometry; skip them.
                break;
        }
    }

    private void ReadPageInformation(byte[] data, int start)
    {
        Jbig2Reader reader = new Jbig2Reader(data) { Position = start };

        uint width = reader.ReadUInt32();
        uint height = reader.ReadUInt32();
        reader.ReadUInt32(); // X resolution.
        reader.ReadUInt32(); // Y resolution.
        int flags = reader.ReadByte();
        _pageDefaultPixel = (flags >> 2) & 1;

        // A new page starts here; keep the page just finished (multi-page stream).
        if (_page is not null)
        {
            _pages.Add(_page);
            _page = null;
        }

        if (width == 0 || width > int.MaxValue)
        {
            throw new FilterException(FilterName, "Invalid JBIG2 page width.");
        }

        // An unknown page height is resolved by the regions composited onto it; the
        // page bitmap is then created lazily at first region with its full extent.
        if (height == UnknownLength || height == 0)
        {
            _page = null;
            return;
        }

        _page = CreatePage((int)width, (int)height);
    }

    private Jbig2Bitmap DecodeGenericRegion(byte[] data, int start, int dataEnd)
    {
        Jbig2Reader reader = new Jbig2Reader(data) { Position = start };

        // Region segment information (§7.4.1).
        uint regionWidth = reader.ReadUInt32();
        uint regionHeight = reader.ReadUInt32();
        uint regionX = reader.ReadUInt32();
        uint regionY = reader.ReadUInt32();
        int regionFlags = reader.ReadByte();
        int combinationOperator = regionFlags & 0x07;

        // Generic region flags (§7.4.6.2): bit 0 MMR, bits 1-2 GBTEMPLATE, bit 3 TPGDON,
        // bit 4 EXTTEMPLATE (extended reference template; used only when GBTEMPLATE = 0).
        int genericFlags = reader.ReadByte();
        bool mmr = (genericFlags & 0x01) != 0;
        int template = (genericFlags >> 1) & 0x03;
        bool tpgdon = (genericFlags & 0x08) != 0;
        bool extTemplate = (genericFlags & 0x10) != 0;

        int width = (int)regionWidth;
        int height = (int)regionHeight;
        Jbig2Bitmap region;

        if (mmr)
        {
            // MMR-coded generic region (§6.2.6): no adaptive-template pixels follow
            // the flags; the remaining segment data is one T.6 (Group 4) bitmap.
            byte[] mmrData = new byte[dataEnd - reader.Position];
            Array.Copy(data, reader.Position, mmrData, 0, mmrData.Length);
            byte[] packed = CcittFaxFilter.DecodeMmr(mmrData, width, height);
            region = Jbig2Bitmap.FromPackedRows(packed, width, height);
        }
        else
        {
            // GBTEMPLATE 0 with EXTTEMPLATE 1 uses the 12-AT-pixel extended template
            // (§6.2.5.3); otherwise four AT pairs for template 0, one for templates 1-3.
            int effectiveTemplate = template == 0 && extTemplate ? GenericRegion.ExtendedTemplate0 : template;

            // Adaptive template pixels (§7.4.6.3): twelve pairs for the extended template,
            // four for template 0, one otherwise.
            int atCount = effectiveTemplate == GenericRegion.ExtendedTemplate0 ? 12 : (template == 0 ? 4 : 1);
            TemplatePixel[] at = new TemplatePixel[atCount];
            for (int i = 0; i < atCount; i++)
            {
                int ax = reader.ReadSByte();
                int ay = reader.ReadSByte();
                at[i] = new TemplatePixel(ax, ay);
            }

            MQDecoder mq = new MQDecoder(data, reader.Position, dataEnd);
            byte[] cx = new byte[GenericRegion.ContextSize(effectiveTemplate, at)];
            region = GenericRegion.Decode(mq, cx, width, height, effectiveTemplate, at, tpgdon);
        }

        Composite(region, (int)regionX, (int)regionY, combinationOperator);
        return region;
    }

    private void DecodeSymbolDictionary(SegmentHeader header, byte[] data, int dataEnd)
    {
        // A plain symbol dictionary's input symbols are exactly its referred-to
        // dictionaries' exports; one that refers to none has zero input symbols. A
        // refinement dictionary (SDREFAGG), however, refines a prior symbol set, so if it
        // refers to none the lenient fallback supplies the dictionaries decoded so far
        // (D-479). SDREFAGG is bit 1 of the dictionary flags (first two bytes, §7.4.2.1.1).
        int sdFlags = (data[header.DataStart] << 8) | data[header.DataStart + 1];
        bool sdRefAgg = (sdFlags & 0x0002) != 0;
        List<Jbig2Bitmap> input = GatherSymbols(
            header.ReferredTo, allowFallbackToAllDictionaries: sdRefAgg, "JBIG2 refinement symbol dictionary");
        List<Jbig2Bitmap> exported = SymbolDictionary.Decode(
            data, header.DataStart, dataEnd, input, GatherTables(header.ReferredTo));
        if (!_symbolDictionaries.ContainsKey(header.Number))
        {
            _symbolDictionaryOrder.Add(header.Number);
        }

        _symbolDictionaries[header.Number] = exported;
    }

    private Jbig2Bitmap DecodeTextRegion(SegmentHeader header, byte[] data, int dataEnd)
    {
        List<Jbig2Bitmap> symbols = GatherSymbols(
            header.ReferredTo, allowFallbackToAllDictionaries: true, "JBIG2 text region");
        RegionResult result = TextRegion.Decode(
            data, header.DataStart, dataEnd, symbols, GatherTables(header.ReferredTo));
        Composite(result.Bitmap, result.X, result.Y, result.CombinationOperator);
        return result.Bitmap;
    }

    private void DecodePatternDictionary(SegmentHeader header, byte[] data, int dataEnd)
    {
        IReadOnlyList<Jbig2Bitmap> patterns = PatternDictionary.Decode(data, header.DataStart, dataEnd);
        _patternDictionaries[header.Number] = patterns;
    }

    private Jbig2Bitmap DecodeHalftoneRegion(SegmentHeader header, byte[] data, int dataEnd)
    {
        IReadOnlyList<Jbig2Bitmap> patterns = GatherPatterns(header.ReferredTo);
        RegionResult result = HalftoneRegion.Decode(data, header.DataStart, dataEnd, patterns);
        Composite(result.Bitmap, result.X, result.Y, result.CombinationOperator);
        return result.Bitmap;
    }

    // Decodes a generic refinement region segment (§7.4.7): the region refines a reference
    // bitmap via the generic refinement procedure (§6.3). The reference is a referred
    // region's buffer, or — when the segment refers to no region — the page bitmap under
    // the region (§6.3.2 / §7.4.7.5, with GRREFERENCEDX/DY = 0). An immediate region is
    // combined onto the page with the external combination operator; the refined bitmap is
    // also returned so it becomes this segment's region buffer for later refinement.
    private Jbig2Bitmap DecodeGenericRefinementRegion(SegmentHeader header, byte[] data, int dataEnd)
    {
        Jbig2Reader reader = new Jbig2Reader(data) { Position = header.DataStart };

        uint regionWidth = reader.ReadUInt32();
        uint regionHeight = reader.ReadUInt32();
        uint regionX = reader.ReadUInt32();
        uint regionY = reader.ReadUInt32();
        int regionFlags = reader.ReadByte();
        int combinationOperator = regionFlags & 0x07;

        // Generic refinement region flags (§7.4.7.2): bit 0 = GRTEMPLATE, bit 1 = TPGRON.
        int refFlags = reader.ReadByte();
        int template = refFlags & 0x01;
        bool tpgron = (refFlags & 0x02) != 0;

        // Refinement AT flags (§7.4.7.3): two pairs, present only for GRTEMPLATE 0.
        TemplatePixel[] at = RefinementRegion.DefaultAt(template);
        if (template == 0)
        {
            int ra1x = reader.ReadSByte();
            int ra1y = reader.ReadSByte();
            int ra2x = reader.ReadSByte();
            int ra2y = reader.ReadSByte();
            at = new[] { new TemplatePixel(ra1x, ra1y), new TemplatePixel(ra2x, ra2y) };
        }

        int width = (int)regionWidth;
        int height = (int)regionHeight;
        Jbig2Bitmap reference = ReferenceForRefinement(header.ReferredTo, (int)regionX, (int)regionY, width, height);

        MQDecoder mq = new MQDecoder(data, reader.Position, dataEnd);
        byte[] cx = new byte[RefinementRegion.ContextSize(template)];
        Jbig2Bitmap refined = RefinementRegion.Decode(
            mq, cx, width, height, template, reference, dx: 0, dy: 0, tpgron, at);

        if (header.Type != SegmentHeader.TypeIntermediateGenericRefinementRegion)
        {
            Composite(refined, (int)regionX, (int)regionY, combinationOperator);
        }

        return refined;
    }

    // The reference bitmap for a generic refinement region: the first referred-to region's
    // stored buffer when present, otherwise a copy of the page bitmap under the region.
    private Jbig2Bitmap ReferenceForRefinement(IReadOnlyList<uint> referredTo, int x, int y, int width, int height)
    {
        foreach (uint reference in referredTo)
        {
            if (_regionBuffers.TryGetValue(reference, out Jbig2Bitmap? buffer))
            {
                return buffer;
            }
        }

        Jbig2Bitmap fromPage = new Jbig2Bitmap(width, height);
        if (_page is not null)
        {
            for (int ry = 0; ry < height; ry++)
            {
                int py = y + ry;
                if (py < 0 || py >= _page.Height)
                {
                    continue;
                }

                for (int rx = 0; rx < width; rx++)
                {
                    int px = x + rx;
                    if (px < 0 || px >= _page.Width)
                    {
                        continue;
                    }

                    fromPage.Set(rx, ry, _page.Get(px, py));
                }
            }
        }

        return fromPage;
    }

    // Collects, in reference order, the user-supplied Huffman tables of the referred-to
    // code-table segments, to fill the "user-supplied" table selections of a Huffman
    // symbol dictionary or text region in the order the spec resolves them (§B.2 / §7.4.13).
    private List<HuffmanTable> GatherTables(IReadOnlyList<uint> referredTo)
    {
        List<HuffmanTable> tables = new List<HuffmanTable>();
        foreach (uint reference in referredTo)
        {
            if (_customTables.TryGetValue(reference, out HuffmanTable? table))
            {
                tables.Add(table);
            }
        }

        return tables;
    }

    // A halftone region refers to exactly one pattern dictionary (§7.4.5); return the
    // first referred-to dictionary's patterns.
    private IReadOnlyList<Jbig2Bitmap> GatherPatterns(IReadOnlyList<uint> referredTo)
    {
        foreach (uint reference in referredTo)
        {
            if (_patternDictionaries.TryGetValue(reference, out IReadOnlyList<Jbig2Bitmap>? patterns))
            {
                return patterns;
            }
        }

        throw new FilterException(FilterName, "Halftone region: no referred pattern dictionary.");
    }

    // Collects, in reference order, the exported symbols of the referred-to
    // symbol-dictionary segments. The fallback (all dictionaries, in decode order) is used
    // for text regions that refer to none, and for refinement symbol dictionaries that
    // refer to none (their refined symbols need a prior symbol set) — never for a plain
    // symbol dictionary, which genuinely starts from zero input symbols.
    private List<Jbig2Bitmap> GatherSymbols(
        IReadOnlyList<uint> referredTo, bool allowFallbackToAllDictionaries, string warningSubject)
    {
        List<Jbig2Bitmap> symbols = new List<Jbig2Bitmap>();
        foreach (uint reference in referredTo)
        {
            if (_symbolDictionaries.TryGetValue(reference, out List<Jbig2Bitmap>? dictionary))
            {
                symbols.AddRange(dictionary);
            }
        }

        // LENIENT RECOVERY (D-477 / D-479): a text region, or a refinement symbol
        // dictionary, whose referred-to segments yield no symbols at all falls back to
        // every symbol dictionary decoded so far, in decode order. The ITU codeStreamTest1
        // TT3/TT4/TT7 and codeStreamTest2 TT6 text regions, and the codeStreamTest1 TT5
        // refinement symbol dictionary, carry no referred dictionary (jbig2dec reports
        // "refers to no symbol dictionaries" on the same bytes); their expected images were
        // produced by a decoder lenient in exactly this way. A spec-valid text region
        // always refers to a non-empty dictionary, and a spec-valid refinement dictionary
        // refers to the dictionary of the symbols it refines, so symbols.Count is never 0
        // for a valid stream and this fallback can only change the output of an
        // already-malformed stream. It is never enabled for a plain (non-refinement) symbol
        // dictionary, which correctly starts from zero input symbols. See
        // chuvadi-jbig2-conformance-findings.md.
        if (allowFallbackToAllDictionaries && symbols.Count == 0)
        {
            foreach (uint number in _symbolDictionaryOrder)
            {
                symbols.AddRange(_symbolDictionaries[number]);
            }

            if (_symbolDictionaryOrder.Count > 0)
            {
                PdfWorkScope.ReportWarning(new PdfWarning(
                    PdfWarningKind.Jbig2RecoveryApplied,
                    null,
                    warningSubject,
                    "referred to no symbol dictionary; fell back to all "
                        + _symbolDictionaryOrder.Count.ToString(CultureInfo.InvariantCulture)
                        + " dictionaries decoded so far."));
            }
        }

        return symbols;
    }

    private void Composite(Jbig2Bitmap region, int x, int y, int combinationOperator)
    {
        if (_page is null)
        {
            // No (or unknown-height) page information: the region defines the page.
            _page = CreatePage(x + region.Width, y + region.Height);
        }
        else if (x + region.Width > _page.Width || y + region.Height > _page.Height)
        {
            // Grow the page to contain a region that exceeds the declared extent.
            Jbig2Bitmap grown = CreatePage(
                Math.Max(_page.Width, x + region.Width),
                Math.Max(_page.Height, y + region.Height));
            CombineInto(grown, _page, 0, 0, 4);
            _page = grown;
        }

        CombineInto(_page, region, x, y, combinationOperator);
    }

    private Jbig2Bitmap CreatePage(int width, int height)
    {
        Jbig2Bitmap page = new Jbig2Bitmap(width, height);
        if (_pageDefaultPixel == 1)
        {
            for (int i = 0; i < page.Data.Length; i++)
            {
                page.Data[i] = 1;
            }
        }

        return page;
    }

    // External combination operators (§7.4.8.5 / Table 35):
    // 0 OR, 1 AND, 2 XOR, 3 XNOR, 4 REPLACE.
    private static void CombineInto(Jbig2Bitmap target, Jbig2Bitmap source, int x, int y, int op)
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
                int t = target.Get(tx, ty);
                int result = op switch
                {
                    0 => t | s,
                    1 => t & s,
                    2 => t ^ s,
                    3 => (t ^ s) ^ 1,
                    _ => s,
                };
                target.Set(tx, ty, result);
            }
        }
    }
}
