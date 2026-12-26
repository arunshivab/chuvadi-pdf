// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.800 Annex D — EBCOT Tier-1 context formation (zero coding,
//        sign coding, magnitude refinement, run-length) and Table D.7 initial
//        states.
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 3

namespace Chuvadi.Pdf.Codecs.Jpeg2000;

/// <summary>
/// EBCOT Tier-1 context formation (ITU-T T.800 Annex D). Pure functions of the
/// evolving code-block significance and sign state; both the decoder and the
/// test-only encoder call these so the two can never disagree on a context
/// index. Context layout: zero-coding 0-8, sign-coding 9-13, magnitude 14-16,
/// uniform 17, run-length 18.
/// </summary>
internal static class Tier1Contexts
{
    /// <summary>First zero-coding context index.</summary>
    internal const int ZeroBase = 0;

    /// <summary>First sign-coding context index.</summary>
    internal const int SignBase = 9;

    /// <summary>First magnitude-refinement context index.</summary>
    internal const int MagBase = 14;

    /// <summary>The uniform context (equiprobable), used for run-length positions.</summary>
    internal const int Uniform = 17;

    /// <summary>The run-length (aggregation) context.</summary>
    internal const int RunLength = 18;

    /// <summary>Total number of Tier-1 coding contexts.</summary>
    internal const int Count = 19;

    // Sign-coding context label and prediction bit, indexed by
    // (hContribution + 1) * 3 + (vContribution + 1) with each contribution
    // clamped to [-1, 1] (ITU-T T.800 Table D.2/D.3).
    private static readonly int[] SignLabel = { 4, 3, 2, 1, 0, 1, 2, 3, 4 };
    private static readonly int[] SignPredict = { 1, 1, 1, 1, 0, 0, 0, 0, 0 };

    /// <summary>
    /// Builds the 19 Tier-1 contexts at their Table D.7 initial states: the
    /// first zero-coding context starts at index 4, the uniform context at 46,
    /// the run-length context at 3, and every other context at 0.
    /// </summary>
    /// <returns>A fresh context-state array.</returns>
    internal static MqContext[] CreateInitialStates()
    {
        MqContext[] contexts = new MqContext[Count];
        for (int i = 0; i < Count; i++)
        {
            contexts[i] = new MqContext(0, 0);
        }

        contexts[ZeroBase] = new MqContext(4, 0);
        contexts[Uniform] = new MqContext(46, 0);
        contexts[RunLength] = new MqContext(3, 0);
        return contexts;
    }

    /// <summary>
    /// True when at least one of the eight neighbours of (<paramref name="x"/>,
    /// <paramref name="y"/>) is significant. Samples outside the code-block are
    /// treated as insignificant.
    /// </summary>
    /// <param name="sig">The significance state array (row-major).</param>
    /// <param name="x">The sample column.</param>
    /// <param name="y">The sample row.</param>
    /// <param name="width">The code-block width.</param>
    /// <param name="height">The code-block height.</param>
    /// <param name="causalBottom">Vertically-causal cut-off: neighbours in a row past this index are treated as insignificant (<c>int.MaxValue</c> disables it).</param>
    /// <returns><see langword="true"/> if any neighbour is significant.</returns>
    internal static bool HasSignificantNeighbor(bool[] sig, int x, int y, int width, int height, int causalBottom = int.MaxValue)
    {
        return Significant(sig, x - 1, y, width, height, causalBottom)
            || Significant(sig, x + 1, y, width, height, causalBottom)
            || Significant(sig, x, y - 1, width, height, causalBottom)
            || Significant(sig, x, y + 1, width, height, causalBottom)
            || Significant(sig, x - 1, y - 1, width, height, causalBottom)
            || Significant(sig, x + 1, y - 1, width, height, causalBottom)
            || Significant(sig, x - 1, y + 1, width, height, causalBottom)
            || Significant(sig, x + 1, y + 1, width, height, causalBottom);
    }

    /// <summary>
    /// Computes the zero-coding context (0-8) for a sample, per ITU-T T.800
    /// Table D.1. LL and LH share the assignment; HL swaps the horizontal and
    /// vertical neighbour roles; HH keys off the diagonal count.
    /// </summary>
    /// <param name="sig">The significance state array (row-major).</param>
    /// <param name="x">The sample column.</param>
    /// <param name="y">The sample row.</param>
    /// <param name="width">The code-block width.</param>
    /// <param name="height">The code-block height.</param>
    /// <param name="orientation">The subband orientation.</param>
    /// <param name="causalBottom">Vertically-causal cut-off: neighbours in a row past this index are treated as insignificant (<c>int.MaxValue</c> disables it).</param>
    /// <returns>The zero-coding context index (0-8).</returns>
    internal static int ZeroCodingContext(bool[] sig, int x, int y, int width, int height, SubbandOrientation orientation, int causalBottom = int.MaxValue)
    {
        int horizontal = (Significant(sig, x - 1, y, width, height, causalBottom) ? 1 : 0)
            + (Significant(sig, x + 1, y, width, height, causalBottom) ? 1 : 0);
        int vertical = (Significant(sig, x, y - 1, width, height, causalBottom) ? 1 : 0)
            + (Significant(sig, x, y + 1, width, height, causalBottom) ? 1 : 0);
        int diagonal = (Significant(sig, x - 1, y - 1, width, height, causalBottom) ? 1 : 0)
            + (Significant(sig, x + 1, y - 1, width, height, causalBottom) ? 1 : 0)
            + (Significant(sig, x - 1, y + 1, width, height, causalBottom) ? 1 : 0)
            + (Significant(sig, x + 1, y + 1, width, height, causalBottom) ? 1 : 0);

        if (orientation == SubbandOrientation.HH)
        {
            return ZeroCodingHH(horizontal + vertical, diagonal);
        }

        if (orientation == SubbandOrientation.HL)
        {
            // HL swaps the roles of the horizontal and vertical neighbours.
            return ZeroCodingLhLl(vertical, horizontal, diagonal);
        }

        return ZeroCodingLhLl(horizontal, vertical, diagonal);
    }

    /// <summary>
    /// Computes the sign-coding context (9-13) and the sign-prediction bit for a
    /// sample, per ITU-T T.800 Table D.2/D.3. The decoded MQ decision is
    /// exclusive-ORed with <paramref name="predictBit"/> to recover the sign
    /// (0 = positive, 1 = negative).
    /// </summary>
    /// <param name="sig">The significance state array (row-major).</param>
    /// <param name="sign">The sign state array (0 positive, 1 negative).</param>
    /// <param name="x">The sample column.</param>
    /// <param name="y">The sample row.</param>
    /// <param name="width">The code-block width.</param>
    /// <param name="height">The code-block height.</param>
    /// <param name="predictBit">Receives the sign-prediction (exclusive-OR) bit.</param>
    /// <param name="causalBottom">Vertically-causal cut-off: neighbours in a row past this index are treated as insignificant (<c>int.MaxValue</c> disables it).</param>
    /// <returns>The sign-coding context index (9-13).</returns>
    internal static int SignCodingContext(bool[] sig, byte[] sign, int x, int y, int width, int height, out int predictBit, int causalBottom = int.MaxValue)
    {
        int horizontal = SignContribution(sig, sign, x - 1, y, width, height, causalBottom)
            + SignContribution(sig, sign, x + 1, y, width, height, causalBottom);
        int vertical = SignContribution(sig, sign, x, y - 1, width, height, causalBottom)
            + SignContribution(sig, sign, x, y + 1, width, height, causalBottom);

        int index = ((Clamp(horizontal) + 1) * 3) + (Clamp(vertical) + 1);
        predictBit = SignPredict[index];
        return SignBase + SignLabel[index];
    }

    /// <summary>
    /// Computes the magnitude-refinement context (14-16) for a significant
    /// sample, per ITU-T T.800 Table D.4: on the first refinement, 15 if any
    /// neighbour is significant else 14; on later refinements, 16.
    /// </summary>
    /// <param name="sig">The significance state array (row-major).</param>
    /// <param name="x">The sample column.</param>
    /// <param name="y">The sample row.</param>
    /// <param name="width">The code-block width.</param>
    /// <param name="height">The code-block height.</param>
    /// <param name="firstRefine"><see langword="true"/> on the first refinement of this sample.</param>
    /// <param name="causalBottom">Vertically-causal cut-off: neighbours in a row past this index are treated as insignificant (<c>int.MaxValue</c> disables it).</param>
    /// <returns>The magnitude-refinement context index (14-16).</returns>
    internal static int MagnitudeContext(bool[] sig, int x, int y, int width, int height, bool firstRefine, int causalBottom = int.MaxValue)
    {
        if (!firstRefine)
        {
            return MagBase + 2;
        }

        return HasSignificantNeighbor(sig, x, y, width, height, causalBottom) ? MagBase + 1 : MagBase;
    }

    private static int ZeroCodingLhLl(int horizontal, int vertical, int diagonal)
    {
        if (horizontal == 2)
        {
            return 8;
        }

        if (horizontal == 1)
        {
            if (vertical >= 1)
            {
                return 7;
            }

            return diagonal >= 1 ? 6 : 5;
        }

        if (vertical == 2)
        {
            return 4;
        }

        if (vertical == 1)
        {
            return 3;
        }

        if (diagonal >= 2)
        {
            return 2;
        }

        return diagonal == 1 ? 1 : 0;
    }

    private static int ZeroCodingHH(int horizontalPlusVertical, int diagonal)
    {
        if (diagonal >= 3)
        {
            return 8;
        }

        if (diagonal == 2)
        {
            return horizontalPlusVertical >= 1 ? 7 : 6;
        }

        if (diagonal == 1)
        {
            if (horizontalPlusVertical >= 2)
            {
                return 5;
            }

            return horizontalPlusVertical == 1 ? 4 : 3;
        }

        if (horizontalPlusVertical >= 2)
        {
            return 2;
        }

        return horizontalPlusVertical == 1 ? 1 : 0;
    }

    private static int SignContribution(bool[] sig, byte[] sign, int x, int y, int width, int height, int causalBottom)
    {
        if (!Significant(sig, x, y, width, height, causalBottom))
        {
            return 0;
        }

        return sign[(y * width) + x] == 0 ? 1 : -1;
    }

    private static int Clamp(int value)
    {
        if (value < -1)
        {
            return -1;
        }

        return value > 1 ? 1 : value;
    }

    private static bool Significant(bool[] sig, int x, int y, int width, int height, int causalBottom)
    {
        // Vertically-causal context: a neighbour that lies below the current
        // code-block stripe (row index past causalBottom) is treated as
        // insignificant (ITU-T T.800 §D.7).
        if (x < 0 || x >= width || y < 0 || y >= height || y > causalBottom)
        {
            return false;
        }

        return sig[(y * width) + x];
    }
}
