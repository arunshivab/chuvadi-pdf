// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.800 §A — codestream syntax
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 1
// Parses the main header (SIZ/COD/QCD + others) and the tile-part index of a
// JPEG 2000 codestream, enforcing Jpeg2000Limits on untrusted input. No pixel
// decode — that is a later checkpoint.

using System.Collections.Generic;

namespace Chuvadi.Pdf.Codecs.Jpeg2000;

/// <summary>
/// Parses a JPEG 2000 Part 1 codestream (or a JP2 file wrapping one) into a
/// <see cref="Jpeg2000Codestream"/>: the SIZ/COD/QCD main header and the
/// tile-part index. Every structural bound is checked against a
/// <see cref="Jpeg2000Limits"/> before allocation, so a hostile header cannot
/// force a large allocation.
/// </summary>
public static class Jpeg2000CodestreamParser
{
    /// <summary>
    /// Parses <paramref name="data"/> — a raw code-stream or a JP2 file — using
    /// <paramref name="limits"/> (or <see cref="Jpeg2000Limits.Default"/> when
    /// null). Throws <see cref="Jpeg2000Exception"/> on malformed input, an
    /// unsupported construct, or a limit breach.
    /// </summary>
    /// <param name="data">The stream bytes (raw code-stream or JP2 file).</param>
    /// <param name="limits">The bounds to enforce; null uses the defaults.</param>
    public static Jpeg2000Codestream Parse(byte[] data, Jpeg2000Limits? limits = null)
    {
        System.ArgumentNullException.ThrowIfNull(data);
        Jpeg2000Limits bounds = limits ?? Jpeg2000Limits.Default;

        bool fromJp2 = Jp2Container.IsJp2(data);
        byte[] codestream = fromJp2 ? Jp2Container.ExtractCodestream(data) : data;

        BigEndianReader reader = new BigEndianReader(codestream);
        if (reader.ReadUInt16() != MarkerCode.Soc)
        {
            throw new Jpeg2000Exception("Not a JPEG 2000 codestream: missing SOC marker.");
        }

        SizParameters? siz = null;
        CodingStyleParameters? cod = null;
        QuantizationParameters? qcd = null;
        CodingStyleParameters?[]? componentCod = null;
        QuantizationParameters?[]? componentQcd = null;
        List<ProgressionChange>? mainPoc = null;
        int[]? mainRoi = null;
        List<(int Zppm, byte[] Data)>? ppmSegments = null;

        // Main header: marker segments until the first SOT (or EOC).
        while (true)
        {
            if (reader.Remaining < 2)
            {
                throw new Jpeg2000Exception("Truncated JPEG 2000 main header (no SOT/EOC).");
            }

            int marker = reader.ReadUInt16();
            if (marker == MarkerCode.Sot || marker == MarkerCode.Eoc)
            {
                reader.Position -= 2;
                break;
            }

            // Markers 0xFF30–0xFF3F are reserved and carry no marker segment (no
            // length field), like the delimiting markers; skip them in place.
            if (marker >= 0xFF30 && marker <= 0xFF3F)
            {
                continue;
            }

            if ((marker & 0xFF00) != 0xFF00 || MarkerCode.IsDelimiting(marker))
            {
                throw new Jpeg2000Exception($"Unexpected marker 0x{marker:X4} in the JPEG 2000 main header.");
            }

            int segmentLength = reader.ReadUInt16();
            if (segmentLength < 2)
            {
                throw new Jpeg2000Exception($"Invalid marker-segment length for 0x{marker:X4}.");
            }

            int segmentEnd = (reader.Position - 2) + segmentLength;
            if (segmentEnd > reader.Length)
            {
                throw new Jpeg2000Exception($"Marker segment 0x{marker:X4} runs past the codestream.");
            }

            switch (marker)
            {
                case MarkerCode.Siz:
                    siz = ParseSiz(reader, bounds);
                    break;
                case MarkerCode.Cod:
                    cod = ParseCod(reader, bounds);
                    break;
                case MarkerCode.Qcd:
                    qcd = ParseQcd(reader, segmentEnd);
                    break;
                case MarkerCode.Coc:
                    {
                        if (siz is null)
                        {
                            throw new Jpeg2000Exception("COC marker before SIZ in the JPEG 2000 main header.");
                        }

                        int componentCount = siz.Components.Count;
                        componentCod ??= new CodingStyleParameters?[componentCount];
                        (int cocComponent, CodingStyleParameters coc) = ParseCoc(reader, bounds, componentCount);
                        componentCod[cocComponent] = coc;
                    }

                    break;
                case MarkerCode.Qcc:
                    {
                        if (siz is null)
                        {
                            throw new Jpeg2000Exception("QCC marker before SIZ in the JPEG 2000 main header.");
                        }

                        int componentCount = siz.Components.Count;
                        componentQcd ??= new QuantizationParameters?[componentCount];
                        (int qccComponent, QuantizationParameters qcc) = ParseQcc(reader, segmentEnd, componentCount);
                        componentQcd[qccComponent] = qcc;
                    }

                    break;
                case MarkerCode.Poc:
                    {
                        if (siz is null)
                        {
                            throw new Jpeg2000Exception("POC marker before SIZ in the JPEG 2000 main header.");
                        }

                        mainPoc ??= new List<ProgressionChange>();
                        ParsePoc(reader, segmentEnd, siz.Components.Count, mainPoc);
                    }

                    break;
                case MarkerCode.Rgn:
                    {
                        if (siz is null)
                        {
                            throw new Jpeg2000Exception("RGN marker before SIZ in the JPEG 2000 main header.");
                        }

                        mainRoi ??= new int[siz.Components.Count];
                        (int rgnComponent, int rgnShift) = ParseRgn(reader, siz.Components.Count);
                        mainRoi[rgnComponent] = rgnShift;
                    }

                    break;
                case MarkerCode.Ppm:
                    {
                        // Packed packet headers for every tile-part, carried in the
                        // main header (ITU-T T.800 §A.7.4). Collect each segment's
                        // payload after its Zppm index; segments are concatenated in
                        // Zppm order after the header is fully read.
                        ppmSegments ??= new List<(int, byte[])>();
                        int zppm = reader.ReadByte();
                        int ppmDataLength = segmentEnd - reader.Position;
                        byte[] ppmData = new byte[ppmDataLength];
                        for (int k = 0; k < ppmDataLength; k++)
                        {
                            ppmData[k] = (byte)reader.ReadByte();
                        }

                        ppmSegments.Add((zppm, ppmData));
                    }

                    break;
                default:
                    break;
            }

            // Skip to the end of the segment regardless of what we parsed, so an
            // over-long or partially-read segment can't desynchronise the stream.
            reader.Position = segmentEnd;
        }

        if (siz is null || cod is null || qcd is null)
        {
            throw new Jpeg2000Exception("JPEG 2000 main header is missing SIZ, COD or QCD.");
        }

        List<byte[]>? ppmChunks = BuildPpmChunks(ppmSegments);
        List<TilePart> tileParts = ScanTileParts(reader, bounds, siz.Components.Count, ppmChunks);

        return new Jpeg2000Codestream
        {
            Size = siz,
            DefaultCodingStyle = cod,
            DefaultQuantization = qcd,
            ComponentCodingStyles = componentCod ?? new CodingStyleParameters?[siz.Components.Count],
            ComponentQuantizations = componentQcd ?? new QuantizationParameters?[siz.Components.Count],
            ProgressionChanges = (IReadOnlyList<ProgressionChange>?)mainPoc ?? new List<ProgressionChange>(),
            ComponentRoiShifts = (IReadOnlyList<int>?)mainRoi ?? new List<int>(),
            TileParts = tileParts,
            FromJp2 = fromJp2,
        };
    }

    private static SizParameters ParseSiz(BigEndianReader reader, Jpeg2000Limits bounds)
    {
        int capabilities = reader.ReadUInt16();
        long xsiz = reader.ReadUInt32();
        long ysiz = reader.ReadUInt32();
        long xosiz = reader.ReadUInt32();
        long yosiz = reader.ReadUInt32();
        long xtsiz = reader.ReadUInt32();
        long ytsiz = reader.ReadUInt32();
        long xtosiz = reader.ReadUInt32();
        long ytosiz = reader.ReadUInt32();
        int csiz = reader.ReadUInt16();

        if (xsiz <= xosiz || ysiz <= yosiz)
        {
            throw new Jpeg2000Exception("SIZ: image size must be positive.");
        }

        if (xtsiz <= 0 || ytsiz <= 0)
        {
            throw new Jpeg2000Exception("SIZ: tile size must be positive.");
        }

        if (xtosiz > xosiz || ytosiz > yosiz)
        {
            throw new Jpeg2000Exception("SIZ: tile offset must not exceed the image offset.");
        }

        long imageWidth = xsiz - xosiz;
        long imageHeight = ysiz - yosiz;
        if (imageWidth > bounds.MaxDimension || imageHeight > bounds.MaxDimension)
        {
            throw new Jpeg2000Exception($"SIZ: image {imageWidth}x{imageHeight} exceeds the {bounds.MaxDimension}px limit.");
        }

        if (csiz < 1 || csiz > bounds.MaxComponents)
        {
            throw new Jpeg2000Exception($"SIZ: {csiz} components exceeds the limit of {bounds.MaxComponents}.");
        }

        long tileColumns = (xsiz - xtosiz + xtsiz - 1) / xtsiz;
        long tileRows = (ysiz - ytosiz + ytsiz - 1) / ytsiz;
        if (tileColumns * tileRows > bounds.MaxTiles)
        {
            throw new Jpeg2000Exception($"SIZ: {tileColumns * tileRows} tiles exceeds the limit of {bounds.MaxTiles}.");
        }

        if (imageWidth * imageHeight * csiz > bounds.MaxImageSamples)
        {
            throw new Jpeg2000Exception($"SIZ: {imageWidth * imageHeight * csiz} samples exceeds the limit of {bounds.MaxImageSamples}.");
        }

        List<ComponentSize> components = new List<ComponentSize>(csiz);
        for (int c = 0; c < csiz; c++)
        {
            int ssiz = reader.ReadByte();
            int xr = reader.ReadByte();
            int yr = reader.ReadByte();
            int bitDepth = (ssiz & 0x7F) + 1;
            if (bitDepth > bounds.MaxBitDepth)
            {
                throw new Jpeg2000Exception($"SIZ: component bit depth {bitDepth} exceeds the limit of {bounds.MaxBitDepth}.");
            }

            if (xr < 1 || yr < 1)
            {
                throw new Jpeg2000Exception("SIZ: component sub-sampling must be at least 1.");
            }

            components.Add(new ComponentSize
            {
                BitDepth = bitDepth,
                Signed = (ssiz & 0x80) != 0,
                SubsampleX = xr,
                SubsampleY = yr,
            });
        }

        return new SizParameters
        {
            Capabilities = capabilities,
            GridWidth = xsiz,
            GridHeight = ysiz,
            ImageOffsetX = xosiz,
            ImageOffsetY = yosiz,
            TileWidth = xtsiz,
            TileHeight = ytsiz,
            TileOffsetX = xtosiz,
            TileOffsetY = ytosiz,
            Components = components,
        };
    }

    private static CodingStyleParameters ParseCod(BigEndianReader reader, Jpeg2000Limits bounds)
    {
        int scod = reader.ReadByte();
        int progression = reader.ReadByte();
        int layers = reader.ReadUInt16();
        int mct = reader.ReadByte();
        int decompLevels = reader.ReadByte();
        int cbWidthExp = reader.ReadByte();
        int cbHeightExp = reader.ReadByte();
        int cbStyle = reader.ReadByte();
        int transform = reader.ReadByte();

        if (progression > 4)
        {
            throw new Jpeg2000Exception($"COD: unsupported progression order {progression}.");
        }

        if (transform > 1)
        {
            throw new Jpeg2000Exception($"COD: unsupported wavelet transform {transform}.");
        }

        if (decompLevels > bounds.MaxDecompositionLevels)
        {
            throw new Jpeg2000Exception($"COD: {decompLevels} decomposition levels exceeds the limit of {bounds.MaxDecompositionLevels}.");
        }

        if (layers < 1 || layers > bounds.MaxLayers)
        {
            throw new Jpeg2000Exception($"COD: {layers} quality layers is out of range (1..{bounds.MaxLayers}).");
        }

        List<byte> precincts = new List<byte>();
        if ((scod & 0x01) != 0)
        {
            for (int r = 0; r <= decompLevels; r++)
            {
                precincts.Add(reader.ReadByte());
            }
        }

        return new CodingStyleParameters
        {
            StyleFlags = scod,
            Progression = (ProgressionOrder)progression,
            Layers = layers,
            MultipleComponentTransform = mct,
            DecompositionLevels = decompLevels,
            CodeBlockWidthExp = cbWidthExp,
            CodeBlockHeightExp = cbHeightExp,
            CodeBlockStyle = cbStyle,
            Transform = (WaveletTransform)transform,
            PrecinctSizes = precincts,
        };
    }

    private static (int Component, CodingStyleParameters Coc) ParseCoc(BigEndianReader reader, Jpeg2000Limits bounds, int componentCount)
    {
        int component = componentCount < 257 ? reader.ReadByte() : reader.ReadUInt16();
        if (component >= componentCount)
        {
            throw new Jpeg2000Exception($"COC: component index {component} is out of range (0..{componentCount - 1}).");
        }

        int scoc = reader.ReadByte();
        int decompLevels = reader.ReadByte();
        int cbWidthExp = reader.ReadByte();
        int cbHeightExp = reader.ReadByte();
        int cbStyle = reader.ReadByte();
        int transform = reader.ReadByte();

        if (transform > 1)
        {
            throw new Jpeg2000Exception($"COC: unsupported wavelet transform {transform}.");
        }

        if (decompLevels > bounds.MaxDecompositionLevels)
        {
            throw new Jpeg2000Exception($"COC: {decompLevels} decomposition levels exceeds the limit of {bounds.MaxDecompositionLevels}.");
        }

        List<byte> precincts = new List<byte>();
        if ((scoc & 0x01) != 0)
        {
            for (int r = 0; r <= decompLevels; r++)
            {
                precincts.Add(reader.ReadByte());
            }
        }

        // COC carries only the component's SPcoc fields; the progression, quality
        // layers and multiple-component transform stay global (from the COD) and
        // are merged in by the decoder, so they are left at defaults here.
        CodingStyleParameters coc = new CodingStyleParameters
        {
            StyleFlags = scoc,
            DecompositionLevels = decompLevels,
            CodeBlockWidthExp = cbWidthExp,
            CodeBlockHeightExp = cbHeightExp,
            CodeBlockStyle = cbStyle,
            Transform = (WaveletTransform)transform,
            PrecinctSizes = precincts,
        };

        return (component, coc);
    }

    private static void ParsePoc(BigEndianReader reader, int segmentEnd, int componentCount, List<ProgressionChange> changes)
    {
        bool wideComponent = componentCount >= 257;
        while (reader.Position < segmentEnd)
        {
            int resStart = reader.ReadByte();
            int compStart = wideComponent ? reader.ReadUInt16() : reader.ReadByte();
            int layerEnd = reader.ReadUInt16();
            int resEnd = reader.ReadByte();
            int compEnd = wideComponent ? reader.ReadUInt16() : reader.ReadByte();
            int progression = reader.ReadByte();
            if (progression > 4)
            {
                throw new Jpeg2000Exception($"POC: unsupported progression order {progression}.");
            }

            changes.Add(new ProgressionChange
            {
                ResolutionStart = resStart,
                ComponentStart = compStart,
                LayerEnd = layerEnd,
                ResolutionEnd = resEnd,
                ComponentEnd = compEnd,
                Progression = (ProgressionOrder)progression,
            });
        }
    }

    private static (int Component, int Shift) ParseRgn(BigEndianReader reader, int componentCount)
    {
        int component = componentCount < 257 ? reader.ReadByte() : reader.ReadUInt16();
        if (component >= componentCount)
        {
            throw new Jpeg2000Exception($"RGN: component index {component} is out of range (0..{componentCount - 1}).");
        }

        int srgn = reader.ReadByte();
        int sprgn = reader.ReadByte();
        if (srgn != 0)
        {
            throw new Jpeg2000Exception($"RGN: only the implicit max-shift ROI (Srgn=0) is supported, not style {srgn}.");
        }

        return (component, sprgn);
    }

    private static QuantizationParameters ParseQcd(BigEndianReader reader, int segmentEnd)
    {
        return ReadQuantization(reader, segmentEnd);
    }

    private static (int Component, QuantizationParameters Qcc) ParseQcc(BigEndianReader reader, int segmentEnd, int componentCount)
    {
        int component = componentCount < 257 ? reader.ReadByte() : reader.ReadUInt16();
        if (component >= componentCount)
        {
            throw new Jpeg2000Exception($"QCC: component index {component} is out of range (0..{componentCount - 1}).");
        }

        return (component, ReadQuantization(reader, segmentEnd));
    }

    private static QuantizationParameters ReadQuantization(BigEndianReader reader, int segmentEnd)
    {
        int sqcd = reader.ReadByte();
        int styleCode = sqcd & 0x1F;
        int guardBits = (sqcd >> 5) & 0x07;
        QuantizationStyle style = styleCode switch
        {
            0 => QuantizationStyle.None,
            1 => QuantizationStyle.ScalarDerived,
            2 => QuantizationStyle.ScalarExpounded,
            _ => throw new Jpeg2000Exception($"QCD: unsupported quantization style {styleCode}."),
        };

        List<int> stepSizes = new List<int>();
        if (style == QuantizationStyle.None)
        {
            while (reader.Position < segmentEnd)
            {
                stepSizes.Add(reader.ReadByte());
            }
        }
        else
        {
            while (reader.Position + 1 < segmentEnd)
            {
                stepSizes.Add(reader.ReadUInt16());
            }
        }

        return new QuantizationParameters
        {
            Style = style,
            GuardBits = guardBits,
            StepSizes = stepSizes,
        };
    }

    // Splits the concatenated PPM payload into one packed-header chunk per
    // tile-part (ITU-T T.800 §A.7.4): the segments are ordered by their Zppm
    // index, joined, then read as a sequence of [Nppm (4 bytes)][Ippm] entries
    // in tile-part order.
    private static List<byte[]>? BuildPpmChunks(List<(int Zppm, byte[] Data)>? segments)
    {
        if (segments is null || segments.Count == 0)
        {
            return null;
        }

        segments.Sort((a, b) => a.Zppm.CompareTo(b.Zppm));
        int total = 0;
        foreach ((int _, byte[] data) in segments)
        {
            total += data.Length;
        }

        byte[] blob = new byte[total];
        int pos = 0;
        foreach ((int _, byte[] data) in segments)
        {
            System.Array.Copy(data, 0, blob, pos, data.Length);
            pos += data.Length;
        }

        List<byte[]> chunks = new List<byte[]>();
        int offset = 0;
        while (offset + 4 <= blob.Length)
        {
            long nppm = ((long)blob[offset] << 24) | ((long)blob[offset + 1] << 16) | ((long)blob[offset + 2] << 8) | blob[offset + 3];
            offset += 4;
            if (nppm < 0 || offset + nppm > blob.Length)
            {
                throw new Jpeg2000Exception("PPM: packet-header length runs past the packed data.");
            }

            byte[] chunk = new byte[nppm];
            System.Array.Copy(blob, offset, chunk, 0, (int)nppm);
            offset += (int)nppm;
            chunks.Add(chunk);
        }

        return chunks;
    }

    private static List<TilePart> ScanTileParts(BigEndianReader reader, Jpeg2000Limits bounds, int componentCount, IReadOnlyList<byte[]>? ppmChunks)
    {
        List<TilePart> tileParts = new List<TilePart>();

        while (reader.Remaining >= 2)
        {
            int sotMarkerPos = reader.Position;
            int marker = reader.ReadUInt16();
            if (marker == MarkerCode.Eoc)
            {
                break;
            }

            if (marker != MarkerCode.Sot)
            {
                throw new Jpeg2000Exception($"Expected SOT or EOC at tile-part boundary, found 0x{marker:X4}.");
            }

            if (tileParts.Count >= bounds.MaxTileParts)
            {
                throw new Jpeg2000Exception($"Codestream exceeds the limit of {bounds.MaxTileParts} tile-parts.");
            }

            int lsot = reader.ReadUInt16();
            if (lsot != 10)
            {
                throw new Jpeg2000Exception($"SOT: unexpected segment length {lsot}.");
            }

            int isot = reader.ReadUInt16();
            long psot = reader.ReadUInt32();
            int tpsot = reader.ReadByte();
            int tnsot = reader.ReadByte();

            CodingStyleParameters? tileCod = null;
            QuantizationParameters? tileQcd = null;
            List<ProgressionChange>? tilePoc = null;
            int[]? tileRoi = null;
            List<byte>? tilePpt = null;

            // Tile-part header: marker segments until SOD.
            while (true)
            {
                if (reader.Remaining < 2)
                {
                    throw new Jpeg2000Exception("Truncated tile-part header (no SOD).");
                }

                int tileMarker = reader.ReadUInt16();
                if (tileMarker == MarkerCode.Sod)
                {
                    break;
                }

                if ((tileMarker & 0xFF00) != 0xFF00 || MarkerCode.IsDelimiting(tileMarker))
                {
                    throw new Jpeg2000Exception($"Unexpected marker 0x{tileMarker:X4} in a tile-part header.");
                }

                int tileSegLength = reader.ReadUInt16();
                if (tileSegLength < 2)
                {
                    throw new Jpeg2000Exception($"Invalid tile-part marker-segment length for 0x{tileMarker:X4}.");
                }

                int tileSegEnd = (reader.Position - 2) + tileSegLength;
                if (tileSegEnd > reader.Length)
                {
                    throw new Jpeg2000Exception($"Tile-part marker 0x{tileMarker:X4} runs past the codestream.");
                }

                if (tileMarker == MarkerCode.Cod)
                {
                    tileCod = ParseCod(reader, bounds);
                }
                else if (tileMarker == MarkerCode.Qcd)
                {
                    tileQcd = ParseQcd(reader, tileSegEnd);
                }
                else if (tileMarker == MarkerCode.Poc)
                {
                    tilePoc ??= new List<ProgressionChange>();
                    ParsePoc(reader, tileSegEnd, componentCount, tilePoc);
                }
                else if (tileMarker == MarkerCode.Rgn)
                {
                    tileRoi ??= new int[componentCount];
                    (int tileRgnComponent, int tileRgnShift) = ParseRgn(reader, componentCount);
                    tileRoi[tileRgnComponent] = tileRgnShift;
                }
                else if (tileMarker == MarkerCode.Ppt)
                {
                    tilePpt ??= new List<byte>();
                    reader.ReadByte(); // Zppt: segment index (segments appear in order).
                    while (reader.Position < tileSegEnd)
                    {
                        tilePpt.Add((byte)reader.ReadByte());
                    }
                }

                reader.Position = tileSegEnd;
            }

            int dataOffset = reader.Position;
            int dataEnd;
            if (psot == 0)
            {
                // Psot = 0 means this tile-part holds all data to the end of the
                // codestream (T.800 §A.4.2), so there is only one tile-part. The
                // data runs to the buffer end, less a trailing EOC marker.
                dataEnd = reader.Length;
                if (dataEnd >= dataOffset + 2
                    && reader.PeekUInt16At(dataEnd - 2) == MarkerCode.Eoc)
                {
                    dataEnd -= 2;
                }
            }
            else
            {
                long declaredEnd = sotMarkerPos + psot;
                if (declaredEnd < dataOffset || declaredEnd > reader.Length)
                {
                    throw new Jpeg2000Exception("SOT: Psot tile-part length runs past the codestream.");
                }

                dataEnd = (int)declaredEnd;
            }

            // Packed packet headers come from a tile-part PPT when present, else
            // from the main-header PPM chunk for this tile-part (in tile-part
            // order), else the headers are inline in the tile data.
            IReadOnlyList<byte>? packedHeaders = tilePpt;
            if (packedHeaders is null && ppmChunks is not null && tileParts.Count < ppmChunks.Count)
            {
                packedHeaders = ppmChunks[tileParts.Count];
            }

            tileParts.Add(new TilePart
            {
                TileIndex = isot,
                DeclaredLength = psot,
                TilePartIndex = tpsot,
                TilePartCount = tnsot,
                DataOffset = dataOffset,
                DataLength = dataEnd - dataOffset,
                CodingStyle = tileCod,
                Quantization = tileQcd,
                ProgressionChanges = (IReadOnlyList<ProgressionChange>?)tilePoc ?? new List<ProgressionChange>(),
                ComponentRoiShifts = (IReadOnlyList<int>?)tileRoi ?? new List<int>(),
                PackedPacketHeaders = packedHeaders ?? new List<byte>(),
            });

            reader.Position = dataEnd;
        }

        return tileParts;
    }
}
