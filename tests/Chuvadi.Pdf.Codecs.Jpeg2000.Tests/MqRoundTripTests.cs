// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 2. Validates the shipped
//        MqDecoder by round-tripping through the test-only MqTestEncoder (same
//        ITU-T T.800 Annex C conventions): every encoded decision must decode
//        back exactly, across many random bit/context sequences. (External
//        conformance against real codestreams is the cp8 gate.)

using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Codecs.Jpeg2000.Tests;

public sealed class MqRoundTripTests
{
    private const int ContextCount = 19;

    [Theory]
    [InlineData(1u)]
    [InlineData(2u)]
    [InlineData(12345u)]
    [InlineData(0xDEADBEEFu)]
    public void RandomBitsAcrossRandomContexts_RoundTrip(uint seed)
    {
        (int[] bits, int[] contexts) = BuildRandom(seed, count: 5000, biasPercent: 50);
        RoundTrip(bits, contexts);
    }

    [Theory]
    [InlineData(7u)]
    [InlineData(99u)]
    public void HighlyBiasedBits_ExerciseAdaptation_RoundTrip(uint seed)
    {
        // A strong MPS bias drives the probability state machine deep into the
        // small-Qe states, exercising adaptation and renormalisation.
        (int[] bits, int[] contexts) = BuildRandom(seed, count: 8000, biasPercent: 97);
        RoundTrip(bits, contexts);
    }

    [Fact]
    public void SingleContext_AllZeros_RoundTrip()
    {
        int[] bits = new int[2000];
        int[] contexts = new int[2000];
        RoundTrip(bits, contexts);
    }

    [Fact]
    public void AlternatingBits_RoundTrip()
    {
        int[] bits = new int[3000];
        int[] contexts = new int[3000];
        for (int i = 0; i < bits.Length; i++)
        {
            bits[i] = i & 1;
            contexts[i] = i % ContextCount;
        }

        RoundTrip(bits, contexts);
    }

    private static void RoundTrip(int[] bits, int[] contexts)
    {
        byte[] coded = MqTestEncoder.Encode(bits, contexts, ContextCount);

        MqContext[] cx = NewContexts();
        MqDecoder decoder = new MqDecoder(coded, 0, coded.Length);
        for (int i = 0; i < bits.Length; i++)
        {
            int got = decoder.Decode(cx, contexts[i]);
            got.Should().Be(bits[i], $"symbol {i} (context {contexts[i]}) must round-trip");
        }
    }

    private static (int[] Bits, int[] Contexts) BuildRandom(uint seed, int count, int biasPercent)
    {
        int[] bits = new int[count];
        int[] contexts = new int[count];
        uint state = seed;
        for (int i = 0; i < count; i++)
        {
            state = (state * 1664525u) + 1013904223u;
            int roll = (int)((state >> 8) % 100);
            bits[i] = roll < biasPercent ? 0 : 1;
            state = (state * 1664525u) + 1013904223u;
            contexts[i] = (int)((state >> 8) % ContextCount);
        }

        return (bits, contexts);
    }

    private static MqContext[] NewContexts()
    {
        MqContext[] cx = new MqContext[ContextCount];
        for (int i = 0; i < cx.Length; i++)
        {
            cx[i] = new MqContext(0, 0);
        }

        return cx;
    }
}
