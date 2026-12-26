// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.800 Annex D (§D.3) — EBCOT Tier-1 bit-plane coding passes:
//        significance propagation, magnitude refinement, cleanup (with the
//        run-length mode), driven by the MQ arithmetic decoder.
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 3

using System;
using System.Collections.Generic;

namespace Chuvadi.Pdf.Codecs.Jpeg2000;

/// <summary>
/// The EBCOT Tier-1 entropy decoder for a single code-block (ITU-T T.800 §D.3).
/// Reconstructs the sign-magnitude wavelet coefficients from the MQ-coded
/// segment by walking the magnitude bit-planes from most to least significant:
/// the first (most significant) plane with a cleanup pass only, each subsequent
/// plane with the significance-propagation, magnitude-refinement and cleanup
/// passes in turn. The single-segment <see cref="Decode"/> entry point covers
/// code-block style 0; <see cref="DecodeSegments"/> additionally handles the
/// optional modes — termination, context reset, vertically-causal context,
/// segmentation symbols and selective arithmetic-coding bypass (lazy coding).
/// Output is the raw quantised coefficient per sample; dequantisation and the
/// inverse wavelet transform are later pipeline stages.
/// </summary>
internal static class Tier1Decoder
{
    // The quantised magnitude is accumulated in a 32-bit signed int, so this
    // build supports up to 31 magnitude bit-planes per code-block (well beyond
    // what ordinary 8- and 16-bit imagery with guard bits produces). An extreme
    // bit-depth beyond that is rejected rather than silently overflowed.
    private const int MaxBitPlanes = 31;

    /// <summary>
    /// Decodes one code-block's coefficients from its MQ-coded segment.
    /// </summary>
    /// <param name="data">The buffer holding the coded segment.</param>
    /// <param name="start">The first byte offset of the segment.</param>
    /// <param name="length">The segment length in bytes.</param>
    /// <param name="width">The code-block width in samples (&gt; 0).</param>
    /// <param name="height">The code-block height in samples (&gt; 0).</param>
    /// <param name="numBitPlanes">The number of magnitude bit-planes coded (0 yields an all-zero block).</param>
    /// <param name="orientation">The subband orientation, selecting the zero-coding assignment.</param>
    /// <param name="maxPasses">The number of coding passes to decode (the default decodes every pass of every plane; a smaller count stops early for a quality-truncated code-block).</param>
    /// <returns>The row-major signed coefficients (<paramref name="width"/> × <paramref name="height"/>).</returns>
    internal static int[] Decode(byte[] data, int start, int length, int width, int height, int numBitPlanes, SubbandOrientation orientation, int maxPasses = int.MaxValue)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (width <= 0 || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "Code-block dimensions must be positive.");
        }

        if (numBitPlanes > MaxBitPlanes)
        {
            throw new Jpeg2000Exception($"Code-block uses {numBitPlanes} magnitude bit-planes; this build supports at most {MaxBitPlanes}.");
        }

        int sampleCount = checked(width * height);
        int[] result = new int[sampleCount];
        if (numBitPlanes <= 0)
        {
            return result;
        }

        Tier1State state = new Tier1State(sampleCount);
        MqContext[] contexts = Tier1Contexts.CreateInitialStates();
        MqDecoder decoder = new MqDecoder(data, start, length);

        int passesDone = 0;
        for (int plane = numBitPlanes - 1; plane >= 0 && passesDone < maxPasses; plane--)
        {
            state.BeginPlane();
            bool firstPlane = plane == numBitPlanes - 1;
            if (!firstPlane)
            {
                SignificancePropagationPass(decoder, contexts, state, width, height, plane, orientation);
                if (++passesDone >= maxPasses)
                {
                    break;
                }

                MagnitudeRefinementPass(decoder, contexts, state, width, height, plane);
                if (++passesDone >= maxPasses)
                {
                    break;
                }
            }

            CleanupPass(decoder, contexts, state, width, height, plane, orientation);
            passesDone++;
        }

        for (int i = 0; i < sampleCount; i++)
        {
            result[i] = state.Sign[i] == 0 ? state.Magnitude[i] : -state.Magnitude[i];
        }

        return result;
    }

    /// <summary>
    /// Decodes a code-block whose coding passes are split across one or more
    /// independently-terminated MQ segments (code-block style with termination).
    /// Each segment is decoded with a fresh MQ decoder; the coefficient state and
    /// coding contexts persist across segments. The passes are consumed from the
    /// segments in order, following the standard plane/pass sequence.
    /// </summary>
    /// <param name="segments">The terminated byte segments, in pass order.</param>
    /// <param name="segmentPasses">The number of coding passes carried by each segment.</param>
    /// <param name="width">The code-block width.</param>
    /// <param name="height">The code-block height.</param>
    /// <param name="numBitPlanes">The number of magnitude bit-planes coded.</param>
    /// <param name="orientation">The subband orientation.</param>
    /// <param name="codeBlockStyle">The code-block style flags: selective arithmetic-coding bypass (0x01) makes the significance-propagation and magnitude-refinement passes beyond the fourth bit-plane read raw bits instead of MQ decisions; segmentation symbols (0x20) are consumed after each cleanup pass; the arithmetic contexts reset (0x02) at coding-pass boundaries; vertically-causal context (0x08) is applied in the coding passes.</param>
    /// <returns>The row-major signed coefficients.</returns>
    internal static int[] DecodeSegments(IReadOnlyList<byte[]> segments, IReadOnlyList<int> segmentPasses, int width, int height, int numBitPlanes, SubbandOrientation orientation, int codeBlockStyle = 0)
    {
        ArgumentNullException.ThrowIfNull(segments);
        ArgumentNullException.ThrowIfNull(segmentPasses);
        bool segmentationSymbols = (codeBlockStyle & 0x20) != 0;
        bool resetContexts = (codeBlockStyle & 0x02) != 0;
        bool verticallyCausal = (codeBlockStyle & 0x08) != 0;
        bool bypass = (codeBlockStyle & 0x01) != 0;
        int sampleCount = checked(width * height);
        int[] result = new int[sampleCount];
        if (numBitPlanes <= 0 || segments.Count == 0)
        {
            return result;
        }

        int totalPasses = 0;
        foreach (int count in segmentPasses)
        {
            totalPasses += count;
        }

        Tier1State state = new Tier1State(sampleCount);
        MqContext[] contexts = Tier1Contexts.CreateInitialStates();

        int segmentIndex = 0;
        int usedInSegment = 0;
        ITier1BitSource decoder = new MqDecoder(segments[0], 0, segments[0].Length);

        // When bypass terminates a pass, the raw (lazy) passes live in their own
        // byte-aligned segments, so advancing to a new segment picks the reader
        // the pass needs: a raw reader for a bypassed significance/refinement
        // pass, the MQ decoder otherwise. The first pass (the most-significant
        // cleanup) is always MQ, matching the eagerly-created decoder above.
        ITier1BitSource NextForPass(bool raw)
        {
            while (segmentIndex < segments.Count && usedInSegment >= segmentPasses[segmentIndex])
            {
                segmentIndex++;
                usedInSegment = 0;
                if (segmentIndex < segments.Count)
                {
                    decoder = raw
                        ? new RawBitDecoder(segments[segmentIndex], 0, segments[segmentIndex].Length)
                        : new MqDecoder(segments[segmentIndex], 0, segments[segmentIndex].Length);
                }
            }

            usedInSegment++;
            return decoder;
        }

        int passesDone = 0;
        for (int plane = numBitPlanes - 1; plane >= 0 && passesDone < totalPasses; plane--)
        {
            state.BeginPlane();

            // Selective bypass: the first ten coding passes (the cleanup of the
            // most-significant plane, then the three passes of each of the next
            // three planes) stay MQ-coded; from the fifth bit-plane down the
            // significance-propagation and magnitude-refinement passes are raw.
            bool rawPlane = bypass && plane < numBitPlanes - 4;
            if (plane != numBitPlanes - 1)
            {
                SignificancePropagationPass(NextForPass(rawPlane), contexts, state, width, height, plane, orientation, verticallyCausal);
                if (resetContexts)
                {
                    contexts = Tier1Contexts.CreateInitialStates();
                }

                if (++passesDone >= totalPasses)
                {
                    break;
                }

                MagnitudeRefinementPass(NextForPass(rawPlane), contexts, state, width, height, plane, verticallyCausal);
                if (resetContexts)
                {
                    contexts = Tier1Contexts.CreateInitialStates();
                }

                if (++passesDone >= totalPasses)
                {
                    break;
                }
            }

            ITier1BitSource cleanupDecoder = NextForPass(false);
            CleanupPass(cleanupDecoder, contexts, state, width, height, plane, orientation, verticallyCausal);

            // Segmentation symbols (code-block style bit 5): four uniform-context
            // symbols close every cleanup pass (ITU-T T.800 §D.5); the decoder
            // consumes them so the arithmetic stream stays aligned (they are a
            // 1010 error-detection pattern we do not need to verify).
            if (segmentationSymbols)
            {
                cleanupDecoder.Decode(contexts, Tier1Contexts.Uniform);
                cleanupDecoder.Decode(contexts, Tier1Contexts.Uniform);
                cleanupDecoder.Decode(contexts, Tier1Contexts.Uniform);
                cleanupDecoder.Decode(contexts, Tier1Contexts.Uniform);
            }

            // Context reset (bit 1): the arithmetic contexts return to their
            // initial states at every cleanup-pass boundary; the coefficient state
            // (significance, signs, magnitudes) persists.
            if (resetContexts)
            {
                contexts = Tier1Contexts.CreateInitialStates();
            }

            passesDone++;
        }

        for (int i = 0; i < sampleCount; i++)
        {
            result[i] = state.Sign[i] == 0 ? state.Magnitude[i] : -state.Magnitude[i];
        }

        return result;
    }

    private static void SignificancePropagationPass(ITier1BitSource decoder, MqContext[] contexts, Tier1State state, int width, int height, int plane, SubbandOrientation orientation, bool verticallyCausal = false)
    {
        for (int y0 = 0; y0 < height; y0 += 4)
        {
            int rows = Math.Min(4, height - y0);
            int causalBottom = verticallyCausal ? (y0 + rows) - 1 : int.MaxValue;
            for (int x = 0; x < width; x++)
            {
                for (int dy = 0; dy < rows; dy++)
                {
                    int y = y0 + dy;
                    int i = (y * width) + x;
                    if (state.Sig[i])
                    {
                        continue;
                    }

                    if (!Tier1Contexts.HasSignificantNeighbor(state.Sig, x, y, width, height, causalBottom))
                    {
                        continue;
                    }

                    state.Visited[i] = true;
                    int zc = Tier1Contexts.ZeroCodingContext(state.Sig, x, y, width, height, orientation, causalBottom);
                    if (decoder.Decode(contexts, zc) == 1)
                    {
                        MakeSignificant(decoder, contexts, state, x, y, width, height, plane, causalBottom);
                    }
                }
            }
        }
    }

    private static void MagnitudeRefinementPass(ITier1BitSource decoder, MqContext[] contexts, Tier1State state, int width, int height, int plane, bool verticallyCausal = false)
    {
        for (int y0 = 0; y0 < height; y0 += 4)
        {
            int rows = Math.Min(4, height - y0);
            int causalBottom = verticallyCausal ? (y0 + rows) - 1 : int.MaxValue;
            for (int x = 0; x < width; x++)
            {
                for (int dy = 0; dy < rows; dy++)
                {
                    int y = y0 + dy;
                    int i = (y * width) + x;
                    if (!state.Sig[i] || state.BecameSignificant[i])
                    {
                        continue;
                    }

                    bool firstRefine = !state.Refined[i];
                    int mc = Tier1Contexts.MagnitudeContext(state.Sig, x, y, width, height, firstRefine, causalBottom);
                    if (decoder.Decode(contexts, mc) == 1)
                    {
                        state.Magnitude[i] |= 1 << plane;
                    }

                    state.Refined[i] = true;
                }
            }
        }
    }

    private static void CleanupPass(ITier1BitSource decoder, MqContext[] contexts, Tier1State state, int width, int height, int plane, SubbandOrientation orientation, bool verticallyCausal = false)
    {
        for (int y0 = 0; y0 < height; y0 += 4)
        {
            int rows = Math.Min(4, height - y0);
            int causalBottom = verticallyCausal ? (y0 + rows) - 1 : int.MaxValue;
            for (int x = 0; x < width; x++)
            {
                int startRow = 0;
                if (rows == 4 && ColumnQualifiesForRunLength(state, x, y0, width, height, causalBottom))
                {
                    if (decoder.Decode(contexts, Tier1Contexts.RunLength) == 0)
                    {
                        continue;
                    }

                    int high = decoder.Decode(contexts, Tier1Contexts.Uniform);
                    int low = decoder.Decode(contexts, Tier1Contexts.Uniform);
                    int firstRow = (high << 1) | low;
                    MakeSignificant(decoder, contexts, state, x, y0 + firstRow, width, height, plane, causalBottom);
                    startRow = firstRow + 1;
                }

                for (int dy = startRow; dy < rows; dy++)
                {
                    int y = y0 + dy;
                    int i = (y * width) + x;
                    if (state.Sig[i] || state.Visited[i])
                    {
                        continue;
                    }

                    int zc = Tier1Contexts.ZeroCodingContext(state.Sig, x, y, width, height, orientation, causalBottom);
                    if (decoder.Decode(contexts, zc) == 1)
                    {
                        MakeSignificant(decoder, contexts, state, x, y, width, height, plane, causalBottom);
                    }

                    state.Visited[i] = true;
                }
            }
        }
    }

    private static bool ColumnQualifiesForRunLength(Tier1State state, int x, int y0, int width, int height, int causalBottom)
    {
        for (int dy = 0; dy < 4; dy++)
        {
            int y = y0 + dy;
            int i = (y * width) + x;
            if (state.Sig[i] || state.Visited[i] || Tier1Contexts.HasSignificantNeighbor(state.Sig, x, y, width, height, causalBottom))
            {
                return false;
            }
        }

        return true;
    }

    private static void MakeSignificant(ITier1BitSource decoder, MqContext[] contexts, Tier1State state, int x, int y, int width, int height, int plane, int causalBottom = int.MaxValue)
    {
        int i = (y * width) + x;
        state.Sig[i] = true;
        state.BecameSignificant[i] = true;
        state.Magnitude[i] |= 1 << plane;

        if (decoder.Raw)
        {
            // Raw (bypass) significance pass: the sign bit is taken straight from
            // the stream with no sign-context prediction (ITU-T T.800 §D.6).
            state.Sign[i] = (byte)decoder.Decode(contexts, Tier1Contexts.Uniform);
            return;
        }

        int sc = Tier1Contexts.SignCodingContext(state.Sig, state.Sign, x, y, width, height, out int predictBit, causalBottom);
        int bit = decoder.Decode(contexts, sc);
        state.Sign[i] = (byte)(bit ^ predictBit);
    }
}
