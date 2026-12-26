// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.800 (ISO/IEC 15444-1) Table A.2 — markers and marker segments
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 1

namespace Chuvadi.Pdf.Codecs.Jpeg2000;

/// <summary>
/// JPEG 2000 codestream marker codes (the two-byte values beginning <c>0xFF</c>),
/// ITU-T T.800 Annex A. The delimiting markers <see cref="Soc"/>, <see cref="Sod"/>,
/// <see cref="Eoc"/>, <see cref="Sop"/> and <see cref="Eph"/> carry no length
/// field; every other marker is followed by a two-byte segment length.
/// </summary>
public static class MarkerCode
{
    /// <summary>Start of codestream (delimiting).</summary>
    public const int Soc = 0xFF4F;

    /// <summary>Image and tile size.</summary>
    public const int Siz = 0xFF51;

    /// <summary>Coding style default.</summary>
    public const int Cod = 0xFF52;

    /// <summary>Coding style component.</summary>
    public const int Coc = 0xFF53;

    /// <summary>Region of interest.</summary>
    public const int Rgn = 0xFF5E;

    /// <summary>Quantization default.</summary>
    public const int Qcd = 0xFF5C;

    /// <summary>Quantization component.</summary>
    public const int Qcc = 0xFF5D;

    /// <summary>Progression order change.</summary>
    public const int Poc = 0xFF5F;

    /// <summary>Tile-part lengths, main header.</summary>
    public const int Tlm = 0xFF55;

    /// <summary>Packet length, main header.</summary>
    public const int Plm = 0xFF57;

    /// <summary>Packet length, tile-part header.</summary>
    public const int Plt = 0xFF58;

    /// <summary>Packed packet headers, main header.</summary>
    public const int Ppm = 0xFF60;

    /// <summary>Packed packet headers, tile-part header.</summary>
    public const int Ppt = 0xFF61;

    /// <summary>Component registration.</summary>
    public const int Crg = 0xFF63;

    /// <summary>Comment.</summary>
    public const int Com = 0xFF64;

    /// <summary>Start of tile-part.</summary>
    public const int Sot = 0xFF90;

    /// <summary>Start of packet (delimiting, in-bitstream).</summary>
    public const int Sop = 0xFF91;

    /// <summary>End of packet header (delimiting, in-bitstream).</summary>
    public const int Eph = 0xFF92;

    /// <summary>Start of data (delimiting).</summary>
    public const int Sod = 0xFF93;

    /// <summary>End of codestream (delimiting).</summary>
    public const int Eoc = 0xFFD9;

    /// <summary>
    /// True for a delimiting marker that is NOT followed by a two-byte length
    /// field (SOC, SOD, EOC, SOP, EPH).
    /// </summary>
    /// <param name="marker">The marker code.</param>
    public static bool IsDelimiting(int marker) =>
        marker == Soc || marker == Sod || marker == Eoc || marker == Sop || marker == Eph;
}
