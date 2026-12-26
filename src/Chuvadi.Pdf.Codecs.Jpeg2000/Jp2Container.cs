// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.800 Annex I — JP2 file format (box structure)
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 1

using System;

namespace Chuvadi.Pdf.Codecs.Jpeg2000;

/// <summary>
/// Reads the JP2 file-format box structure (ITU-T T.800 Annex I) far enough to
/// detect a JP2 file and extract its contiguous code-stream (<c>jp2c</c> box).
/// A PDF <c>JPXDecode</c> stream usually carries a raw code-stream, but may carry
/// a full JP2 file; this distinguishes the two. Colour-box (<c>colr</c>/<c>pclr</c>/
/// <c>cmap</c>/<c>cdef</c>) interpretation is a later checkpoint.
/// </summary>
public static class Jp2Container
{
    // The 'jp2c' contiguous code-stream box type.
    private const uint CodestreamBoxType = 0x6A703263;

    /// <summary>
    /// True when <paramref name="data"/> begins with the JP2 signature box
    /// (rather than a raw code-stream starting with the SOC marker).
    /// </summary>
    /// <param name="data">The stream bytes.</param>
    public static bool IsJp2(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return data.Length >= 12
            && data[0] == 0x00 && data[1] == 0x00 && data[2] == 0x00 && data[3] == 0x0C
            && data[4] == 0x6A && data[5] == 0x50 && data[6] == 0x20 && data[7] == 0x20
            && data[8] == 0x0D && data[9] == 0x0A && data[10] == 0x87 && data[11] == 0x0A;
    }

    /// <summary>
    /// Extracts the raw code-stream bytes from a JP2 file by locating the
    /// <c>jp2c</c> box. Throws <see cref="Jpeg2000Exception"/> if the box
    /// structure is malformed or no code-stream box is present.
    /// </summary>
    /// <param name="data">The JP2 file bytes.</param>
    public static byte[] ExtractCodestream(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        BigEndianReader reader = new BigEndianReader(data);

        while (reader.Remaining >= 8)
        {
            int boxStart = reader.Position;
            long length = reader.ReadUInt32();
            uint type = reader.ReadUInt32();
            long headerSize = 8;

            if (length == 1)
            {
                // 64-bit extended length.
                length = (long)reader.ReadUInt64();
                headerSize = 16;
            }
            else if (length == 0)
            {
                // Box runs to the end of the file.
                length = data.Length - boxStart;
            }

            if (length < headerSize || boxStart + length > data.Length)
            {
                throw new Jpeg2000Exception("Malformed JP2 box length.");
            }

            long payloadOffset = boxStart + headerSize;
            long payloadLength = length - headerSize;

            if (type == CodestreamBoxType)
            {
                byte[] codestream = new byte[payloadLength];
                Array.Copy(data, payloadOffset, codestream, 0, payloadLength);
                return codestream;
            }

            reader.Position = (int)(boxStart + length);
        }

        throw new Jpeg2000Exception("JP2 file contains no jp2c code-stream box.");
    }
}
