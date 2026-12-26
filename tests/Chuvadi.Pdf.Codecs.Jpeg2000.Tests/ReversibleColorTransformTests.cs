// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 5. Validates the shipped
//        inverse RCT against hand-computed spec values and by exact round-trips
//        through the forward RCT (ITU-T T.800 Annex G.2).

using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Codecs.Jpeg2000.Tests;

public sealed class ReversibleColorTransformTests
{
    [Fact]
    public void Inverse_FromSpecValues_ReconstructsRgb()
    {
        // Forward on (R,G,B) = (100,50,30): Y=(100+100+30)>>2=57, Cb=B-G=-20, Cr=R-G=50.
        int[] y = { 57 };
        int[] cb = { -20 };
        int[] cr = { 50 };
        ReversibleColorTransform.Inverse(y, cb, cr);
        y[0].Should().Be(100);
        cb[0].Should().Be(50);
        cr[0].Should().Be(30);
    }

    [Theory]
    [InlineData(1u)]
    [InlineData(2u)]
    [InlineData(3u)]
    public void Inverse_RoundTripsForwardRct(uint seed)
    {
        const int count = 4096;
        int[] r = new int[count];
        int[] g = new int[count];
        int[] b = new int[count];
        uint state = seed;
        for (int i = 0; i < count; i++)
        {
            state = (state * 1664525u) + 1013904223u;
            r[i] = (int)((state >> 8) % 256u);
            state = (state * 1664525u) + 1013904223u;
            g[i] = (int)((state >> 8) % 256u);
            state = (state * 1664525u) + 1013904223u;
            b[i] = (int)((state >> 8) % 256u);
        }

        int[] y = new int[count];
        int[] cb = new int[count];
        int[] cr = new int[count];
        for (int i = 0; i < count; i++)
        {
            y[i] = (r[i] + (2 * g[i]) + b[i]) >> 2;
            cb[i] = b[i] - g[i];
            cr[i] = r[i] - g[i];
        }

        ReversibleColorTransform.Inverse(y, cb, cr);

        y.Should().Equal(r);
        cb.Should().Equal(g);
        cr.Should().Equal(b);
    }
}
