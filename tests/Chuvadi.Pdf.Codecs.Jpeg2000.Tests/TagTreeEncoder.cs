// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// Test-only inverse of TagTreeDecoder (ITU-T T.800 §B.10.2). Holds the leaf
// values, derives each internal node's value as the minimum of its children, and
// emits the bits the decoder reads when resolving a leaf against a threshold.
// Node state persists between calls so rising thresholds across packets match
// the decoder.

namespace Chuvadi.Pdf.Codecs.Jpeg2000.Tests;

internal sealed class TagTreeEncoder
{
    private readonly int[][] _value;
    private readonly int[][] _low;
    private readonly bool[][] _settled;
    private readonly int[] _levelWidth;
    private readonly int _leafWidth;
    private readonly int _levelCount;

    internal TagTreeEncoder(int width, int height, int[] leafValues)
    {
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
        _value = new int[count][];
        _low = new int[count][];
        _settled = new bool[count][];
        _levelWidth = new int[count];

        w = width;
        h = height;
        for (int level = 0; level < count; level++)
        {
            _levelWidth[level] = w;
            _value[level] = new int[w * h];
            _low[level] = new int[w * h];
            _settled[level] = new bool[w * h];
            w = (w + 1) / 2;
            h = (h + 1) / 2;
        }

        for (int i = 0; i < leafValues.Length; i++)
        {
            _value[0][i] = leafValues[i];
        }

        // Each internal node's value is the minimum of its four children.
        for (int level = 1; level < count; level++)
        {
            int childWidth = _levelWidth[level - 1];
            int childHeight = _low[level - 1].Length / childWidth;
            int width2 = _levelWidth[level];
            int height2 = _low[level].Length / width2;
            for (int y = 0; y < height2; y++)
            {
                for (int x = 0; x < width2; x++)
                {
                    int best = int.MaxValue;
                    for (int dy = 0; dy < 2; dy++)
                    {
                        for (int dx = 0; dx < 2; dx++)
                        {
                            int cx = (x * 2) + dx;
                            int cy = (y * 2) + dy;
                            if (cx < childWidth && cy < childHeight)
                            {
                                int v = _value[level - 1][(cy * childWidth) + cx];
                                if (v < best)
                                {
                                    best = v;
                                }
                            }
                        }
                    }

                    _value[level][(y * width2) + x] = best;
                }
            }
        }
    }

    internal void Encode(PacketBitWriter writer, int x, int y, int threshold)
    {
        int[] pathX = new int[_levelCount];
        int[] pathY = new int[_levelCount];
        pathX[0] = x;
        pathY[0] = y;
        for (int level = 1; level < _levelCount; level++)
        {
            pathX[level] = pathX[level - 1] >> 1;
            pathY[level] = pathY[level - 1] >> 1;
        }

        int minimum = 0;
        for (int level = _levelCount - 1; level >= 0; level--)
        {
            int index = (pathY[level] * _levelWidth[level]) + pathX[level];
            if (_low[level][index] < minimum)
            {
                _low[level][index] = minimum;
            }

            while (!_settled[level][index] && _low[level][index] < threshold)
            {
                if (_low[level][index] == _value[level][index])
                {
                    writer.WriteBit(1);
                    _settled[level][index] = true;
                }
                else
                {
                    writer.WriteBit(0);
                    _low[level][index]++;
                }
            }

            minimum = _low[level][index];
        }
    }

    internal void EncodeValue(PacketBitWriter writer, int x, int y)
    {
        int threshold = 1;
        while (!_settled[0][(y * _leafWidth) + x])
        {
            Encode(writer, x, y, threshold);
            threshold++;
        }
    }
}
