// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.88 (JBIG2) §6.3 — generic refinement region.
// PHASE: 3.37.0 — JBIG2 generic refinement.
//
// Proves the refinement encoder and decoder are exact inverses across both templates,
// zero and non-zero reference offsets, and the TPGR typical-prediction path. This
// validates the template pixel sets, the reference-offset handling and the SLTP / TPGR
// logic end to end; bit-exact conformance to an independent JBIG2 stream is a separate
// corpus check.

using System;
using Chuvadi.Pdf.Filters.Jbig2;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Filters.Tests;

public sealed class Jbig2RefinementTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void RoundTrip_AgainstDifferentReference_BothTemplates(int template)
    {
        Jbig2Bitmap target = RandomBitmap(32, 24, seed: 11 + template, density: 0.35);
        Jbig2Bitmap reference = RandomBitmap(32, 24, seed: 99 + template, density: 0.35);
        Jbig2Bitmap decoded = RoundTrip(target, reference, template, 0, 0, tpgron: false);
        AssertSamePixels(target, decoded);
    }

    [Fact]
    public void RoundTrip_WithReferenceOffset()
    {
        Jbig2Bitmap target = RandomBitmap(28, 20, seed: 5, density: 0.4);
        Jbig2Bitmap reference = RandomBitmap(28, 20, seed: 6, density: 0.4);
        Jbig2Bitmap decoded = RoundTrip(target, reference, template: 0, dx: 2, dy: -1, tpgron: false);
        AssertSamePixels(target, decoded);
    }

    [Fact]
    public void RoundTrip_IdenticalReference_Recovers()
    {
        Jbig2Bitmap target = RandomBitmap(24, 18, seed: 7, density: 0.3);
        Jbig2Bitmap decoded = RoundTrip(target, target, template: 1, 0, 0, tpgron: false);
        AssertSamePixels(target, decoded);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void RoundTrip_Tpgron_RandomImage(int template)
    {
        Jbig2Bitmap target = RandomBitmap(30, 22, seed: 21 + template, density: 0.3);
        Jbig2Bitmap reference = RandomBitmap(30, 22, seed: 41 + template, density: 0.3);
        Jbig2Bitmap decoded = RoundTrip(target, reference, template, 0, 0, tpgron: true);
        AssertSamePixels(target, decoded);
    }

    [Fact]
    public void Tpgron_UniformImage_UsesTypicalPrediction()
    {
        // All-ones target refined against an all-ones reference: every row is typical and
        // every pixel is TPGR-predicted, so the decode exercises the implicit path.
        Jbig2Bitmap target = new Jbig2Bitmap(20, 16);
        Jbig2Bitmap reference = new Jbig2Bitmap(20, 16);
        for (int i = 0; i < target.Data.Length; i++)
        {
            target.Data[i] = 1;
            reference.Data[i] = 1;
        }

        Jbig2Bitmap decoded = RoundTrip(target, reference, template: 0, 0, 0, tpgron: true);
        AssertSamePixels(target, decoded);
    }

    private static Jbig2Bitmap RoundTrip(
        Jbig2Bitmap target, Jbig2Bitmap reference, int template, int dx, int dy, bool tpgron)
    {
        TemplatePixel[] at = RefinementRegion.DefaultAt(template);
        byte[] coded = RefinementRegion.Encode(target, template, reference, dx, dy, tpgron, at);
        MQDecoder decoder = new MQDecoder(coded, 0, coded.Length);
        byte[] cx = new byte[RefinementRegion.ContextSize(template)];
        return RefinementRegion.Decode(
            decoder, cx, target.Width, target.Height, template, reference, dx, dy, tpgron, at);
    }

    private static Jbig2Bitmap RandomBitmap(int width, int height, int seed, double density)
    {
        Random rng = new Random(seed);
        Jbig2Bitmap bitmap = new Jbig2Bitmap(width, height);
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                bitmap.Set(x, y, rng.NextDouble() < density ? 1 : 0);
            }
        }

        return bitmap;
    }

    private static void AssertSamePixels(Jbig2Bitmap expected, Jbig2Bitmap actual)
    {
        actual.Width.Should().Be(expected.Width);
        actual.Height.Should().Be(expected.Height);
        for (int y = 0; y < expected.Height; y++)
        {
            for (int x = 0; x < expected.Width; x++)
            {
                actual.Get(x, y).Should().Be(expected.Get(x, y), "pixel ({0},{1})", x, y);
            }
        }
    }
}
