// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.800 §A.6.1 — COD / §A.6.2 — COC marker segments
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 1

using System.Collections.Generic;

namespace Chuvadi.Pdf.Codecs.Jpeg2000;

/// <summary>The packet progression order (ITU-T T.800 Table A.16).</summary>
public enum ProgressionOrder
{
    /// <summary>Layer-resolution-component-position.</summary>
    Lrcp = 0,

    /// <summary>Resolution-layer-component-position.</summary>
    Rlcp = 1,

    /// <summary>Resolution-position-component-layer.</summary>
    Rpcl = 2,

    /// <summary>Position-component-resolution-layer.</summary>
    Pcrl = 3,

    /// <summary>Component-position-resolution-layer.</summary>
    Cprl = 4,
}

/// <summary>The wavelet transform kernel (ITU-T T.800 Table A.20).</summary>
public enum WaveletTransform
{
    /// <summary>9/7 irreversible (lossy).</summary>
    Irreversible97 = 0,

    /// <summary>5/3 reversible (lossless-capable).</summary>
    Reversible53 = 1,
}

/// <summary>
/// The coding style from a COD (default) or COC (per-component) marker segment
/// (ITU-T T.800 §A.6.1–A.6.2): decomposition levels, code-block geometry,
/// progression, quality layers, the multiple-component transform flag and the
/// wavelet kernel.
/// </summary>
public sealed class CodingStyleParameters
{
    /// <summary>Raw Scod flags (bit 0 = custom precincts, bit 1 = SOP, bit 2 = EPH).</summary>
    public int StyleFlags { get; init; }

    /// <summary>Whether custom precinct sizes are present (Scod bit 0).</summary>
    public bool HasCustomPrecincts => (StyleFlags & 0x01) != 0;

    /// <summary>Packet progression order.</summary>
    public ProgressionOrder Progression { get; init; }

    /// <summary>Number of quality layers.</summary>
    public int Layers { get; init; }

    /// <summary>Multiple-component transform flag (0 = none, 1 = RCT/ICT on first three components).</summary>
    public int MultipleComponentTransform { get; init; }

    /// <summary>Number of wavelet decomposition levels (0–32).</summary>
    public int DecompositionLevels { get; init; }

    /// <summary>Code-block width, as log2 minus 2 (so 2 means 16).</summary>
    public int CodeBlockWidthExp { get; init; }

    /// <summary>Code-block height, as log2 minus 2.</summary>
    public int CodeBlockHeightExp { get; init; }

    /// <summary>Raw code-block style flags (selective bypass, reset, termination, etc.).</summary>
    public int CodeBlockStyle { get; init; }

    /// <summary>The wavelet transform kernel.</summary>
    public WaveletTransform Transform { get; init; }

    /// <summary>
    /// Per-resolution precinct size bytes when <see cref="HasCustomPrecincts"/>
    /// is set (one byte per resolution level: low nibble = width exp, high =
    /// height exp); empty when default (maximal) precincts apply.
    /// </summary>
    public IReadOnlyList<byte> PrecinctSizes { get; init; } = new List<byte>();
}
