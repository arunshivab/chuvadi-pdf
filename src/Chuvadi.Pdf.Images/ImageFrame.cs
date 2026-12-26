// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PNG 1.2 §2 — Datastream structure; ISO 10918-1 §6 — Sequential DCT
// PHASE: Phase 2 — Chuvadi.Pdf.Images
// A decoded image frame backed by a PixelBuffer.

using System;
using Chuvadi.Pdf.Graphics;

namespace Chuvadi.Pdf.Images;

/// <summary>
/// Specifies the colour format of a decoded image.
/// </summary>
public enum ImageColorFormat
{
    /// <summary>8-bit grayscale (1 channel).</summary>
    Gray8,

    /// <summary>24-bit RGB (3 channels, 8 bits each).</summary>
    Rgb24,

    /// <summary>32-bit RGBA (4 channels, 8 bits each).</summary>
    Rgba32,

    /// <summary>32-bit CMYK (4 channels, 8 bits each).</summary>
    Cmyk32,
}

/// <summary>
/// A decoded image frame held in a <see cref="PixelBuffer"/>.
/// </summary>
/// <remarks>
/// <see cref="ImageFrame"/> is the output of all decoders
/// (<see cref="JpegDecoder"/>, <see cref="PngDecoder"/>)
/// and the input to all encoders
/// (<see cref="PngEncoder"/>, <see cref="BmpEncoder"/>).
///
/// The pixel data is always stored in the
/// <see cref="Chuvadi.Pdf.Graphics.PixelBuffer"/> BGRA format
/// regardless of the original image colour space.
/// The <see cref="OriginalFormat"/> property records what the
/// source image looked like before conversion.
///
/// A frame decoded from a DeviceCMYK (or four-component ICCBased) source may
/// additionally retain its native CMYK samples (see <see cref="HasCmyk"/> and
/// <see cref="GetCmyk"/>) alongside the BGRA pixels, so a consumer that
/// composites in CMYK — a CMYK transparency group (PDF 32000-1:2008 §11.4.7) —
/// can deposit the exact ink values instead of a lossy RGB round-trip. The BGRA
/// pixels are unchanged, so every existing consumer behaves exactly as before.
/// </remarks>
public sealed class ImageFrame
{
    // Optional native CMYK samples, 4 bytes per pixel (C, M, Y, K) row-major,
    // in the same pixel order as Pixels. Null when the source was not CMYK or
    // the native samples were not retained.
    private readonly byte[]? _cmyk;

    /// <summary>
    /// Initialises an <see cref="ImageFrame"/> from an existing buffer.
    /// </summary>
    public ImageFrame(PixelBuffer pixels, ImageColorFormat originalFormat)
        : this(pixels, originalFormat, null)
    {
    }

    /// <summary>
    /// Initialises an <see cref="ImageFrame"/> from an existing buffer, optionally
    /// retaining the source's native CMYK samples.
    /// </summary>
    /// <param name="pixels">The decoded pixels in BGRA format.</param>
    /// <param name="originalFormat">The colour format of the source before conversion.</param>
    /// <param name="cmykSamples">
    /// The native CMYK samples, 4 bytes per pixel (C, M, Y, K) row-major in the
    /// same order as <paramref name="pixels"/>, or <see langword="null"/> for no
    /// native CMYK. Must hold at least width × height × 4 bytes when supplied.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="pixels"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="cmykSamples"/> is shorter than width × height × 4.</exception>
    public ImageFrame(PixelBuffer pixels, ImageColorFormat originalFormat, byte[]? cmykSamples)
    {
        Pixels = pixels ?? throw new ArgumentNullException(nameof(pixels));
        OriginalFormat = originalFormat;
        if (cmykSamples is not null)
        {
            long need = (long)pixels.Width * pixels.Height * 4;
            if (cmykSamples.Length < need)
            {
                throw new ArgumentException("CMYK samples must hold at least width × height × 4 bytes.", nameof(cmykSamples));
            }

            _cmyk = cmykSamples;
        }
    }

    /// <summary>Gets the pixel data in BGRA format.</summary>
    public PixelBuffer Pixels { get; }

    /// <summary>Gets the width in pixels.</summary>
    public int Width => Pixels.Width;

    /// <summary>Gets the height in pixels.</summary>
    public int Height => Pixels.Height;

    /// <summary>Gets the colour format of the source image before conversion.</summary>
    public ImageColorFormat OriginalFormat { get; }

    /// <summary>
    /// Gets a value indicating whether this frame retains native CMYK samples
    /// (in addition to the BGRA pixels) that <see cref="GetCmyk"/> can return.
    /// </summary>
    public bool HasCmyk => _cmyk is not null;

    /// <summary>
    /// Gets the native CMYK sample at (<paramref name="x"/>, <paramref name="y"/>),
    /// each channel a byte in [0, 255]. Returns all zero when no native CMYK is
    /// retained (<see cref="HasCmyk"/> is false) or the coordinate is out of range.
    /// </summary>
    /// <param name="x">The column, 0-based.</param>
    /// <param name="y">The row, 0-based.</param>
    /// <returns>The (C, M, Y, K) sample bytes.</returns>
    public (byte C, byte M, byte Y, byte K) GetCmyk(int x, int y)
    {
        if (_cmyk is null || x < 0 || x >= Width || y < 0 || y >= Height)
        {
            return (0, 0, 0, 0);
        }

        int o = ((y * Width) + x) * 4;
        return (_cmyk[o], _cmyk[o + 1], _cmyk[o + 2], _cmyk[o + 3]);
    }

    /// <summary>
    /// Creates a new <see cref="ImageFrame"/> of the given dimensions,
    /// cleared to opaque white.
    /// </summary>
    public static ImageFrame Create(int width, int height, ImageColorFormat format)
    {
        Chuvadi.Pdf.Primitives.PdfWorkScope.ChargeMemory((long)Math.Max(0, width) * Math.Max(0, height) * 4);
        PixelBuffer buffer = new PixelBuffer(width, height);
        buffer.ClearWhite();
        return new ImageFrame(buffer, format);
    }
}
