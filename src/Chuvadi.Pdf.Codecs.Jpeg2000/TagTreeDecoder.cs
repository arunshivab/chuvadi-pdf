// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.800 §B.10.2 — tag trees. A hierarchical quad structure whose
//        internal nodes hold the minimum of the leaf values beneath them, used
//        in packet headers for code-block inclusion (first-inclusion layer) and
//        for the zero-bit-plane count. Leaves are resolved incrementally against
//        a rising threshold across packets, so node state persists between calls.
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 4

using System;

namespace Chuvadi.Pdf.Codecs.Jpeg2000;

/// <summary>
/// A JPEG 2000 tag-tree decoder (ITU-T T.800 §B.10.2). Built over a grid of
/// leaves; each <see cref="Decode"/> raises a leaf's lower bound toward a
/// threshold, reading bits from the packet header, and persists the per-node
/// state so later calls (higher thresholds, later packets) continue where the
/// previous left off.
/// </summary>
internal sealed class TagTreeDecoder
{
    private readonly int[][] _low;
    private readonly bool[][] _settled;
    private readonly int[] _levelWidth;
    private readonly int _leafWidth;
    private readonly int _levelCount;
    private readonly int[] _pathX;
    private readonly int[] _pathY;

    /// <summary>Builds a tag tree over a <paramref name="width"/> × <paramref name="height"/> grid of leaves.</summary>
    /// <param name="width">The leaf-grid width (&gt; 0).</param>
    /// <param name="height">The leaf-grid height (&gt; 0).</param>
    internal TagTreeDecoder(int width, int height)
    {
        if (width <= 0 || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "Tag-tree dimensions must be positive.");
        }

        int count = 0;
        int w = width;
        int h = height;
        while (true)
        {
            count++;
            if (w == 1 && h == 1)
            {
                break;
            }

            w = (w + 1) / 2;
            h = (h + 1) / 2;
        }

        _levelCount = count;
        _leafWidth = width;
        _low = new int[count][];
        _settled = new bool[count][];
        _levelWidth = new int[count];
        _pathX = new int[count];
        _pathY = new int[count];

        w = width;
        h = height;
        for (int level = 0; level < count; level++)
        {
            _levelWidth[level] = w;
            _low[level] = new int[w * h];
            _settled[level] = new bool[w * h];
            w = (w + 1) / 2;
            h = (h + 1) / 2;
        }
    }

    /// <summary>
    /// Raises leaf (<paramref name="x"/>, <paramref name="y"/>) toward
    /// <paramref name="threshold"/>, reading bits from <paramref name="reader"/>,
    /// and returns the leaf's current lower bound: the exact value if the leaf is
    /// now settled (see <see cref="IsSettled"/>), otherwise the threshold.
    /// </summary>
    /// <param name="reader">The packet-header bit reader.</param>
    /// <param name="x">The leaf column.</param>
    /// <param name="y">The leaf row.</param>
    /// <param name="threshold">The exclusive upper bound to resolve against.</param>
    /// <returns>The leaf's lower bound (its value when settled, else the threshold).</returns>
    internal int Decode(PacketBitReader reader, int x, int y, int threshold)
    {
        _pathX[0] = x;
        _pathY[0] = y;
        for (int level = 1; level < _levelCount; level++)
        {
            _pathX[level] = _pathX[level - 1] >> 1;
            _pathY[level] = _pathY[level - 1] >> 1;
        }

        int minimum = 0;
        for (int level = _levelCount - 1; level >= 0; level--)
        {
            int index = (_pathY[level] * _levelWidth[level]) + _pathX[level];
            if (_low[level][index] < minimum)
            {
                _low[level][index] = minimum;
            }

            while (!_settled[level][index] && _low[level][index] < threshold)
            {
                if (reader.ReadBit() == 1)
                {
                    _settled[level][index] = true;
                }
                else
                {
                    _low[level][index]++;
                }
            }

            minimum = _low[level][index];
        }

        return minimum;
    }

    /// <summary>
    /// Fully resolves a leaf's value, reading bits until the leaf settles, with a
    /// hard cap so a malformed stream fails closed rather than looping.
    /// </summary>
    /// <param name="reader">The packet-header bit reader.</param>
    /// <param name="x">The leaf column.</param>
    /// <param name="y">The leaf row.</param>
    /// <param name="maxValue">The largest valid value for this leaf.</param>
    /// <returns>The resolved leaf value.</returns>
    internal int DecodeValue(PacketBitReader reader, int x, int y, int maxValue)
    {
        for (int threshold = 1; threshold <= maxValue + 1; threshold++)
        {
            int value = Decode(reader, x, y, threshold);
            if (IsSettled(x, y))
            {
                return value;
            }
        }

        throw new Jpeg2000Exception("Tag-tree leaf did not resolve within its value bound.");
    }

    /// <summary>True once leaf (<paramref name="x"/>, <paramref name="y"/>) has been fully resolved.</summary>
    /// <param name="x">The leaf column.</param>
    /// <param name="y">The leaf row.</param>
    /// <returns><see langword="true"/> if the leaf value is known exactly.</returns>
    internal bool IsSettled(int x, int y) => _settled[0][(y * _leafWidth) + x];
}
