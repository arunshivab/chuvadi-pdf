// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// Reads a PGX reference image (one component plane) from the T.803 conformance
// baseline. PGX header: "PG <ML|LM> [+|-]<depth> <width> <height>\n" followed by
// raw samples (ML = big-endian). Test-only.

using System;
using System.IO;
using System.Text;

namespace Chuvadi.Pdf.Codecs.Jpeg2000.Tests;

internal sealed class PgxReference
{
    private PgxReference(int width, int height, int[] samples)
    {
        Width = width;
        Height = height;
        Samples = samples;
    }

    internal int Width { get; }

    internal int Height { get; }

    internal int[] Samples { get; }

    internal static PgxReference Load(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);

        // Parse the ASCII header up to and including the first newline.
        int pos = 0;
        while (pos < bytes.Length && bytes[pos] != (byte)'\n')
        {
            pos++;
        }

        string header = Encoding.ASCII.GetString(bytes, 0, pos).Trim();
        pos++; // skip newline

        string[] parts = header.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        // parts: [PG, ML|LM, [+|-]depth (or +/- then depth), width, height]
        bool bigEndian = parts[1] == "ML";
        int index = 2;
        bool signed = false;
        string depthToken = parts[index];
        if (depthToken == "+" || depthToken == "-")
        {
            signed = depthToken == "-";
            index++;
            depthToken = parts[index];
        }
        else if (depthToken.StartsWith("-", StringComparison.Ordinal) || depthToken.StartsWith("+", StringComparison.Ordinal))
        {
            signed = depthToken[0] == '-';
            depthToken = depthToken.Substring(1);
        }

        int depth = int.Parse(depthToken, System.Globalization.CultureInfo.InvariantCulture);
        int width = int.Parse(parts[index + 1], System.Globalization.CultureInfo.InvariantCulture);
        int height = int.Parse(parts[index + 2], System.Globalization.CultureInfo.InvariantCulture);

        int bytesPerSample = depth <= 8 ? 1 : 2;
        int count = width * height;
        int[] samples = new int[count];
        for (int i = 0; i < count; i++)
        {
            int value;
            if (bytesPerSample == 1)
            {
                value = bytes[pos];
                pos++;
            }
            else
            {
                int hi = bytes[pos];
                int lo = bytes[pos + 1];
                value = bigEndian ? (hi << 8) | lo : (lo << 8) | hi;
                pos += 2;
            }

            if (signed)
            {
                // PGX stores a signed sample as two's complement across the whole
                // storage width (one byte for depth <= 8, otherwise two), not just
                // the component's bit depth — e.g. a signed 4-bit -6 is the byte
                // 0xFA, which is -6 read as a signed byte. Sign-extend from the
                // storage width, not from the bit depth.
                int storageBits = bytesPerSample * 8;
                int signBit = 1 << (storageBits - 1);
                if ((value & signBit) != 0)
                {
                    value -= 1 << storageBits;
                }
            }

            samples[i] = value;
        }

        return new PgxReference(width, height, samples);
    }
}
