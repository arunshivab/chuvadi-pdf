// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §11.3.7 — shape and opacity; §11.4.7 — group result
// PHASE: 3.37.0 — #68 cp39 (D-460) shape-channel group compositing
// An N-channel colour + alpha + shape accumulation buffer for a transparency
// group that needs shape-channel compositing (a knockout group, or one painting
// under /AIS). RGB uses 3 channels, CMYK 4; the blend math lives in the
// rasterizer, so this stays a plain store with no rendering dependency.

using System;

namespace Chuvadi.Pdf.Graphics;

/// <summary>
/// A packed 8-bit accumulation buffer holding, per pixel, 3 or 4 colour channels
/// plus alpha and shape, used as the layer of a transparency group that needs
/// shape-channel compositing (PDF 32000-1:2008 §11.3.7): a knockout group, or one
/// that paints under <c>/AIS</c>. Shape (geometric coverage) and alpha
/// (shape × opacity) are tracked separately so <c>/AIS</c> and knockout give an
/// exact result; the colour channels are RGB (3) or CMYK (4).
/// </summary>
/// <remarks>
/// A new buffer is fully transparent (every byte zero: colour 0, alpha 0,
/// shape 0). This type holds no blend-mode logic (which the rasterizer owns), so
/// it stays a leaf of <c>Chuvadi.Pdf.Graphics</c> with no rendering dependency.
/// </remarks>
public sealed class ShapeLayer
{
    private readonly byte[] _pixels;
    private readonly int _stride;

    /// <summary>
    /// Initialises a transparent <see cref="ShapeLayer"/>.
    /// </summary>
    /// <param name="width">Width in pixels. Must be positive.</param>
    /// <param name="height">Height in pixels. Must be positive.</param>
    /// <param name="channels">Colour channels: 3 (RGB) or 4 (CMYK).</param>
    public ShapeLayer(int width, int height, int channels)
    {
        if (width <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "Width must be positive.");
        }

        if (height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(height), "Height must be positive.");
        }

        if (channels is not 3 and not 4)
        {
            throw new ArgumentOutOfRangeException(nameof(channels), "Channels must be 3 (RGB) or 4 (CMYK).");
        }

        Width = width;
        Height = height;
        Channels = channels;
        _stride = channels + 2;
        _pixels = new byte[width * height * _stride];
    }

    /// <summary>Gets the width in pixels.</summary>
    public int Width { get; }

    /// <summary>Gets the height in pixels.</summary>
    public int Height { get; }

    /// <summary>Gets the number of colour channels (3 for RGB, 4 for CMYK).</summary>
    public int Channels { get; }

    /// <summary>Gets the bytes per pixel (colour channels + alpha + shape).</summary>
    public int BytesPerPixel => _stride;

    /// <summary>
    /// Reads a pixel's colour channels (into <paramref name="colour"/>, length
    /// <see cref="Channels"/>), alpha and shape, all in [0, 1]. Out-of-range
    /// coordinates yield all zero.
    /// </summary>
    public void Get(int x, int y, float[] colour, out float alpha, out float shape)
    {
        if (colour is null)
        {
            throw new ArgumentNullException(nameof(colour));
        }

        if (colour.Length < Channels)
        {
            throw new ArgumentException("Colour buffer is smaller than the channel count.", nameof(colour));
        }

        if (x < 0 || x >= Width || y < 0 || y >= Height)
        {
            for (int i = 0; i < Channels; i++)
            {
                colour[i] = 0f;
            }

            alpha = 0f;
            shape = 0f;
            return;
        }

        int o = ((y * Width) + x) * _stride;
        for (int i = 0; i < Channels; i++)
        {
            colour[i] = _pixels[o + i] / 255f;
        }

        alpha = _pixels[o + Channels] / 255f;
        shape = _pixels[o + Channels + 1] / 255f;
    }

    /// <summary>
    /// Writes a pixel's colour channels (<paramref name="colour"/>, length
    /// <see cref="Channels"/>), alpha and shape from values in [0, 1]. Values are
    /// clamped; out-of-range coordinates are ignored.
    /// </summary>
    public void Set(int x, int y, float[] colour, float alpha, float shape)
    {
        if (colour is null)
        {
            throw new ArgumentNullException(nameof(colour));
        }

        if (colour.Length < Channels)
        {
            throw new ArgumentException("Colour buffer is smaller than the channel count.", nameof(colour));
        }

        if (x < 0 || x >= Width || y < 0 || y >= Height)
        {
            return;
        }

        int o = ((y * Width) + x) * _stride;
        for (int i = 0; i < Channels; i++)
        {
            _pixels[o + i] = ToByte(colour[i]);
        }

        _pixels[o + Channels] = ToByte(alpha);
        _pixels[o + Channels + 1] = ToByte(shape);
    }

    private static byte ToByte(float v)
    {
        float s = v <= 0f ? 0f : v >= 1f ? 1f : v;
        return (byte)((s * 255f) + 0.5f);
    }
}
