// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.800 §B.10 — packet-header decoding: the packet-present bit,
//        per-code-block inclusion (tag tree at first inclusion, one bit after),
//        the zero-bit-plane tag tree, the coding-pass count (Table B.4) and the
//        Lblock length signalling (§B.10.7). Scope is code-block style 0: a
//        single codeword segment per contribution, no SOP/EPH markers.
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 4

using System;

namespace Chuvadi.Pdf.Codecs.Jpeg2000;

/// <summary>
/// Decodes one packet header (ITU-T T.800 §B.10) into per-code-block
/// contributions for a precinct at a given quality layer, and reports the byte
/// length of the packet body that follows. Updates each code-block's persistent
/// Tier-2 state (inclusion, Lblock, zero-bit-planes, accumulated passes).
/// </summary>
internal static class PacketHeaderDecoder
{
    /// <summary>
    /// Reads the packet header for <paramref name="precinct"/> at quality
    /// <paramref name="layer"/> from <paramref name="reader"/>, appending a
    /// <see cref="Tier2Segment"/> to each included code-block.
    /// </summary>
    /// <param name="precinct">The precinct whose subbands this packet carries.</param>
    /// <param name="layer">The zero-based quality layer (packet index) being read.</param>
    /// <param name="reader">The packet-header bit reader, left byte-aligned at the body.</param>
    /// <param name="codeBlockStyle">The COD/COC code-block style; bit 2 (termination on each pass) splits a contribution into one length per pass.</param>
    /// <returns>The total byte length of the packet body (sum of the included contributions).</returns>
    internal static int ReadPacketHeader(Tier2Precinct precinct, int layer, PacketBitReader reader, int codeBlockStyle = 0)
    {
        ArgumentNullException.ThrowIfNull(precinct);
        ArgumentNullException.ThrowIfNull(reader);

        if (reader.ReadBit() == 0)
        {
            // Empty packet: no code-blocks contribute at this layer.
            reader.ByteAlign();
            return 0;
        }

        int bodyBytes = 0;
        foreach (Tier2Subband band in precinct.Subbands)
        {
            for (int row = 0; row < band.Rows; row++)
            {
                for (int col = 0; col < band.Columns; col++)
                {
                    Tier2CodeBlock block = band.CodeBlocks[(row * band.Columns) + col];
                    bool included;
                    if (!block.IncludedEver)
                    {
                        included = band.Inclusion.Decode(reader, col, row, layer + 1) <= layer;
                    }
                    else
                    {
                        included = reader.ReadBit() == 1;
                    }

                    if (!included)
                    {
                        continue;
                    }

                    if (!block.IncludedEver)
                    {
                        block.ZeroBitPlanes = band.ZeroBitPlanes.DecodeValue(reader, col, row, band.MaxBitPlanes);
                        block.IncludedEver = true;
                    }

                    int newPasses = ReadPassCount(reader);
                    while (reader.ReadBit() == 1)
                    {
                        block.Lblock++;
                    }

                    // The passes are split into codeword segments and one length is
                    // signalled per segment (ITU-T T.800 B.10.7), each sized by
                    // Lblock + floor(log2(passes in that segment)). A segment
                    // boundary falls where the code-block style forces termination:
                    // every pass for termination-on-each-pass (0x04), and at the
                    // MQ<->raw transitions for selective bypass (0x01).
                    int passDone = 0;
                    while (passDone < newPasses)
                    {
                        int segPasses = 1;
                        while (passDone + segPasses < newPasses && !IsSegmentStart(block.TotalPasses + passDone + segPasses, codeBlockStyle))
                        {
                            segPasses++;
                        }

                        int lengthBits = block.Lblock + FloorLog2(segPasses);
                        int segLength = reader.ReadBits(lengthBits);
                        block.Contributions.Add(new Tier2Segment(layer, segPasses, segLength));
                        bodyBytes += segLength;
                        passDone += segPasses;
                    }

                    block.TotalPasses += newPasses;
                }
            }
        }

        reader.ByteAlign();
        return bodyBytes;
    }

    // True when coding pass <paramref name="pass"/> (0-based within the code-block)
    // begins a new codeword segment under <paramref name="codeBlockStyle"/>
    // (ITU-T T.800 D.4 termination, D.6 selective bypass): every pass for
    // termination-on-each-pass; for bypass the first ten passes are one MQ segment,
    // then each bypassed bit-plane's raw significance + refinement passes share a
    // segment and its MQ cleanup pass is a segment of its own (so a new segment
    // begins at every pass except the refinement pass); otherwise only pass 0.
    private static bool IsSegmentStart(int pass, int codeBlockStyle)
    {
        if (pass == 0)
        {
            return true;
        }

        if ((codeBlockStyle & 0x04) != 0)
        {
            return true;
        }

        if ((codeBlockStyle & 0x01) != 0)
        {
            if (pass < 10)
            {
                return false;
            }

            return ((pass - 1) % 3) != 1;
        }

        return false;
    }

    private static int ReadPassCount(PacketBitReader reader)
    {
        if (reader.ReadBit() == 0)
        {
            return 1;
        }

        if (reader.ReadBit() == 0)
        {
            return 2;
        }

        int value = reader.ReadBits(2);
        if (value != 3)
        {
            return 3 + value;
        }

        value = reader.ReadBits(5);
        if (value != 31)
        {
            return 6 + value;
        }

        return 37 + reader.ReadBits(7);
    }

    private static int FloorLog2(int value)
    {
        int result = 0;
        while (value > 1)
        {
            value >>= 1;
            result++;
        }

        return result;
    }
}
