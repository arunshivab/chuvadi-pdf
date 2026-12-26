// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.800 — the decoded component samples, before PDF colour mapping.
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 9

namespace Chuvadi.Pdf.Codecs.Jpeg2000;

/// <summary>
/// The output of the JPEG 2000 decode: one row-major sample plane per component
/// (level-shifted and clamped to the component range), with the image geometry
/// and per-component bit depth and sign. The PDF image pipeline maps these to an
/// <c>ImageFrame</c> using the colour space.
/// </summary>
public sealed class DecodedImage
{
    /// <summary>Creates a decoded image.</summary>
    /// <param name="width">The image width in samples (the reference grid).</param>
    /// <param name="height">The image height in samples (the reference grid).</param>
    /// <param name="components">The per-component sample planes (row-major).</param>
    /// <param name="componentWidths">The per-component plane width (image width divided by the component sub-sampling factor, rounded up).</param>
    /// <param name="componentHeights">The per-component plane height.</param>
    /// <param name="bitDepths">The per-component bit depth.</param>
    /// <param name="signed">The per-component signedness.</param>
    public DecodedImage(int width, int height, int[][] components, int[] componentWidths, int[] componentHeights, int[] bitDepths, bool[] signed)
    {
        Width = width;
        Height = height;
        Components = components;
        ComponentWidths = componentWidths;
        ComponentHeights = componentHeights;
        BitDepths = bitDepths;
        Signed = signed;
    }

    /// <summary>The image width in samples (the reference grid).</summary>
    public int Width { get; }

    /// <summary>The image height in samples (the reference grid).</summary>
    public int Height { get; }

    /// <summary>The number of components.</summary>
    public int ComponentCount => Components.Length;

    /// <summary>
    /// The per-component sample planes (row-major). Plane <c>c</c> has length
    /// <see cref="ComponentWidths"/>[c] × <see cref="ComponentHeights"/>[c], which
    /// equals Width × Height only when that component is not sub-sampled.
    /// </summary>
    public int[][] Components { get; }

    /// <summary>The per-component plane width (image width divided by the sub-sampling factor, rounded up).</summary>
    public int[] ComponentWidths { get; }

    /// <summary>The per-component plane height.</summary>
    public int[] ComponentHeights { get; }

    /// <summary>The per-component bit depth.</summary>
    public int[] BitDepths { get; }

    /// <summary>The per-component signedness.</summary>
    public bool[] Signed { get; }
}
