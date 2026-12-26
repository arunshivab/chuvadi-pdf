// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.800 §D.3 — per-sample state tracked while decoding a code-block.
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 3

using System;

namespace Chuvadi.Pdf.Codecs.Jpeg2000;

/// <summary>
/// The per-sample state EBCOT Tier-1 carries while decoding a code-block:
/// significance, sign and accumulated magnitude persist across bit-planes, while
/// the visited and became-significant flags are reset at the start of each plane.
/// </summary>
internal sealed class Tier1State
{
    /// <summary>Initialises all per-sample state to zero for a block of the given size.</summary>
    /// <param name="sampleCount">The number of samples in the code-block.</param>
    internal Tier1State(int sampleCount)
    {
        Sig = new bool[sampleCount];
        Sign = new byte[sampleCount];
        Magnitude = new int[sampleCount];
        Visited = new bool[sampleCount];
        BecameSignificant = new bool[sampleCount];
        Refined = new bool[sampleCount];
    }

    /// <summary>Significance state: <see langword="true"/> once a one bit has been decoded.</summary>
    internal bool[] Sig { get; }

    /// <summary>Sign per sample: 0 positive, 1 negative.</summary>
    internal byte[] Sign { get; }

    /// <summary>Accumulated magnitude bits per sample.</summary>
    internal int[] Magnitude { get; }

    /// <summary>Coded in the significance-propagation pass of the current plane.</summary>
    internal bool[] Visited { get; }

    /// <summary>Became significant in the current plane (so excluded from this plane's refinement).</summary>
    internal bool[] BecameSignificant { get; }

    /// <summary>Has undergone at least one magnitude refinement (selects the magnitude context).</summary>
    internal bool[] Refined { get; }

    /// <summary>Clears the per-plane flags at the start of a new bit-plane.</summary>
    internal void BeginPlane()
    {
        Array.Clear(Visited, 0, Visited.Length);
        Array.Clear(BecameSignificant, 0, BecameSignificant.Length);
    }
}
