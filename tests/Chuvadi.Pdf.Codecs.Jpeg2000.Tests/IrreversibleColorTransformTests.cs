// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 6. Validates the shipped
//        inverse ICT against a neutral-grey spec check and by round-trips through
//        the forward ICT (ITU-T T.800 Annex G.3, BT.601 coefficients).

using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Codecs.Jpeg2000.Tests;

public sealed class IrreversibleColorTransformTests
{
    [Fact]
    public void Inverse_NeutralGrey_ReturnsGrey()
    {
        // Grey (128,128,128) forward-transforms to Y=128, Cb=Cr=0.
        double[] y = { 128.0 };
        double[] cb = { 0.0 };
        double[] cr = { 0.0 };
        IrreversibleColorTransform.Inverse(y, cb, cr);
        y[0].Should().BeApproximately(128.0, 1e-9);
        cb[0].Should().BeApproximately(128.0, 1e-9);
        cr[0].Should().BeApproximately(128.0, 1e-9);
    }

    [Theory]
    [InlineData(1u)]
    [InlineData(2u)]
    [InlineData(3u)]
    public void Inverse_RoundTripsForwardIct(uint seed)
    {
        const int count = 2048;
        double[] r = new double[count];
        double[] g = new double[count];
        double[] b = new double[count];
        uint state = seed;
        for (int i = 0; i < count; i++)
        {
            state = (state * 1664525u) + 1013904223u;
            r[i] = (state >> 8) % 256u;
            state = (state * 1664525u) + 1013904223u;
            g[i] = (state >> 8) % 256u;
            state = (state * 1664525u) + 1013904223u;
            b[i] = (state >> 8) % 256u;
        }

        double[] y = new double[count];
        double[] cb = new double[count];
        double[] cr = new double[count];
        for (int i = 0; i < count; i++)
        {
            y[i] = (0.299 * r[i]) + (0.587 * g[i]) + (0.114 * b[i]);
            cb[i] = (-0.168736 * r[i]) - (0.331264 * g[i]) + (0.5 * b[i]);
            cr[i] = (0.5 * r[i]) - (0.418688 * g[i]) - (0.081312 * b[i]);
        }

        IrreversibleColorTransform.Inverse(y, cb, cr);

        for (int i = 0; i < count; i++)
        {
            y[i].Should().BeApproximately(r[i], 1e-3, $"R at {i}");
            cb[i].Should().BeApproximately(g[i], 1e-3, $"G at {i}");
            cr[i].Should().BeApproximately(b[i], 1e-3, $"B at {i}");
        }
    }
}
