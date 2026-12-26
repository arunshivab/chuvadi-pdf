// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 6. Validates scalar
//        dequantisation step-size derivation and reconstruction (ITU-T T.800 §E.1).

using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Codecs.Jpeg2000.Tests;

public sealed class ScalarQuantizationTests
{
    [Theory]
    [InlineData(8, 0, 8, 1.0)]       // 2^(8-8) * 1
    [InlineData(5, 0, 8, 8.0)]       // 2^(8-5) * 1
    [InlineData(8, 1024, 8, 1.5)]    // 2^0 * (1 + 1024/2048)
    [InlineData(10, 1024, 12, 6.0)]  // 2^(12-10) * (1 + 1024/2048) = 4 * 1.5
    public void StepSize_MatchesFormula(int exponent, int mantissa, int dynamicRange, double expected)
    {
        ScalarQuantization.StepSize(exponent, mantissa, dynamicRange).Should().BeApproximately(expected, 1e-9);
    }

    [Theory]
    [InlineData(0, 2.0, 0.5, 0.0)]
    [InlineData(3, 2.0, 0.5, 7.0)]
    [InlineData(-3, 2.0, 0.5, -7.0)]
    [InlineData(5, 4.0, 0.0, 20.0)]
    public void Dequantize_AppliesBiasAndStep(int quantized, double step, double bias, double expected)
    {
        ScalarQuantization.Dequantize(quantized, step, bias).Should().BeApproximately(expected, 1e-9);
    }

    [Theory]
    [InlineData(1u, 3.0)]
    [InlineData(2u, 0.75)]
    [InlineData(3u, 17.5)]
    public void QuantizeThenDequantize_WithinOneStep(uint seed, double step)
    {
        uint state = seed;
        for (int i = 0; i < 1000; i++)
        {
            state = (state * 1664525u) + 1013904223u;
            double coefficient = (((state >> 8) % 200000u) / 100.0) - 1000.0;

            int quantized = (int)(coefficient / step); // round toward zero
            double reconstructed = ScalarQuantization.Dequantize(quantized, step, 0.5);

            System.Math.Abs(reconstructed - coefficient).Should().BeLessThan(step, $"coefficient {coefficient}");
        }
    }
}
