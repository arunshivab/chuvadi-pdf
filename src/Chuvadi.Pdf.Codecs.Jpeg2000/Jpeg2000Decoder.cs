// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.800 — the end-to-end decode orchestration: codestream parse →
//        per-tile Tier-2 packet walk → Tier-1 code-block decode → subband
//        assembly → dequantisation → multi-level inverse DWT → component
//        transform → level shift. Wires the reversible (5/3) and irreversible
//        (9/7) paths for a single tile with one precinct per resolution, all
//        five progression orders, SOP/EPH, termination, and per-component COC/QCC
//        overrides (independent decomposition levels, code-block geometry and
//        quantisation per component). Tiling and multiple precincts build next.
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 12

using System;
using System.Collections.Generic;

namespace Chuvadi.Pdf.Codecs.Jpeg2000;

/// <summary>
/// Decodes a JPEG 2000 Part-1 codestream (or JP2 file) to component sample
/// planes (ITU-T T.800). Entry point for the PDF <c>/JPXDecode</c> image path.
/// </summary>
public static class Jpeg2000Decoder
{
    /// <summary>
    /// Decodes a codestream or JP2 file to its component sample planes.
    /// </summary>
    /// <param name="data">The raw <c>/JPXDecode</c> bytes (codestream or JP2 file).</param>
    /// <param name="limits">Resource caps for untrusted input; defaults applied when null.</param>
    /// <param name="resolutionReduction">How many of the finest wavelet resolution levels to discard: 0 decodes at full resolution, 1 at half, and so on (ITU-T T.800 §B.5). Clamped per component to that component's decomposition depth.</param>
    /// <returns>The decoded component planes and geometry.</returns>
    public static DecodedImage Decode(byte[] data, Jpeg2000Limits? limits = null, int resolutionReduction = 0)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (resolutionReduction < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(resolutionReduction), "Resolution reduction must be non-negative.");
        }

        byte[] codestream = Jp2Container.IsJp2(data) ? Jp2Container.ExtractCodestream(data) : data;
        Jpeg2000Codestream cs = Jpeg2000CodestreamParser.Parse(codestream, limits);

        int imageWidth = (int)cs.Size.ImageWidth;
        int imageHeight = (int)cs.Size.ImageHeight;
        int numComponents = cs.Size.Components.Count;

        int tileCols = (int)cs.Size.TileColumns;
        int tileRows = (int)cs.Size.TileRows;

        // Allocate the full-image sample planes (per component, at that component's
        // sub-sampled, resolution-reduced dimensions). Each tile reconstructs
        // independently and writes its samples into these planes at the
        // tile-component origin. A reduced-resolution decode drops the finest
        // resolutionReduction wavelet levels, so each dimension is halved that
        // many times (ITU-T T.800 §B.5).
        int[][] planes = new int[numComponents][];
        int[] widths = new int[numComponents];
        int[] heights = new int[numComponents];
        int[] depths = new int[numComponents];
        bool[] signs = new bool[numComponents];
        for (int c = 0; c < numComponents; c++)
        {
            ComponentSize info = cs.Size.Components[c];
            int fullWidth = CeilDiv(imageWidth, info.SubsampleX);
            int fullHeight = CeilDiv(imageHeight, info.SubsampleY);
            int levels = EffectiveCoding(cs, cs.DefaultCodingStyle, c).DecompositionLevels;
            int drop = Math.Min(resolutionReduction, levels);
            widths[c] = CeilShiftRight(fullWidth, drop);
            heights[c] = CeilShiftRight(fullHeight, drop);
            depths[c] = info.BitDepth;
            signs[c] = info.Signed;
            planes[c] = new int[widths[c] * heights[c]];
        }

        for (int ty = 0; ty < tileRows; ty++)
        {
            for (int tx = 0; tx < tileCols; tx++)
            {
                int tileIndex = (ty * tileCols) + tx;
                long tileX0 = Math.Max(cs.Size.TileOffsetX + ((long)tx * cs.Size.TileWidth), cs.Size.ImageOffsetX);
                long tileY0 = Math.Max(cs.Size.TileOffsetY + ((long)ty * cs.Size.TileHeight), cs.Size.ImageOffsetY);
                long tileX1 = Math.Min(cs.Size.TileOffsetX + ((long)(tx + 1) * cs.Size.TileWidth), cs.Size.GridWidth);
                long tileY1 = Math.Min(cs.Size.TileOffsetY + ((long)(ty + 1) * cs.Size.TileHeight), cs.Size.GridHeight);
                DecodeTileInto(cs, codestream, tileIndex, tileX0, tileY0, tileX1, tileY1, planes, widths, resolutionReduction);
            }
        }

        int reducedImageWidth = CeilShiftRight(imageWidth, resolutionReduction);
        int reducedImageHeight = CeilShiftRight(imageHeight, resolutionReduction);
        return new DecodedImage(reducedImageWidth, reducedImageHeight, planes, widths, heights, depths, signs);
    }

    private static int CeilShiftRight(int value, int shift)
    {
        return (int)(((long)value + (1L << shift) - 1) >> shift);
    }

    private static void DecodeTileInto(Jpeg2000Codestream cs, byte[] codestream, int tileIndex, long tileX0, long tileY0, long tileX1, long tileY1, int[][] planes, int[] planeWidths, int resolutionReduction)
    {
        CodingStyleParameters tileCod = TileCoding(cs, tileIndex);
        QuantizationParameters tileQcd = TileQuant(cs, tileIndex);
        byte[] tileData = GatherTileData(codestream, cs, tileIndex);
        int numComponents = cs.Size.Components.Count;

        Component[] components = new Component[numComponents];
        CodingStyleParameters[] codingStyles = new CodingStyleParameters[numComponents];
        int[] componentResolutions = new int[numComponents];
        int[] roiShifts = new int[numComponents];
        int[] stopLevels = new int[numComponents];
        int[] reducedWidth = new int[numComponents];
        int[] reducedHeight = new int[numComponents];
        int[] originX = new int[numComponents];
        int[] originY = new int[numComponents];
        for (int c = 0; c < numComponents; c++)
        {
            CodingStyleParameters componentCod = EffectiveCoding(cs, tileCod, c);
            QuantizationParameters componentQcd = EffectiveQuant(cs, tileQcd, c);

            if ((componentCod.CodeBlockStyle & ~0x3F) != 0)
            {
                // Wired: selective arithmetic bypass (0x01), context reset (0x02),
                // termination (0x04), vertically-causal context (0x08), predictable
                // termination (0x10, a decode no-op) and segmentation symbols
                // (0x20) — every defined code-block style bit. An undefined bit
                // skips rather than mis-decodes.
                throw new Jpeg2000Exception("This code-block style mode is not yet supported by this build.");
            }

            ComponentSize info = cs.Size.Components[c];
            int tcx0 = CeilDiv((int)tileX0, info.SubsampleX);
            int tcy0 = CeilDiv((int)tileY0, info.SubsampleY);
            int tcx1 = CeilDiv((int)tileX1, info.SubsampleX);
            int tcy1 = CeilDiv((int)tileY1, info.SubsampleY);

            int tileCompWidth = tcx1 - tcx0;
            int tileCompHeight = tcy1 - tcy0;
            int roiShift = EffectiveRoiShift(cs, tileIndex, c);
            int levels = componentCod.DecompositionLevels;
            components[c] = BuildComponent(tileCompWidth, tileCompHeight, tcx0, tcy0, levels, componentCod, componentQcd, info.BitDepth, roiShift);
            codingStyles[c] = componentCod;
            componentResolutions[c] = levels + 1;
            roiShifts[c] = roiShift;

            int drop = Math.Min(resolutionReduction, levels);
            int stop = levels - drop;
            stopLevels[c] = stop;

            // Canvas-anchored kept-resolution extent (equals the tile-at-origin size
            // when the origin is even, so even-origin tiles are unaffected).
            reducedWidth[c] = CeilShiftRight(tcx1, levels - stop) - CeilShiftRight(tcx0, levels - stop);
            reducedHeight[c] = CeilShiftRight(tcy1, levels - stop) - CeilShiftRight(tcy0, levels - stop);
            originX[c] = CeilShiftRight(tcx0 - CeilDiv((int)cs.Size.ImageOffsetX, info.SubsampleX), drop);
            originY[c] = CeilShiftRight(tcy0 - CeilDiv((int)cs.Size.ImageOffsetY, info.SubsampleY), drop);
        }

        int[] subsampleX = new int[numComponents];
        int[] subsampleY = new int[numComponents];
        for (int c = 0; c < numComponents; c++)
        {
            subsampleX[c] = cs.Size.Components[c].SubsampleX;
            subsampleY[c] = cs.Size.Components[c].SubsampleY;
        }

        PacketReadContext packetContext = new PacketReadContext
        {
            TileX0 = (int)tileX0,
            TileY0 = (int)tileY0,
            TileX1 = (int)tileX1,
            TileY1 = (int)tileY1,
            Progression = tileCod.Progression,
            Layers = tileCod.Layers,
            ComponentResolutions = componentResolutions,
            SubsampleX = subsampleX,
            SubsampleY = subsampleY,
        };
        ReadPackets(packetContext, tileData, components, codingStyles, TilePoc(cs, tileIndex), GatherPackedHeaders(cs, tileIndex));

        // Each component is reconstructed with its own wavelet kernel: COC can give
        // one component the reversible 5/3 and another the irreversible 9/7.
        bool[] reversibleComponent = new bool[numComponents];
        for (int c = 0; c < numComponents; c++)
        {
            reversibleComponent[c] = codingStyles[c].Transform == WaveletTransform.Reversible53;
            if (reversibleComponent[c])
            {
                ReconstructReversibleComponent(components[c], codingStyles[c].CodeBlockStyle, roiShifts[c], stopLevels[c], tileData);
            }
            else
            {
                ReconstructIrreversibleComponent(components[c], codingStyles[c].CodeBlockStyle, roiShifts[c], stopLevels[c], tileData);
            }
        }

        // The component transform acts pixel-wise on identically-sized components;
        // under a reduced-resolution decode only the kept top-left rectangle holds
        // real samples (the rest is zero), and that rectangle is the same index
        // range in every component, so the transform over the whole array leaves
        // the kept region correct and the zero padding untouched. A tile that uses
        // the component transform uses one kernel for all three (RCT with 5/3, ICT
        // with 9/7), so component 0's kernel decides which inverse applies.
        if (tileCod.MultipleComponentTransform == 1 && numComponents >= 3)
        {
            if (reversibleComponent[0])
            {
                ReversibleColorTransform.Inverse(components[0].Samples, components[1].Samples, components[2].Samples);
            }
            else
            {
                IrreversibleColorTransform.Inverse(components[0].SamplesD!, components[1].SamplesD!, components[2].SamplesD!);
            }
        }

        for (int c = 0; c < numComponents; c++)
        {
            ComponentSize info = cs.Size.Components[c];
            int regionWidth = reducedWidth[c];
            int regionHeight = reducedHeight[c];
            int[] tilePlane = reversibleComponent[c]
                ? LevelShiftComponent(components[c], info, regionWidth, regionHeight)
                : LevelShiftComponentDouble(components[c], info, regionWidth, regionHeight);
            int planeWidth = planeWidths[c];
            int[] plane = planes[c];
            for (int row = 0; row < regionHeight; row++)
            {
                int source = row * regionWidth;
                int destination = ((originY[c] + row) * planeWidth) + originX[c];
                Array.Copy(tilePlane, source, plane, destination, regionWidth);
            }
        }
    }

    private static Component BuildComponent(int width, int height, int originX, int originY, int numLevels, CodingStyleParameters cod, QuantizationParameters qcd, int bitDepth, int roiShift)
    {
        int cbExpX = cod.CodeBlockWidthExp + 2;
        int cbExpY = cod.CodeBlockHeightExp + 2;
        int guard = qcd.GuardBits;
        Component component = new Component(width, height, numLevels, originX, originY);

        // Canvas-anchored resolution extents (ITU-T T.800 §B.5): resolution r spans
        // ceil(origin / 2^(N-r)) .. ceil(end / 2^(N-r)) on the reference grid, so a
        // tile-component with an odd origin has resolution/subband sizes that the
        // tile-at-origin formula would get wrong.
        int endX = originX + width;
        int endY = originY + height;
        int ResWidth(int res) => CeilShiftRight(endX, numLevels - res) - CeilShiftRight(originX, numLevels - res);
        int ResHeight(int res) => CeilShiftRight(endY, numLevels - res) - CeilShiftRight(originY, numLevels - res);

        int subbandIndex = 0;
        for (int r = 0; r <= numLevels; r++)
        {
            (int precinctExpX, int precinctExpY) = PrecinctExponents(cod, r);
            int shift = numLevels - r;
            int trx0 = CeilShiftRight(originX, shift);
            int try0 = CeilShiftRight(originY, shift);
            int trx1 = CeilShiftRight(endX, shift);
            int try1 = CeilShiftRight(endY, shift);
            int resWidth = trx1 - trx0;
            int resHeight = try1 - try0;

            // Canvas-anchored precinct counts (ITU-T T.800 §B.6): the precinct grid
            // is anchored to the reference grid, so the span is ceil(end/2^PP) minus
            // floor(start/2^PP). For an origin-aligned tile this reduces to
            // ceil(size/2^PP). An empty resolution (a high decomposition level on a
            // small tile-component) has no precincts and emits no packet.
            int numPrecinctsX = resWidth > 0 ? CeilShiftRight(trx1, precinctExpX) - (trx0 >> precinctExpX) : 0;
            int numPrecinctsY = resHeight > 0 ? CeilShiftRight(try1, precinctExpY) - (try0 >> precinctExpY) : 0;

            List<Subband> bands = new List<Subband>();
            int indexHolder = subbandIndex;

            void AddBand(SubbandOrientation orientation, int bandWidth, int bandHeight, int ox, int oy, int bandX0, int bandY0)
            {
                Subband sb = BuildSubband(orientation, bandWidth, bandHeight, ox, oy, bandX0, bandY0, trx0, try0, r, cbExpX, cbExpY, precinctExpX, precinctExpY, guard, qcd, numLevels, bitDepth, roiShift, indexHolder);
                indexHolder++;

                // An empty subband (zero width or height at a degenerate image
                // size) carries no code-blocks, so it is absent from the packet
                // stream entirely; skip it (but its quantisation index is still
                // consumed above).
                if (sb.CbCols > 0 && sb.CbRows > 0)
                {
                    bands.Add(sb);
                }
            }

            if (r == 0)
            {
                AddBand(SubbandOrientation.LL, resWidth, resHeight, 0, 0, trx0, try0);
            }
            else
            {
                // Canvas-anchored low/high split and subband origins (ITU-T T.800
                // Eq B-15): the detail bands sit at level nb = N-r+1; the high bands
                // are shifted by half a level cell before the divide.
                int nb = shift + 1;
                int half = 1 << (nb - 1);
                int lowX0 = CeilShiftRight(originX, nb);
                int lowY0 = CeilShiftRight(originY, nb);
                int highX0 = CeilShiftRight(originX - half, nb);
                int highY0 = CeilShiftRight(originY - half, nb);
                int lowX = ResWidth(r - 1);
                int highX = resWidth - lowX;
                int lowY = ResHeight(r - 1);
                int highY = resHeight - lowY;
                AddBand(SubbandOrientation.HL, highX, lowY, lowX, 0, highX0, lowY0);
                AddBand(SubbandOrientation.LH, lowX, highY, 0, lowY, lowX0, highY0);
                AddBand(SubbandOrientation.HH, highX, highY, lowX, lowY, highX0, highY0);
            }

            subbandIndex = indexHolder;
            Precinct[] precincts = BuildPrecincts(bands, numPrecinctsX, numPrecinctsY);
            component.Resolutions[r] = new Resolution(bands.ToArray(), precincts, numPrecinctsX, numPrecinctsY);
        }

        return component;
    }

    private static Precinct[] BuildPrecincts(List<Subband> bands, int numPrecinctsX, int numPrecinctsY)
    {
        Precinct[] precincts = new Precinct[numPrecinctsX * numPrecinctsY];
        int index = 0;
        for (int py = 0; py < numPrecinctsY; py++)
        {
            for (int px = 0; px < numPrecinctsX; px++)
            {
                List<PrecinctBand> precinctBands = new List<PrecinctBand>();
                foreach (Subband band in bands)
                {
                    (int cbx0, int columns) = PrecinctBlockRange(band.CbAnchorX, band.CbCols, band.CbExpX, band.BandPrecinctExpX, band.PrecinctOriginX, px);
                    (int cby0, int rows) = PrecinctBlockRange(band.CbAnchorY, band.CbRows, band.CbExpY, band.BandPrecinctExpY, band.PrecinctOriginY, py);

                    // A band contributes to this precinct only where its code-block
                    // sub-grid is non-empty; elsewhere the precinct carries no bits
                    // for it.
                    if (columns > 0 && rows > 0)
                    {
                        precinctBands.Add(new PrecinctBand(band, cbx0, cby0, columns, rows));
                    }
                }

                precincts[index] = new Precinct(precinctBands.ToArray());
                index++;
            }
        }

        return precincts;
    }

    // The contiguous run of code-block columns (or rows) of a band that fall in
    // precinct index <paramref name="pc"/>: a code-block at anchored grid index
    // (anchor + i) belongs to precinct ((anchor + i) >> (bandPrecinctExp - cbExp))
    // − precinctOrigin. Because the code-block size is capped at the precinct size,
    // every block lands wholly in one precinct, so the matching blocks form a run.
    private static (int Start, int Count) PrecinctBlockRange(int anchor, int cbCount, int cbExp, int bandPrecinctExp, int precinctOrigin, int pc)
    {
        int step = bandPrecinctExp - cbExp;
        long lo = (long)(precinctOrigin + pc) << step;
        long hi = (long)(precinctOrigin + pc + 1) << step;
        int start = (int)Math.Max(0, lo - anchor);
        int end = (int)Math.Min(cbCount, hi - anchor);
        return end > start ? (start, end - start) : (0, 0);
    }

    private static Subband BuildSubband(SubbandOrientation orientation, int bandWidth, int bandHeight, int offsetX, int offsetY, int bandX0, int bandY0, int resStartX, int resStartY, int resolution, int cbExpX, int cbExpY, int precinctExpX, int precinctExpY, int guard, QuantizationParameters qcd, int numLevels, int bitDepth, int roiShift, int subbandIndex)
    {
        int effX = PartitionGeometry.EffectiveCodeBlockExp(cbExpX, precinctExpX, resolution);
        int effY = PartitionGeometry.EffectiveCodeBlockExp(cbExpY, precinctExpY, resolution);

        // Canvas-anchored code-block grid: the grid lines are reference-grid
        // multiples of the code-block size, so the band's first block may be a
        // partial cell at an odd/offset origin.
        int bandX1 = bandX0 + bandWidth;
        int bandY1 = bandY0 + bandHeight;
        int anchorX = bandX0 >> effX;
        int anchorY = bandY0 >> effY;
        int cbCols = bandWidth > 0 ? CeilShiftRight(bandX1, effX) - anchorX : 0;
        int cbRows = bandHeight > 0 ? CeilShiftRight(bandY1, effY) - anchorY : 0;
        int bandPrecinctExpX = resolution == 0 ? precinctExpX : precinctExpX - 1;
        int bandPrecinctExpY = resolution == 0 ? precinctExpY : precinctExpY - 1;

        // The code-block-to-precinct origin must be the RESOLUTION precinct-grid
        // origin (resStart >> precinctExp), the same value the position-order walker
        // uses, so the two agree on the precinct index of each code-block. Deriving
        // it from the band origin (bandX0 >> (precinctExp-1)) rounds differently at
        // some offset origins and mislabels code-blocks (ITU-T T.800 §B.6).
        int precinctOriginX = resStartX >> precinctExpX;
        int precinctOriginY = resStartY >> precinctExpY;
        (int mb, double stepSize) = SubbandQuant(qcd, subbandIndex, numLevels, resolution, orientation, bitDepth, guard);

        // A max-shift ROI lifts region-of-interest coefficients by roiShift bit
        // planes, so the code-block carries that many extra magnitude planes;
        // the shift is undone per-coefficient after Tier-1 (ITU-T T.800 Annex H).
        Subband band = new Subband(orientation, bandWidth, bandHeight, offsetX, offsetY, effX, effY, cbCols, cbRows, mb + roiShift, stepSize, anchorX, anchorY, bandPrecinctExpX, bandPrecinctExpY, precinctOriginX, precinctOriginY);
        for (int cy = 0; cy < cbRows; cy++)
        {
            int blkY0 = Math.Max(0, ((anchorY + cy) << effY) - bandY0);
            int blkY1 = Math.Min(bandHeight, ((anchorY + cy + 1) << effY) - bandY0);
            for (int cx = 0; cx < cbCols; cx++)
            {
                int blkX0 = Math.Max(0, ((anchorX + cx) << effX) - bandX0);
                int blkX1 = Math.Min(bandWidth, ((anchorX + cx + 1) << effX) - bandX0);
                band.Blocks[(cy * cbCols) + cx] = new CodeBlock(blkX1 - blkX0, blkY1 - blkY0, blkX0, blkY0);
            }
        }

        return band;
    }

    private static void ReadPackets(PacketReadContext ctx, byte[] tileData, Component[] components, CodingStyleParameters[] codingStyles, IReadOnlyList<ProgressionChange> progressionChanges, byte[] packedHeaders)
    {
        // When PPT/PPM packed packet headers are present, every packet header is
        // read from that one continuous bit-stream (a single reader whose position
        // persists across packets) while the bodies stay in the tile data.
        PacketBitReader? headerReader = packedHeaders.Length > 0
            ? new PacketBitReader(packedHeaders, 0, packedHeaders.Length)
            : null;

        int cursor = 0;
        foreach ((int c, int r, int prec, int layer) in PacketSequence(ctx, components, codingStyles, progressionChanges))
        {
            Precinct precinct = components[c].Resolutions[r].Precincts[prec];
            cursor = ReadOnePacket(tileData, cursor, precinct, layer, codingStyles[c], headerReader);
        }
    }

    // Everything the packet walker needs about the tile's position on the
    // reference grid and the per-component progression parameters.
    private sealed class PacketReadContext
    {
        internal int TileX0 { get; init; }

        internal int TileY0 { get; init; }

        internal int TileX1 { get; init; }

        internal int TileY1 { get; init; }

        internal ProgressionOrder Progression { get; init; }

        internal int Layers { get; init; }

        internal int[] ComponentResolutions { get; init; } = System.Array.Empty<int>();

        internal int[] SubsampleX { get; init; } = System.Array.Empty<int>();

        internal int[] SubsampleY { get; init; } = System.Array.Empty<int>();
    }

    private static IEnumerable<(int C, int R, int Prec, int L)> PacketSequence(PacketReadContext ctx, Component[] components, CodingStyleParameters[] codingStyles, IReadOnlyList<ProgressionChange> progressionChanges)
    {
        int componentCount = components.Length;
        int maxResolutions = 0;
        for (int c = 0; c < ctx.ComponentResolutions.Length; c++)
        {
            if (ctx.ComponentResolutions[c] > maxResolutions)
            {
                maxResolutions = ctx.ComponentResolutions[c];
            }
        }

        if (progressionChanges.Count == 0)
        {
            foreach ((int C, int R, int Prec, int L) packet in EmitRange(ctx, components, codingStyles, ctx.Progression, ctx.Layers, 0, maxResolutions, 0, componentCount))
            {
                yield return packet;
            }

            yield break;
        }

        // POC present (ITU-T T.800 B.12.2): the stream is the concatenation of each
        // change's packets in its own progression over its sub-range, then any
        // packets not covered by a change, in the default COD order. Each packet is
        // read exactly once.
        HashSet<(int, int, int, int)> emitted = new HashSet<(int, int, int, int)>();
        foreach (ProgressionChange change in progressionChanges)
        {
            int resEnd = change.ResolutionEnd <= 0 || change.ResolutionEnd > maxResolutions ? maxResolutions : change.ResolutionEnd;
            int compEnd = change.ComponentEnd <= 0 || change.ComponentEnd > componentCount ? componentCount : change.ComponentEnd;
            int layerEnd = change.LayerEnd <= 0 || change.LayerEnd > ctx.Layers ? ctx.Layers : change.LayerEnd;
            foreach ((int C, int R, int Prec, int L) packet in EmitRange(ctx, components, codingStyles, change.Progression, layerEnd, change.ResolutionStart, resEnd, change.ComponentStart, compEnd))
            {
                if (emitted.Add(packet))
                {
                    yield return packet;
                }
            }
        }

        foreach ((int C, int R, int Prec, int L) packet in EmitRange(ctx, components, codingStyles, ctx.Progression, ctx.Layers, 0, maxResolutions, 0, componentCount))
        {
            if (emitted.Add(packet))
            {
                yield return packet;
            }
        }
    }

    // Emits every packet of one progression sub-range in the order the progression
    // dictates (ITU-T T.800 B.12.1). The layer-/resolution-led orders (LRCP, RLCP)
    // walk precincts in raster order; the position orders (RPCL, PCRL, CPRL) step
    // over the tile's reference-grid positions and emit a packet wherever a
    // position is a precinct corner for the current component and resolution.
    private static IEnumerable<(int C, int R, int Prec, int L)> EmitRange(PacketReadContext ctx, Component[] components, CodingStyleParameters[] codingStyles, ProgressionOrder progression, int layerEnd, int resStart, int resEnd, int compStart, int compEnd)
    {
        switch (progression)
        {
            case ProgressionOrder.Rlcp:
                for (int r = resStart; r < resEnd; r++)
                {
                    for (int l = 0; l < layerEnd; l++)
                    {
                        for (int c = compStart; c < compEnd; c++)
                        {
                            if (r < ctx.ComponentResolutions[c])
                            {
                                for (int p = 0; p < components[c].Resolutions[r].Precincts.Length; p++)
                                {
                                    yield return (c, r, p, l);
                                }
                            }
                        }
                    }
                }

                break;

            case ProgressionOrder.Rpcl:
                for (int r = resStart; r < resEnd; r++)
                {
                    for (int y = ctx.TileY0; y < ctx.TileY1; y++)
                    {
                        for (int x = ctx.TileX0; x < ctx.TileX1; x++)
                        {
                            for (int c = compStart; c < compEnd; c++)
                            {
                                int prec = PrecinctAtPosition(ctx, components, codingStyles, c, r, x, y);
                                if (prec >= 0)
                                {
                                    for (int l = 0; l < layerEnd; l++)
                                    {
                                        yield return (c, r, prec, l);
                                    }
                                }
                            }
                        }
                    }
                }

                break;

            case ProgressionOrder.Pcrl:
                for (int y = ctx.TileY0; y < ctx.TileY1; y++)
                {
                    for (int x = ctx.TileX0; x < ctx.TileX1; x++)
                    {
                        for (int c = compStart; c < compEnd; c++)
                        {
                            for (int r = resStart; r < resEnd && r < ctx.ComponentResolutions[c]; r++)
                            {
                                int prec = PrecinctAtPosition(ctx, components, codingStyles, c, r, x, y);
                                if (prec >= 0)
                                {
                                    for (int l = 0; l < layerEnd; l++)
                                    {
                                        yield return (c, r, prec, l);
                                    }
                                }
                            }
                        }
                    }
                }

                break;

            case ProgressionOrder.Cprl:
                for (int c = compStart; c < compEnd; c++)
                {
                    for (int y = ctx.TileY0; y < ctx.TileY1; y++)
                    {
                        for (int x = ctx.TileX0; x < ctx.TileX1; x++)
                        {
                            for (int r = resStart; r < resEnd && r < ctx.ComponentResolutions[c]; r++)
                            {
                                int prec = PrecinctAtPosition(ctx, components, codingStyles, c, r, x, y);
                                if (prec >= 0)
                                {
                                    for (int l = 0; l < layerEnd; l++)
                                    {
                                        yield return (c, r, prec, l);
                                    }
                                }
                            }
                        }
                    }
                }

                break;

            default: // LRCP
                for (int l = 0; l < layerEnd; l++)
                {
                    for (int r = resStart; r < resEnd; r++)
                    {
                        for (int c = compStart; c < compEnd; c++)
                        {
                            if (r < ctx.ComponentResolutions[c])
                            {
                                for (int p = 0; p < components[c].Resolutions[r].Precincts.Length; p++)
                                {
                                    yield return (c, r, p, l);
                                }
                            }
                        }
                    }
                }

                break;
        }
    }

    // Returns the precinct index for component c, resolution r whose top-left
    // reference-grid corner is exactly (x, y), or -1 if (x, y) is not a precinct
    // corner for that component/resolution (ITU-T T.800 B.12.1).
    private static int PrecinctAtPosition(PacketReadContext ctx, Component[] components, CodingStyleParameters[] codingStyles, int c, int r, int x, int y)
    {
        if (r >= ctx.ComponentResolutions[c])
        {
            return -1;
        }

        int numLevels = ctx.ComponentResolutions[c] - 1;
        int levelsBelow = numLevels - r;
        int dx = ctx.SubsampleX[c];
        int dy = ctx.SubsampleY[c];
        (int ppx, int ppy) = PrecinctExponents(codingStyles[c], r);

        long resX0 = CeilDiv(ctx.TileX0, (long)dx << levelsBelow);
        long resY0 = CeilDiv(ctx.TileY0, (long)dy << levelsBelow);
        long sampleX = CeilDiv(x, (long)dx << levelsBelow);
        long sampleY = CeilDiv(y, (long)dy << levelsBelow);

        long xStep = (long)dx << (ppx + levelsBelow);
        long yStep = (long)dy << (ppy + levelsBelow);
        bool xCorner = (x % xStep == 0) || (x == ctx.TileX0 && ((resX0 << levelsBelow) % (1L << (ppx + levelsBelow))) != 0);
        bool yCorner = (y % yStep == 0) || (y == ctx.TileY0 && ((resY0 << levelsBelow) % (1L << (ppy + levelsBelow))) != 0);
        if (!xCorner || !yCorner)
        {
            return -1;
        }

        Resolution resolution = components[c].Resolutions[r];
        int precinctColumn = (int)((sampleX >> ppx) - (resX0 >> ppx));
        int precinctRow = (int)((sampleY >> ppy) - (resY0 >> ppy));
        if (precinctColumn < 0 || precinctRow < 0 || precinctColumn >= resolution.PrecinctsX || precinctRow >= resolution.PrecinctsY)
        {
            return -1;
        }

        return (precinctRow * resolution.PrecinctsX) + precinctColumn;
    }

    private static int ReadOnePacket(byte[] tileData, int cursor, Precinct precinct, int layer, CodingStyleParameters cod, PacketBitReader? packedHeaderReader)
    {
        // SOP marker (Scod bit 1): 0xFF91 Lsop Nsop — six bytes before the body,
        // and it stays in the bit-stream even when packet headers are packed away.
        if ((cod.StyleFlags & 0x02) != 0 && cursor + 1 < tileData.Length && tileData[cursor] == 0xFF && tileData[cursor + 1] == 0x91)
        {
            cursor += 6;
        }

        int bodyStart;
        if (packedHeaderReader != null)
        {
            // Packed packet headers (PPT/PPM): the header is in the separate packed
            // stream; the body is at the current position in the tile data. An EPH
            // marker (when enabled) terminates each header inside the packed stream,
            // so it is consumed there, not from the body.
            PacketHeaderDecoder.ReadPacketHeader(precinct.Header, layer, packedHeaderReader, cod.CodeBlockStyle);
            if ((cod.StyleFlags & 0x04) != 0)
            {
                packedHeaderReader.TrySkipEph();
            }

            bodyStart = cursor;
        }
        else
        {
            PacketBitReader reader = new PacketBitReader(tileData, cursor, tileData.Length - cursor);
            PacketHeaderDecoder.ReadPacketHeader(precinct.Header, layer, reader, cod.CodeBlockStyle);
            bodyStart = reader.Position;

            // EPH marker (Scod bit 2): 0xFF92 after an in-line packet header.
            if ((cod.StyleFlags & 0x04) != 0 && bodyStart + 1 < tileData.Length && tileData[bodyStart] == 0xFF && tileData[bodyStart + 1] == 0x92)
            {
                bodyStart += 2;
            }
        }

        int bodyCursor = bodyStart;
        foreach (PrecinctBand precinctBand in precinct.Bands)
        {
            Subband band = precinctBand.Subband;

            // Walk the precinct's code-block sub-grid in the same row-major order
            // the packet-header decoder used, mapping each to its cell in the
            // subband's full code-block grid.
            for (int ly = 0; ly < precinctBand.Rows; ly++)
            {
                for (int lx = 0; lx < precinctBand.Columns; lx++)
                {
                    Tier2CodeBlock state = precinctBand.Tier2.CodeBlocks[(ly * precinctBand.Columns) + lx];
                    int fullX = precinctBand.CodeBlockX0 + lx;
                    int fullY = precinctBand.CodeBlockY0 + ly;
                    CodeBlock block = band.Blocks[(fullY * band.CbCols) + fullX];
                    for (int k = block.AssignedCount; k < state.Contributions.Count; k++)
                    {
                        Tier2Segment piece = state.Contributions[k];

                        // Fail-safe bounds guard: a desynchronised or corrupt packet
                        // header can report a spurious, huge contribution length. Reject
                        // it with a clean decoder exception (the caller skips the image
                        // with a warning) rather than letting an Array.Copy overrun
                        // throw an opaque ArgumentException.
                        if (piece.DataLength < 0 || (long)bodyCursor + piece.DataLength > tileData.Length)
                        {
                            throw new Jpeg2000Exception("JPEG 2000 packet body runs past the tile data (corrupt or unsupported codestream).");
                        }

                        block.Pieces.Add((bodyCursor, piece.DataLength, piece.NewPasses));
                        bodyCursor += piece.DataLength;
                    }

                    block.AssignedCount = state.Contributions.Count;
                    block.ZeroBitPlanes = state.ZeroBitPlanes;
                }
            }
        }

        return bodyCursor;
    }

    private static void ReconstructReversibleComponent(Component component, int codeBlockStyle, int roiShift, int stop, byte[] tileData)
    {
        int[] pyramid = component.Samples;

        // Decode only the resolutions kept by a reduced-resolution decode
        // (0..stop); higher resolutions sit outside the kept rectangle and are
        // never read by the truncated inverse transform.
        for (int r = 0; r <= stop && r < component.Resolutions.Length; r++)
        {
            foreach (Subband band in component.Resolutions[r].Bands)
            {
                DecodeSubband(pyramid, component.Width, band, tileData, codeBlockStyle, roiShift);
            }
        }

        InverseWaveletTransform.ReversibleMultiLevel(pyramid, component.OriginX, component.OriginY, component.Width, component.Height, component.Levels, stop);
    }

    private static void ReconstructIrreversibleComponent(Component component, int codeBlockStyle, int roiShift, int stop, byte[] tileData)
    {
        double[] pyramid = new double[component.Width * component.Height];
        component.SamplesD = pyramid;
        for (int r = 0; r <= stop && r < component.Resolutions.Length; r++)
        {
            foreach (Subband band in component.Resolutions[r].Bands)
            {
                DecodeSubbandIrreversible(pyramid, component.Width, band, tileData, codeBlockStyle, roiShift);
            }
        }

        InverseWaveletTransform.IrreversibleMultiLevel(pyramid, component.OriginX, component.OriginY, component.Width, component.Height, component.Levels, stop);
    }

    private static void DecodeSubbandIrreversible(double[] pyramid, int fullWidth, Subband band, byte[] tileData, int codeBlockStyle, int roiShift)
    {
        bool terminated = (codeBlockStyle & 0x04) != 0 || (codeBlockStyle & 0x01) != 0;
        for (int cy = 0; cy < band.CbRows; cy++)
        {
            for (int cx = 0; cx < band.CbCols; cx++)
            {
                CodeBlock block = band.Blocks[(cy * band.CbCols) + cx];
                if (block.Pieces.Count == 0)
                {
                    continue;
                }

                int numBitPlanes = Math.Max(0, band.MaxBitPlanes - block.ZeroBitPlanes);
                (List<byte[]> segments, List<int> passes) = BuildSegments(block, tileData, terminated);
                int[] coeffs = Tier1Decoder.DecodeSegments(segments, passes, block.Width, block.Height, numBitPlanes, band.Orientation, codeBlockStyle);
                ApplyRoiDownshift(coeffs, roiShift);
                double[] dequantized = new double[coeffs.Length];
                for (int i = 0; i < coeffs.Length; i++)
                {
                    dequantized[i] = ScalarQuantization.Dequantize(coeffs[i], band.StepSize, 0.5);
                }

                int destX = band.OffsetX + block.BandX0;
                int destY = band.OffsetY + block.BandY0;
                SubbandAssembler.WriteBlock(pyramid, fullWidth, dequantized, block.Width, block.Height, destX, destY);
            }
        }
    }

    private static (List<byte[]> Segments, List<int> Passes) BuildSegments(CodeBlock block, byte[] tileData, bool terminated)
    {
        List<byte[]> segments = new List<byte[]>();
        List<int> passes = new List<int>();
        if (terminated)
        {
            foreach ((int offset, int length, int pieces) in block.Pieces)
            {
                segments.Add(Slice(tileData, offset, length));
                passes.Add(pieces);
            }

            return (segments, passes);
        }

        int total = 0;
        int totalPasses = 0;
        foreach ((int _, int length, int pieces) in block.Pieces)
        {
            total += length;
            totalPasses += pieces;
        }

        byte[] merged = new byte[total];
        int pos = 0;
        foreach ((int offset, int length, int _) in block.Pieces)
        {
            Array.Copy(tileData, offset, merged, pos, length);
            pos += length;
        }

        segments.Add(merged);
        passes.Add(totalPasses);
        return (segments, passes);
    }

    private static byte[] Slice(byte[] source, int offset, int length)
    {
        byte[] result = new byte[length];
        Array.Copy(source, offset, result, 0, length);
        return result;
    }

    private static void DecodeSubband(int[] pyramid, int fullWidth, Subband band, byte[] tileData, int codeBlockStyle, int roiShift)
    {
        bool terminated = (codeBlockStyle & 0x04) != 0 || (codeBlockStyle & 0x01) != 0;
        for (int cy = 0; cy < band.CbRows; cy++)
        {
            for (int cx = 0; cx < band.CbCols; cx++)
            {
                CodeBlock block = band.Blocks[(cy * band.CbCols) + cx];
                if (block.Pieces.Count == 0)
                {
                    continue;
                }

                int numBitPlanes = Math.Max(0, band.MaxBitPlanes - block.ZeroBitPlanes);
                (List<byte[]> segments, List<int> passes) = BuildSegments(block, tileData, terminated);
                int[] coeffs = Tier1Decoder.DecodeSegments(segments, passes, block.Width, block.Height, numBitPlanes, band.Orientation, codeBlockStyle);
                ApplyRoiDownshift(coeffs, roiShift);
                int destX = band.OffsetX + block.BandX0;
                int destY = band.OffsetY + block.BandY0;
                SubbandAssembler.WriteBlock(pyramid, fullWidth, coeffs, block.Width, block.Height, destX, destY);
            }
        }
    }

    private static void ApplyRoiDownshift(int[] coeffs, int roiShift)
    {
        if (roiShift <= 0)
        {
            return;
        }

        // Max-shift ROI (ITU-T T.800 Annex H): the encoder scaled region-of-interest
        // coefficients up by roiShift planes so they sit strictly above the
        // background. A decoded coefficient whose magnitude reaches 2^roiShift is in
        // the ROI and is scaled back down; background coefficients are left alone.
        int threshold = 1 << roiShift;
        for (int i = 0; i < coeffs.Length; i++)
        {
            int value = coeffs[i];
            int magnitude = value < 0 ? -value : value;
            if (magnitude >= threshold)
            {
                magnitude >>= roiShift;
                coeffs[i] = value < 0 ? -magnitude : magnitude;
            }
        }
    }

    private static int[] LevelShiftComponent(Component component, ComponentSize info, int regionWidth, int regionHeight)
    {
        int stride = component.Width;
        int[] samples = component.Samples;
        int[] output = new int[regionWidth * regionHeight];
        for (int y = 0; y < regionHeight; y++)
        {
            int source = y * stride;
            int destination = y * regionWidth;
            for (int x = 0; x < regionWidth; x++)
            {
                output[destination + x] = info.Signed ? LevelShift.ClampSigned(samples[source + x], info.BitDepth) : LevelShift.InverseUnsigned(samples[source + x], info.BitDepth);
            }
        }

        return output;
    }

    private static (int Mb, double StepSize) SubbandQuant(QuantizationParameters qcd, int subbandIndex, int numLevels, int resolution, SubbandOrientation orientation, int bitDepth, int guard)
    {
        int gain = orientation == SubbandOrientation.HH ? 2 : orientation == SubbandOrientation.LL ? 0 : 1;
        if (qcd.Style == QuantizationStyle.None)
        {
            int exponentNone = subbandIndex < qcd.StepSizes.Count ? qcd.StepSizes[subbandIndex] >> 3 : 0;
            return ((guard + exponentNone) - 1, 1.0);
        }

        int exponent;
        int mantissa;
        if (qcd.Style == QuantizationStyle.ScalarDerived)
        {
            int word = qcd.StepSizes.Count > 0 ? qcd.StepSizes[0] : 0;
            mantissa = word & 0x7FF;
            int nb = resolution == 0 ? numLevels : (numLevels - resolution) + 1;
            exponent = ((word >> 11) - numLevels) + nb;
        }
        else
        {
            int word = subbandIndex < qcd.StepSizes.Count ? qcd.StepSizes[subbandIndex] : 0;
            exponent = word >> 11;
            mantissa = word & 0x7FF;
        }

        double step = ScalarQuantization.StepSize(exponent, mantissa, bitDepth + gain);
        return ((guard + exponent) - 1, step);
    }

    private static int[] LevelShiftComponentDouble(Component component, ComponentSize info, int regionWidth, int regionHeight)
    {
        int stride = component.Width;
        double[] samples = component.SamplesD!;
        int[] output = new int[regionWidth * regionHeight];
        for (int y = 0; y < regionHeight; y++)
        {
            int source = y * stride;
            int destination = y * regionWidth;
            for (int x = 0; x < regionWidth; x++)
            {
                int rounded = (int)Math.Round(samples[source + x], MidpointRounding.AwayFromZero);
                output[destination + x] = info.Signed ? LevelShift.ClampSigned(rounded, info.BitDepth) : LevelShift.InverseUnsigned(rounded, info.BitDepth);
            }
        }

        return output;
    }

    private static (int X, int Y) PrecinctExponents(CodingStyleParameters cod, int resolution)
    {
        if (!cod.HasCustomPrecincts || resolution >= cod.PrecinctSizes.Count)
        {
            return (15, 15);
        }

        int packed = cod.PrecinctSizes[resolution];
        return (packed & 0x0F, (packed >> 4) & 0x0F);
    }

    private static IReadOnlyList<ProgressionChange> TilePoc(Jpeg2000Codestream cs, int tileIndex)
    {
        foreach (TilePart part in cs.TileParts)
        {
            if (part.TileIndex == tileIndex && part.ProgressionChanges.Count > 0)
            {
                return part.ProgressionChanges;
            }
        }

        return cs.ProgressionChanges;
    }

    private static CodingStyleParameters TileCoding(Jpeg2000Codestream cs, int tileIndex)
    {
        foreach (TilePart part in cs.TileParts)
        {
            if (part.TileIndex == tileIndex && part.CodingStyle != null)
            {
                return part.CodingStyle;
            }
        }

        return cs.DefaultCodingStyle;
    }

    private static CodingStyleParameters EffectiveCoding(Jpeg2000Codestream cs, CodingStyleParameters baseCod, int component)
    {
        CodingStyleParameters? coc = component < cs.ComponentCodingStyles.Count ? cs.ComponentCodingStyles[component] : null;
        if (coc is null)
        {
            return baseCod;
        }

        // COC overrides only the per-component SPcoc fields. The progression,
        // quality-layer count and multiple-component transform stay global, from
        // the COD. SOP/EPH (Scod bits 1–2) are global too; only the custom-precinct
        // bit (Scoc bit 0) is per-component, so the style flags merge the two.
        return new CodingStyleParameters
        {
            Progression = baseCod.Progression,
            Layers = baseCod.Layers,
            MultipleComponentTransform = baseCod.MultipleComponentTransform,
            StyleFlags = (coc.StyleFlags & 0x01) | (baseCod.StyleFlags & 0x06),
            DecompositionLevels = coc.DecompositionLevels,
            CodeBlockWidthExp = coc.CodeBlockWidthExp,
            CodeBlockHeightExp = coc.CodeBlockHeightExp,
            CodeBlockStyle = coc.CodeBlockStyle,
            Transform = coc.Transform,
            PrecinctSizes = coc.PrecinctSizes,
        };
    }

    private static QuantizationParameters EffectiveQuant(Jpeg2000Codestream cs, QuantizationParameters baseQcd, int component)
    {
        QuantizationParameters? qcc = component < cs.ComponentQuantizations.Count ? cs.ComponentQuantizations[component] : null;
        return qcc ?? baseQcd;
    }

    private static int EffectiveRoiShift(Jpeg2000Codestream cs, int tileIndex, int component)
    {
        foreach (TilePart part in cs.TileParts)
        {
            if (part.TileIndex == tileIndex && component < part.ComponentRoiShifts.Count && part.ComponentRoiShifts[component] > 0)
            {
                return part.ComponentRoiShifts[component];
            }
        }

        return component < cs.ComponentRoiShifts.Count ? cs.ComponentRoiShifts[component] : 0;
    }

    private static QuantizationParameters TileQuant(Jpeg2000Codestream cs, int tileIndex)
    {
        foreach (TilePart part in cs.TileParts)
        {
            if (part.TileIndex == tileIndex && part.Quantization != null)
            {
                return part.Quantization;
            }
        }

        return cs.DefaultQuantization;
    }

    private static byte[] GatherTileData(byte[] codestream, Jpeg2000Codestream cs, int tileIndex)
    {
        int total = 0;
        foreach (TilePart part in cs.TileParts)
        {
            if (part.TileIndex == tileIndex)
            {
                total += part.DataLength;
            }
        }

        byte[] buffer = new byte[total];
        int pos = 0;

        // Tile-parts appear in codestream order, which for a given tile is their
        // ascending tile-part index, so concatenating in that order rebuilds the
        // tile's bitstream.
        foreach (TilePart part in cs.TileParts)
        {
            if (part.TileIndex == tileIndex)
            {
                Array.Copy(codestream, part.DataOffset, buffer, pos, part.DataLength);
                pos += part.DataLength;
            }
        }

        return buffer;
    }

    private static byte[] GatherPackedHeaders(Jpeg2000Codestream cs, int tileIndex)
    {
        int total = 0;
        foreach (TilePart part in cs.TileParts)
        {
            if (part.TileIndex == tileIndex)
            {
                total += part.PackedPacketHeaders.Count;
            }
        }

        if (total == 0)
        {
            return System.Array.Empty<byte>();
        }

        // Concatenate the PPT bytes across the tile's tile-parts, in codestream
        // (ascending tile-part / Zppt) order, into one packet-header bit-stream.
        byte[] buffer = new byte[total];
        int pos = 0;
        foreach (TilePart part in cs.TileParts)
        {
            if (part.TileIndex == tileIndex)
            {
                foreach (byte value in part.PackedPacketHeaders)
                {
                    buffer[pos] = value;
                    pos++;
                }
            }
        }

        return buffer;
    }

    private static int CeilDiv(int value, int divisor) => (value + divisor - 1) / divisor;

    private static long CeilDiv(long value, long divisor) => (value + divisor - 1) / divisor;

    private sealed class Component
    {
        internal Component(int width, int height, int numLevels, int originX, int originY)
        {
            Width = width;
            Height = height;
            Levels = numLevels;
            OriginX = originX;
            OriginY = originY;
            Samples = new int[width * height];
            Resolutions = new Resolution[numLevels + 1];
        }

        internal int Width { get; }

        internal int Height { get; }

        internal int Levels { get; }

        /// <summary>The tile-component x-origin on the reference grid (its parity drives the wavelet phase).</summary>
        internal int OriginX { get; }

        /// <summary>The tile-component y-origin on the reference grid.</summary>
        internal int OriginY { get; }

        internal int[] Samples { get; }

        internal double[]? SamplesD { get; set; }

        internal Resolution[] Resolutions { get; }
    }

    private sealed class Resolution
    {
        internal Resolution(Subband[] bands, Precinct[] precincts, int precinctsX, int precinctsY)
        {
            Bands = bands;
            Precincts = precincts;
            PrecinctsX = precinctsX;
            PrecinctsY = precinctsY;
        }

        internal Subband[] Bands { get; }

        /// <summary>The resolution's precincts, in raster order (a packet is read per precinct per progression position).</summary>
        internal Precinct[] Precincts { get; }

        /// <summary>The number of precinct columns (raster index = row * PrecinctsX + column).</summary>
        internal int PrecinctsX { get; }

        /// <summary>The number of precinct rows.</summary>
        internal int PrecinctsY { get; }
    }

    private sealed class Precinct
    {
        internal Precinct(PrecinctBand[] bands)
        {
            Bands = bands;
            List<Tier2Subband> headerBands = new List<Tier2Subband>();
            foreach (PrecinctBand band in bands)
            {
                headerBands.Add(band.Tier2);
            }

            Header = new Tier2Precinct(headerBands);
        }

        internal PrecinctBand[] Bands { get; }

        /// <summary>The Tier-2 view (ordered subbands) that the packet-header decoder walks.</summary>
        internal Tier2Precinct Header { get; }
    }

    private sealed class PrecinctBand
    {
        internal PrecinctBand(Subband subband, int codeBlockX0, int codeBlockY0, int columns, int rows)
        {
            Subband = subband;
            CodeBlockX0 = codeBlockX0;
            CodeBlockY0 = codeBlockY0;
            Columns = columns;
            Rows = rows;
            Tier2 = new Tier2Subband(columns, rows, Math.Max(subband.MaxBitPlanes, 1));
        }

        internal Subband Subband { get; }

        /// <summary>Column offset of this precinct's code-block sub-grid within the subband's full grid.</summary>
        internal int CodeBlockX0 { get; }

        /// <summary>Row offset of this precinct's code-block sub-grid within the subband's full grid.</summary>
        internal int CodeBlockY0 { get; }

        internal int Columns { get; }

        internal int Rows { get; }

        internal Tier2Subband Tier2 { get; }
    }

    private sealed class Subband
    {
        internal Subband(SubbandOrientation orientation, int bandWidth, int bandHeight, int offsetX, int offsetY, int cbExpX, int cbExpY, int cbCols, int cbRows, int maxBitPlanes, double stepSize, int cbAnchorX, int cbAnchorY, int precinctExpX, int precinctExpY, int precinctOriginX, int precinctOriginY)
        {
            Orientation = orientation;
            BandWidth = bandWidth;
            BandHeight = bandHeight;
            OffsetX = offsetX;
            OffsetY = offsetY;
            CbExpX = cbExpX;
            CbExpY = cbExpY;
            CbCols = cbCols;
            CbRows = cbRows;
            MaxBitPlanes = maxBitPlanes;
            StepSize = stepSize;
            CbAnchorX = cbAnchorX;
            CbAnchorY = cbAnchorY;
            BandPrecinctExpX = precinctExpX;
            BandPrecinctExpY = precinctExpY;
            PrecinctOriginX = precinctOriginX;
            PrecinctOriginY = precinctOriginY;
            Blocks = new CodeBlock[cbCols * cbRows];
        }

        /// <summary>The reference-grid code-block column of this band's first block (floor(band-origin / code-block-size)).</summary>
        internal int CbAnchorX { get; }

        /// <summary>The reference-grid code-block row of this band's first block.</summary>
        internal int CbAnchorY { get; }

        /// <summary>The precinct-size exponent in this band's own coordinates (the resolution exponent, less one for the detail bands).</summary>
        internal int BandPrecinctExpX { get; }

        /// <summary>The precinct-size exponent along y in band coordinates.</summary>
        internal int BandPrecinctExpY { get; }

        /// <summary>The reference-grid precinct column of this band's origin (floor(band-origin / precinct-size)).</summary>
        internal int PrecinctOriginX { get; }

        /// <summary>The reference-grid precinct row of this band's origin.</summary>
        internal int PrecinctOriginY { get; }

        internal SubbandOrientation Orientation { get; }

        internal int BandWidth { get; }

        internal int BandHeight { get; }

        internal int OffsetX { get; }

        internal int OffsetY { get; }

        internal int CbExpX { get; }

        internal int CbExpY { get; }

        internal int CbCols { get; }

        internal int CbRows { get; }

        internal int MaxBitPlanes { get; }

        internal double StepSize { get; }

        internal CodeBlock[] Blocks { get; }
    }

    private sealed class CodeBlock
    {
        internal CodeBlock(int width, int height, int bandX0, int bandY0)
        {
            Width = width;
            Height = height;
            BandX0 = bandX0;
            BandY0 = bandY0;
        }

        internal int Width { get; }

        internal int Height { get; }

        /// <summary>The code-block's left offset within its subband (canvas-anchored; the first block may start at 0 even when the anchor grid cell begins earlier).</summary>
        internal int BandX0 { get; }

        /// <summary>The code-block's top offset within its subband.</summary>
        internal int BandY0 { get; }

        internal int AssignedCount { get; set; }

        /// <summary>The code-block's zero-bit-plane count, carried from its precinct's Tier-2 state once the first inclusion is read.</summary>
        internal int ZeroBitPlanes { get; set; }

        internal List<(int Offset, int Length, int Passes)> Pieces { get; } = new List<(int, int, int)>();
    }
}
