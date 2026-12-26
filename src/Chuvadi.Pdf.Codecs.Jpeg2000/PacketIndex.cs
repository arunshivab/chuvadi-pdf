// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.800 §B.12 — a packet's position in the progression order.
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 8

namespace Chuvadi.Pdf.Codecs.Jpeg2000;

/// <summary>
/// Identifies one packet by its quality layer, resolution level, component and
/// precinct — the coordinates a progression order iterates over (ITU-T T.800
/// §B.12).
/// </summary>
internal readonly struct PacketIndex
{
    /// <summary>Creates a packet coordinate.</summary>
    /// <param name="layer">The quality layer.</param>
    /// <param name="resolution">The resolution level.</param>
    /// <param name="component">The component.</param>
    /// <param name="precinct">The precinct within the resolution.</param>
    internal PacketIndex(int layer, int resolution, int component, int precinct)
    {
        Layer = layer;
        Resolution = resolution;
        Component = component;
        Precinct = precinct;
    }

    /// <summary>The quality layer.</summary>
    internal int Layer { get; }

    /// <summary>The resolution level.</summary>
    internal int Resolution { get; }

    /// <summary>The component.</summary>
    internal int Component { get; }

    /// <summary>The precinct within the resolution.</summary>
    internal int Precinct { get; }
}
