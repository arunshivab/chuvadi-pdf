// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.800 §B.12.1 — progression orders. This checkpoint implements
//        LRCP (layer-resolution-component-position), the default; the other four
//        orders and POC changes arrive with the full Decode wiring.
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 8

using System;
using System.Collections.Generic;

namespace Chuvadi.Pdf.Codecs.Jpeg2000;

/// <summary>
/// Enumerates packets in a progression order (ITU-T T.800 §B.12.1). The order is
/// the nesting of the loops; LRCP nests layer outside resolution outside
/// component outside precinct. All components are assumed to share the resolution
/// and precinct structure (the common single-tile case).
/// </summary>
internal static class PacketIterator
{
    /// <summary>
    /// Enumerates packets in LRCP order.
    /// </summary>
    /// <param name="numLayers">The number of quality layers.</param>
    /// <param name="numComponents">The number of components.</param>
    /// <param name="numResolutions">The number of resolution levels (decomposition levels + 1).</param>
    /// <param name="precinctsPerResolution">The precinct count at each resolution level.</param>
    /// <returns>The packets in LRCP order.</returns>
    internal static IReadOnlyList<PacketIndex> EnumerateLrcp(int numLayers, int numComponents, int numResolutions, int[] precinctsPerResolution)
    {
        ArgumentNullException.ThrowIfNull(precinctsPerResolution);
        if (precinctsPerResolution.Length < numResolutions)
        {
            throw new ArgumentException("A precinct count is required for each resolution.", nameof(precinctsPerResolution));
        }

        List<PacketIndex> packets = new List<PacketIndex>();
        for (int layer = 0; layer < numLayers; layer++)
        {
            for (int resolution = 0; resolution < numResolutions; resolution++)
            {
                for (int component = 0; component < numComponents; component++)
                {
                    int precincts = precinctsPerResolution[resolution];
                    for (int precinct = 0; precinct < precincts; precinct++)
                    {
                        packets.Add(new PacketIndex(layer, resolution, component, precinct));
                    }
                }
            }
        }

        return packets;
    }
}
