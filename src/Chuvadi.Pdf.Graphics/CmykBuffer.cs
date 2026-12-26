// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §11.4.7 — compositing in a group colour space
// PHASE: 3.37.0 — #68 (D-457) CMYK transparency-group compositing
// An 8-bit CMYK + alpha accumulation buffer for a CMYK transparency group.

using System;

namespace Chuvadi.Pdf.Graphics;

/// <summary>
/// A packed 8-bit CMYK + alpha pixel buffer, used as the accumulation layer of a
/// transparency group whose blend colour space is CMYK (PDF 32000-1:2008
/// §11.4.7). The group's interior objects composite into this buffer so that
/// separable blend modes act per cyan/magenta/yellow/key channel; the result is
/// converted to RGB only at the group boundary.
/// </summary>
/// <remarks>
/// <para>
/// Pixel layout: 5 bytes per pixel in memory order (C, M, Y, K, A). All channels
/// are stored as 8-bit values in [0, 255] mapping linearly onto [0, 1]. A new
/// buffer is fully transparent (every byte zero): C=M=Y=K=0 is "no ink" and A=0
/// is "nothing painted".
/// </para>
/// <para>
/// This type is a plain store: it holds no blend-mode logic (which lives in the
/// rasterizer, the only layer that knows the blend modes), so it stays a leaf of
/// <c>Chuvadi.Pdf.Graphics</c> with no rendering dependency.
/// </para>
/// </remarks>
public sealed class CmykBuffer
{
    /// <summary>The number of bytes each pixel occupies (C, M, Y, K, A).</summary>
    public const int BytesPerPixel = 5;

    private readonly byte[] _pixels;

    /// <summary>
    /// Initialises a new <see cref="CmykBuffer"/> with every pixel transparent
    /// (C=M=Y=K=0, A=0).
    /// </summary>
    /// <param name="width">Width in pixels. Must be positive.</param>
    /// <param name="height">Height in pixels. Must be positive.</param>
    public CmykBuffer(int width, int height)
    {
        if (width <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "Width must be positive.");
        }

        if (height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(height), "Height must be positive.");
        }

        Width = width;
        Height = height;
        _pixels = new byte[width * height * BytesPerPixel];
    }

    /// <summary>Gets the width of the buffer in pixels.</summary>
    public int Width { get; }

    /// <summary>Gets the height of the buffer in pixels.</summary>
    public int Height { get; }

    /// <summary>Gets the total number of bytes (Width × Height × 5).</summary>
    public int ByteCount => _pixels.Length;

    /// <summary>
    /// Gets the CMYK channels and alpha of a pixel, each in [0, 1]. Returns all
    /// zero for out-of-range coordinates.
    /// </summary>
    public (float C, float M, float Y, float K, float A) Get(int x, int y)
    {
        if (x < 0 || x >= Width || y < 0 || y >= Height)
        {
            return (0f, 0f, 0f, 0f, 0f);
        }

        int o = ((y * Width) + x) * BytesPerPixel;
        return (
            _pixels[o] / 255f,
            _pixels[o + 1] / 255f,
            _pixels[o + 2] / 255f,
            _pixels[o + 3] / 255f,
            _pixels[o + 4] / 255f);
    }

    /// <summary>
    /// Sets the CMYK channels and alpha of a pixel from values in [0, 1].
    /// Out-of-range coordinates are silently ignored. Values are clamped.
    /// </summary>
    public void Set(int x, int y, float c, float m, float yChannel, float k, float a)
    {
        if (x < 0 || x >= Width || y < 0 || y >= Height)
        {
            return;
        }

        int o = ((y * Width) + x) * BytesPerPixel;
        _pixels[o] = ToByte(c);
        _pixels[o + 1] = ToByte(m);
        _pixels[o + 2] = ToByte(yChannel);
        _pixels[o + 3] = ToByte(k);
        _pixels[o + 4] = ToByte(a);
    }

    private static byte ToByte(float v)
    {
        float s = v <= 0f ? 0f : v >= 1f ? 1f : v;
        return (byte)((s * 255f) + 0.5f);
    }
}
