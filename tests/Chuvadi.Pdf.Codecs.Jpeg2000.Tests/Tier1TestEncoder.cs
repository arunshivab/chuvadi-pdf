// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// Test-only EBCOT Tier-1 encoder (ITU-T T.800 §D.3), the inverse of the shipped
// Tier1Decoder. Its pass drivers are written independently of the decoder so the
// round-trip exercises the decoder's scan order, three-pass logic and state
// evolution; it shares only the Tier1Contexts context math and the Tier1State
// storage. Chuvadi decodes JPEG 2000, it never encodes it. (Context-index values
// and real-codestream pixels are the cp8 conformance gate.)

namespace Chuvadi.Pdf.Codecs.Jpeg2000.Tests;

internal static class Tier1TestEncoder
{
    /// <summary>
    /// Encodes one code-block's signed coefficients and reports the number of
    /// magnitude bit-planes used (0 for an all-zero block, which produces no
    /// coded bytes).
    /// </summary>
    public static byte[] Encode(int[] coeffs, int width, int height, SubbandOrientation orientation, out int numBitPlanes)
    {
        int sampleCount = width * height;
        int[] absVal = new int[sampleCount];
        byte[] targetSign = new byte[sampleCount];
        int maxAbs = 0;
        for (int i = 0; i < sampleCount; i++)
        {
            int v = coeffs[i];
            int a = v < 0 ? -v : v;
            absVal[i] = a;
            targetSign[i] = (byte)(v < 0 ? 1 : 0);
            if (a > maxAbs)
            {
                maxAbs = a;
            }
        }

        numBitPlanes = BitLength(maxAbs);
        if (numBitPlanes == 0)
        {
            return new byte[0];
        }

        Tier1State state = new Tier1State(sampleCount);
        MqContext[] contexts = Tier1Contexts.CreateInitialStates();
        MqTestEncoder mq = new MqTestEncoder();

        for (int plane = numBitPlanes - 1; plane >= 0; plane--)
        {
            state.BeginPlane();
            bool firstPlane = plane == numBitPlanes - 1;
            if (!firstPlane)
            {
                SignificancePropagationPass(mq, contexts, state, absVal, targetSign, width, height, plane, orientation);
                MagnitudeRefinementPass(mq, contexts, state, absVal, width, height, plane);
            }

            CleanupPass(mq, contexts, state, absVal, targetSign, width, height, plane, orientation);
        }

        return mq.Finish();
    }

    private static void SignificancePropagationPass(MqTestEncoder mq, MqContext[] contexts, Tier1State state, int[] absVal, byte[] targetSign, int width, int height, int plane, SubbandOrientation orientation)
    {
        for (int y0 = 0; y0 < height; y0 += 4)
        {
            int rows = Min(4, height - y0);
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

                    if (!Tier1Contexts.HasSignificantNeighbor(state.Sig, x, y, width, height))
                    {
                        continue;
                    }

                    state.Visited[i] = true;
                    int zc = Tier1Contexts.ZeroCodingContext(state.Sig, x, y, width, height, orientation);
                    int bit = (absVal[i] >> plane) & 1;
                    mq.Encode(contexts, zc, bit);
                    if (bit == 1)
                    {
                        MakeSignificant(mq, contexts, state, targetSign, x, y, width, height, plane);
                    }
                }
            }
        }
    }

    private static void MagnitudeRefinementPass(MqTestEncoder mq, MqContext[] contexts, Tier1State state, int[] absVal, int width, int height, int plane)
    {
        for (int y0 = 0; y0 < height; y0 += 4)
        {
            int rows = Min(4, height - y0);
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
                    int mc = Tier1Contexts.MagnitudeContext(state.Sig, x, y, width, height, firstRefine);
                    int bit = (absVal[i] >> plane) & 1;
                    mq.Encode(contexts, mc, bit);
                    if (bit == 1)
                    {
                        state.Magnitude[i] |= 1 << plane;
                    }

                    state.Refined[i] = true;
                }
            }
        }
    }

    private static void CleanupPass(MqTestEncoder mq, MqContext[] contexts, Tier1State state, int[] absVal, byte[] targetSign, int width, int height, int plane, SubbandOrientation orientation)
    {
        for (int y0 = 0; y0 < height; y0 += 4)
        {
            int rows = Min(4, height - y0);
            for (int x = 0; x < width; x++)
            {
                int startRow = 0;
                if (rows == 4 && ColumnQualifiesForRunLength(state, x, y0, width, height))
                {
                    int firstSig = -1;
                    for (int dy = 0; dy < 4; dy++)
                    {
                        if (((absVal[((y0 + dy) * width) + x] >> plane) & 1) == 1)
                        {
                            firstSig = dy;
                            break;
                        }
                    }

                    int runBit = firstSig >= 0 ? 1 : 0;
                    mq.Encode(contexts, Tier1Contexts.RunLength, runBit);
                    if (runBit == 0)
                    {
                        continue;
                    }

                    mq.Encode(contexts, Tier1Contexts.Uniform, (firstSig >> 1) & 1);
                    mq.Encode(contexts, Tier1Contexts.Uniform, firstSig & 1);
                    MakeSignificant(mq, contexts, state, targetSign, x, y0 + firstSig, width, height, plane);
                    startRow = firstSig + 1;
                }

                for (int dy = startRow; dy < rows; dy++)
                {
                    int y = y0 + dy;
                    int i = (y * width) + x;
                    if (state.Sig[i] || state.Visited[i])
                    {
                        continue;
                    }

                    int zc = Tier1Contexts.ZeroCodingContext(state.Sig, x, y, width, height, orientation);
                    int bit = (absVal[i] >> plane) & 1;
                    mq.Encode(contexts, zc, bit);
                    if (bit == 1)
                    {
                        MakeSignificant(mq, contexts, state, targetSign, x, y, width, height, plane);
                    }

                    state.Visited[i] = true;
                }
            }
        }
    }

    private static bool ColumnQualifiesForRunLength(Tier1State state, int x, int y0, int width, int height)
    {
        for (int dy = 0; dy < 4; dy++)
        {
            int y = y0 + dy;
            int i = (y * width) + x;
            if (state.Sig[i] || state.Visited[i] || Tier1Contexts.HasSignificantNeighbor(state.Sig, x, y, width, height))
            {
                return false;
            }
        }

        return true;
    }

    private static void MakeSignificant(MqTestEncoder mq, MqContext[] contexts, Tier1State state, byte[] targetSign, int x, int y, int width, int height, int plane)
    {
        int i = (y * width) + x;
        state.Sig[i] = true;
        state.BecameSignificant[i] = true;
        state.Magnitude[i] |= 1 << plane;

        int sc = Tier1Contexts.SignCodingContext(state.Sig, state.Sign, x, y, width, height, out int predictBit);
        mq.Encode(contexts, sc, targetSign[i] ^ predictBit);
        state.Sign[i] = targetSign[i];
    }

    private static int BitLength(int value)
    {
        int bits = 0;
        while (value > 0)
        {
            bits++;
            value >>= 1;
        }

        return bits;
    }

    private static int Min(int a, int b) => a < b ? a : b;
}
