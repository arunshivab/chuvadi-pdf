// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.37.0 cp5 (D-708) — resource ceilings for image decoders, so a tiny
// crafted file cannot claim a huge size and force gigabytes of allocation
// (F-1 / O-3). BCL-only.

namespace Chuvadi.Pdf.Images;

/// <summary>
/// Caller-settable ceilings for the image decoders, enforced <b>before</b> any
/// pixel buffer is allocated so a small, malformed or hostile file cannot demand
/// a huge allocation from its header alone.
/// </summary>
/// <remarks>
/// The defaults are generous enough for ordinary images (including large scans)
/// yet refuse the pathological cases a few header bytes can claim. A decoder
/// throws <see cref="ImageException"/> when an image, or an animation, exceeds
/// these. Pass a larger instance to raise them for input you trust (3.37.0, D-708).
/// </remarks>
public sealed class ImageDecodeLimits
{
    /// <summary>The ceilings used when a caller passes none.</summary>
    public static ImageDecodeLimits Default { get; } = new ImageDecodeLimits();

    /// <summary>
    /// The largest image, in pixels (width × height), that will be decoded.
    /// Default: 256Mpx (an image up to ~16384 × 16384; about 1 GiB as RGBA).
    /// Computed in 64-bit, so it also guards against the integer overflow a
    /// 65535 × 65535 header would otherwise cause.
    /// </summary>
    public long MaxPixels { get; init; } = 256L * 1024 * 1024;

    /// <summary>
    /// The largest number of frames an animation may hold. Default: 2048. A real
    /// animation of a few hundred frames is well within this; a runaway frame
    /// count is refused.
    /// </summary>
    public int MaxFrames { get; init; } = 2048;

    /// <summary>
    /// The largest total pixel count an animation may decode — the sum, over
    /// frames, of the logical-screen area each composited frame occupies
    /// (frames × screen width × height). Default: 1Gpx (about 4 GiB as RGBA).
    /// <see cref="MaxPixels"/> bounds a single frame and <see cref="MaxFrames"/>
    /// the count, but neither bounds their product: a tiny file can declare a
    /// large screen and many small frames and so demand frames × screen bytes.
    /// <c>GifDecoder.DecodeAll</c> checks this before compositing each frame, so
    /// a few kilobytes cannot force gigabytes (3.37.0 cp8, D-731, F-4). Computed in
    /// 64-bit. The default still admits a real several-hundred-frame animation.
    /// </summary>
    public long MaxTotalPixels { get; init; } = 1024L * 1024 * 1024;
}
