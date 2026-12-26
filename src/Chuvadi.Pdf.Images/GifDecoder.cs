// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  GIF89a — CompuServe Graphics Interchange Format (1990), Appendix F
//        (variable-length-code LZW compression); §18–24 (blocks, interlace,
//        Graphic Control Extension transparency).
// PHASE: 3.37.0 cp2 — Chuvadi.Pdf.Images. Clean-room, BCL-only, specs-only.
//        cp5 (D-708): size ceilings before allocation (F-1), partial-animation
//        and truncated-data reporting (O-1/O-2), and an animation budget (O-3).
// Decodes a GIF (87a/89a) into ImageFrame(s). Decode returns the first frame
// composited onto the logical screen; DecodeAll returns every frame.

using System;
using System.Collections.Generic;
using System.IO;
using Chuvadi.Pdf.Graphics;

namespace Chuvadi.Pdf.Images;

/// <summary>
/// Decodes a GIF image (87a or 89a) into an <see cref="ImageFrame"/>.
/// </summary>
/// <remarks>
/// A clean-room decoder written to the GIF89a specification: the logical screen
/// and colour tables, the variable-length-code LZW image data (Appendix F), the
/// optional four-pass row interlace, and the Graphic Control Extension's
/// transparent-colour index (which becomes a fully transparent alpha, so an
/// embedder turns it into a PDF soft mask). <see cref="Decode(byte[], ImageDecodeLimits, System.Action{string})"/> returns
/// the first frame placed on the logical screen; <see cref="DecodeAll(byte[], ImageDecodeLimits, System.Action{string})"/>
/// returns every frame of an animation, composited with its disposal method.
/// An image whose declared size exceeds <see cref="ImageDecodeLimits"/> is refused
/// before any allocation. Only the BCL is used.
/// </remarks>
public static class GifDecoder
{
    private const int MaxCodes = 4096;

    // The hardest ceiling: a single pixel buffer is width × height × 4 bytes and
    // must fit a .NET array. Beyond this, refuse regardless of ImageDecodeLimits.
    private static readonly long AbsoluteMaxPixels = Array.MaxLength / 4;

    // Four-pass interlace (GIF89a §20): starting row and row step per pass.
    private static readonly int[] InterlaceRowStart = { 0, 4, 2, 1 };
    private static readonly int[] InterlaceRowStep = { 8, 8, 4, 2 };

    /// <summary>Decodes the first frame of a GIF from a byte array.</summary>
    /// <param name="data">The complete GIF file bytes.</param>
    /// <param name="limits">Size ceilings; <see langword="null"/> uses <see cref="ImageDecodeLimits.Default"/>.</param>
    /// <param name="onWarning">Optional sink for non-fatal issues (truncated data); may be <see langword="null"/>.</param>
    /// <returns>The first frame, composited onto the logical screen.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="data"/> is null.</exception>
    /// <exception cref="ImageException">The bytes are not a decodable GIF, or the image exceeds <paramref name="limits"/>.</exception>
    public static ImageFrame Decode(byte[] data, ImageDecodeLimits? limits = null, Action<string>? onWarning = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        ImageDecodeLimits lim = limits ?? ImageDecodeLimits.Default;

        GifImage image = Parse(data, firstOnly: true, lim, onWarning);
        if (image.Frames.Count == 0)
        {
            throw new ImageException("GIF contains no image frames.");
        }

        return ComposeSingle(image, image.Frames[0], lim);
    }

    /// <summary>Decodes the first frame of a GIF from a stream.</summary>
    /// <param name="input">The stream positioned at the start of the GIF.</param>
    /// <param name="limits">Size ceilings; <see langword="null"/> uses <see cref="ImageDecodeLimits.Default"/>.</param>
    /// <param name="onWarning">Optional sink for non-fatal issues; may be <see langword="null"/>.</param>
    /// <returns>The first frame, composited onto the logical screen.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="input"/> is null.</exception>
    /// <exception cref="ImageException">The bytes are not a decodable GIF, or the image exceeds <paramref name="limits"/>.</exception>
    public static ImageFrame Decode(Stream input, ImageDecodeLimits? limits = null, Action<string>? onWarning = null)
    {
        ArgumentNullException.ThrowIfNull(input);

        using (MemoryStream ms = new MemoryStream())
        {
            input.CopyTo(ms);
            return Decode(ms.ToArray(), limits, onWarning);
        }
    }

    /// <summary>Decodes every frame of a GIF, composited onto the logical screen.</summary>
    /// <param name="data">The complete GIF file bytes.</param>
    /// <param name="limits">Size and frame-count ceilings; <see langword="null"/> uses <see cref="ImageDecodeLimits.Default"/>.</param>
    /// <param name="onWarning">
    /// Optional sink for non-fatal issues: a frame after the first that could not
    /// be decoded (the frames read so far are still returned) and truncated image
    /// data (the undecoded pixels are left transparent). May be <see langword="null"/>.
    /// </param>
    /// <returns>
    /// One <see cref="ImageFrame"/> per decodable image block, in order, each the
    /// full logical-screen image after that frame has been drawn and the previous
    /// frames composited per their GIF disposal methods (none/do-not-dispose,
    /// restore-to-background, restore-to-previous). A single-frame GIF returns one
    /// frame, identical to <see cref="Decode(byte[], ImageDecodeLimits, System.Action{string})"/>. If a frame <em>after</em>
    /// the first fails to decode, the frames up to it are returned and the failure
    /// is reported through <paramref name="onWarning"/> (3.37.0, D-708, O-1).
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="data"/> is null.</exception>
    /// <exception cref="ImageException">
    /// The bytes are not a decodable GIF, the first frame fails to decode, or the
    /// image or animation exceeds <paramref name="limits"/>.
    /// </exception>
    public static List<ImageFrame> DecodeAll(byte[] data, ImageDecodeLimits? limits = null, Action<string>? onWarning = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        ImageDecodeLimits lim = limits ?? ImageDecodeLimits.Default;

        GifImage image = Parse(data, firstOnly: false, lim, onWarning);
        if (image.Frames.Count == 0)
        {
            throw new ImageException("GIF contains no image frames.");
        }

        int w = image.Width > 0 ? image.Width : image.Frames[0].Width;
        int h = image.Height > 0 ? image.Height : image.Frames[0].Height;
        CheckPixelCeiling(w, h, lim, "GIF logical screen");

        // F-4 (3.37.0 cp8, D-731): bound the total work, which is frames × screen.
        // MaxPixels caps one frame and MaxFrames the count, but not their product,
        // so a tiny file with a large screen and many frames could demand
        // frames × screen bytes. Computed in 64-bit.
        long screenPixels = (long)w * h;

        // G-2 (D-755): the frame count is known the moment parsing finishes, so
        // refuse an over-budget animation up front — before the canvas is
        // allocated or any frame is composited. Previously only the per-frame
        // check below guarded this, so an over-budget file composited frame after
        // frame until the running total crossed the ceiling, allocating gigabytes
        // before it threw. Here frames × screen is checked once, up front, so an
        // over-budget file is refused with nothing composited.
        long totalPixels = (long)image.Frames.Count * screenPixels;
        if (totalPixels > lim.MaxTotalPixels)
        {
            throw new ImageException(
                $"GIF animation would decode {image.Frames.Count} × {w}×{h} = {totalPixels} pixels, "
                + $"beyond the total-pixel decode limit of {lim.MaxTotalPixels}.");
        }

        List<ImageFrame> result = new List<ImageFrame>(image.Frames.Count);
        PixelBuffer canvas = new PixelBuffer(w, h);

        // The per-frame check stays as a backstop to the up-front check above: the
        // running total is (snapshots so far) × screen pixels; refuse before the
        // next snapshot would cross the ceiling. Computed in 64-bit.
        foreach (GifFrame frame in image.Frames)
        {
            if ((result.Count + 1) * screenPixels > lim.MaxTotalPixels)
            {
                throw new ImageException(
                    $"GIF animation would decode {(result.Count + 1)} × {w}×{h} = "
                    + $"{(result.Count + 1) * screenPixels} pixels, beyond the total-pixel decode limit of "
                    + $"{lim.MaxTotalPixels}.");
            }

            // Disposal 3 (restore to previous) needs the canvas as it was before
            // this frame is drawn.
            byte[]? restorePoint = frame.DisposalMethod == 3 ? canvas.Pixels.ToArray() : null;

            BlitFrame(canvas, frame);
            result.Add(Snapshot(canvas));

            if (frame.DisposalMethod == 2)
            {
                ClearRect(canvas, frame);
            }
            else if (frame.DisposalMethod == 3 && restorePoint is not null)
            {
                RestoreBytes(canvas, restorePoint);
            }
        }

        return result;
    }

    // Refuses an image whose pixel count overflows a single array, or exceeds the
    // caller's ceiling, before anything is allocated (F-1 / O-3). Computed in long.
    private static void CheckPixelCeiling(long width, long height, ImageDecodeLimits limits, string what)
    {
        long pixels = width * height;
        if (width <= 0 || height <= 0)
        {
            throw new ImageException($"{what} has a non-positive size.");
        }

        if (pixels > AbsoluteMaxPixels || pixels > limits.MaxPixels)
        {
            throw new ImageException(
                $"{what} is {width}×{height} ({pixels} pixels), beyond the decode limit of {limits.MaxPixels} pixels.");
        }
    }

    // Copies the canvas into a fresh RGBA frame (the canvas keeps mutating).
    private static ImageFrame Snapshot(PixelBuffer canvas)
    {
        PixelBuffer copy = new PixelBuffer(canvas.Width, canvas.Height);
        for (int y = 0; y < canvas.Height; y++)
        {
            for (int x = 0; x < canvas.Width; x++)
            {
                (byte b, byte g, byte r, byte a) = canvas.GetPixelBgra(x, y);
                copy.SetPixelBgra(x, y, b, g, r, a);
            }
        }

        return new ImageFrame(copy, ImageColorFormat.Rgba32);
    }

    // Disposal 2 (restore to background): clear the frame's rectangle back to
    // transparent. This is a deliberate choice: GIF89a §23's literal wording says
    // "restore to the background colour", but modern decoders and browsers (and
    // Pillow since it dropped the Netscape-2/3 behaviour) clear to transparency,
    // which is what real animations expect and what suits PDF — a transparent area
    // shows the page behind the image rather than a solid block (3.37.0, D-702/D-708).
    private static void ClearRect(PixelBuffer canvas, GifFrame frame)
    {
        for (int y = 0; y < frame.Height; y++)
        {
            for (int x = 0; x < frame.Width; x++)
            {
                canvas.SetPixelBgra(frame.Left + x, frame.Top + y, 0, 0, 0, 0);
            }
        }
    }

    // Disposal 3: restore the canvas to a saved BGRA byte snapshot.
    private static void RestoreBytes(PixelBuffer canvas, byte[] bytes)
    {
        int w = canvas.Width;
        for (int i = 0; i * 4 + 3 < bytes.Length; i++)
        {
            int o = i * 4;
            canvas.SetPixelBgra(i % w, i / w, bytes[o], bytes[o + 1], bytes[o + 2], bytes[o + 3]);
        }
    }

    // ── A parsed GIF: logical screen plus its raw frames ────────────────────

    internal sealed class GifImage
    {
        internal int Width { get; init; }

        internal int Height { get; init; }

        internal byte[]? GlobalPalette { get; init; }

        internal int BackgroundIndex { get; init; }

        internal List<GifFrame> Frames { get; } = new List<GifFrame>();
    }

    // One image block with its own placement, palette, transparency and the
    // decoded, de-interlaced colour-index bytes (one per pixel, row-major).
    internal sealed class GifFrame
    {
        internal int Left { get; init; }

        internal int Top { get; init; }

        internal int Width { get; init; }

        internal int Height { get; init; }

        internal byte[] Palette { get; init; } = Array.Empty<byte>();

        internal int TransparentIndex { get; init; } = -1;

        internal int DisposalMethod { get; init; }

        internal byte[] Indices { get; init; } = Array.Empty<byte>();

        // Non-null only when the LZW data ended early (O-2): false entries are
        // pixels that were never decoded and must render transparent, not as a
        // palette colour. Aligned with Indices (de-interlaced the same way).
        internal bool[]? DecodedMask { get; init; }
    }

    // ── Block parsing (GIF89a §17–24) ───────────────────────────────────────

    internal static GifImage Parse(byte[] data, bool firstOnly, ImageDecodeLimits limits, Action<string>? onWarning)
    {
        // Any indexing past a truncated buffer, a bad Array.Copy length, or size
        // arithmetic that overflows is damaged input — report it as ImageException,
        // never let it escape raw.
        try
        {
            return ParseCore(data, firstOnly, limits, onWarning);
        }
        catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentException or OverflowException)
        {
            throw new ImageException("GIF data is truncated or malformed.", ex);
        }
    }

    private static GifImage ParseCore(byte[] data, bool firstOnly, ImageDecodeLimits limits, Action<string>? onWarning)
    {
        if (data.Length < 13 || data[0] != (byte)'G' || data[1] != (byte)'I' || data[2] != (byte)'F')
        {
            throw new ImageException("Not a GIF file (missing GIF signature).");
        }

        int pos = 6; // past the 6-byte signature + version
        int screenWidth = data[pos] | (data[pos + 1] << 8);
        int screenHeight = data[pos + 2] | (data[pos + 3] << 8);
        byte packed = data[pos + 4];
        int backgroundIndex = data[pos + 5];
        pos += 7;

        byte[]? globalPalette = null;
        if ((packed & 0x80) != 0)
        {
            int size = 2 << (packed & 0x07);
            globalPalette = ReadPalette(data, ref pos, size);
        }

        GifImage image = new GifImage
        {
            Width = screenWidth,
            Height = screenHeight,
            GlobalPalette = globalPalette,
            BackgroundIndex = backgroundIndex,
        };

        int pendingTransparent = -1;
        int pendingDisposal = 0;

        while (pos < data.Length)
        {
            byte block = data[pos++];
            if (block == 0x3B)
            {
                break; // trailer
            }

            if (block == 0x21)
            {
                // Extension. 0xF9 is the Graphic Control Extension; others skip.
                byte label = data[pos++];
                if (label == 0xF9)
                {
                    int blockSize = data[pos++];
                    byte gcePacked = data[pos];
                    pendingDisposal = (gcePacked >> 2) & 0x07;
                    bool hasTransparent = (gcePacked & 0x01) != 0;
                    int transparentIndex = data[pos + 3];
                    pendingTransparent = hasTransparent ? transparentIndex : -1;
                    pos += blockSize; // step over the 4 data bytes
                    SkipSubBlocks(data, ref pos);
                }
                else
                {
                    SkipSubBlocks(data, ref pos);
                }

                continue;
            }

            if (block == 0x2C)
            {
                // O-3: refuse a runaway frame count with a clear error.
                if (!firstOnly && image.Frames.Count >= limits.MaxFrames)
                {
                    throw new ImageException($"GIF has more than {limits.MaxFrames} frames (the decode limit).");
                }

                // O-1: a frame after the first that fails to decode does not lose
                // the frames already read — stop, report, and return them. The
                // first frame failing is fatal (there is nothing to return).
                GifFrame frame;
                try
                {
                    frame = ReadImage(data, ref pos, image, pendingTransparent, pendingDisposal, limits, onWarning);
                }
                catch (Exception ex) when (image.Frames.Count > 0
                    && ex is ImageException or IndexOutOfRangeException or ArgumentException or OverflowException)
                {
                    onWarning?.Invoke(
                        $"GIF frame {image.Frames.Count} could not be decoded ({ex.Message}); the earlier frames are kept.");
                    break;
                }

                image.Frames.Add(frame);
                pendingTransparent = -1;
                pendingDisposal = 0;

                if (firstOnly)
                {
                    break;
                }

                continue;
            }

            // Unknown block byte. If we have already decoded whole frames and are
            // reading the full animation, treat this as the end of the usable data
            // — e.g. a second GIF concatenated after the first without a trailer,
            // whose header byte lands here — keep the good frames and report it,
            // rather than discarding everything (3.37.0 cp8, D-731; extends O-1 to
            // trailing junk after a complete frame). The first-frame-only path and
            // a stream with no good frame yet still fail.
            if (!firstOnly && image.Frames.Count > 0)
            {
                onWarning?.Invoke(
                    $"GIF has unexpected data (block byte 0x{block:X2}) after a complete frame; "
                    + "treating it as the end of the file and keeping the earlier frames.");
                break;
            }

            throw new ImageException($"Unexpected GIF block byte 0x{block:X2}.");
        }

        return image;
    }

    private static GifFrame ReadImage(
        byte[] data, ref int pos, GifImage image, int transparentIndex, int disposal,
        ImageDecodeLimits limits, Action<string>? onWarning)
    {
        int left = data[pos] | (data[pos + 1] << 8);
        int top = data[pos + 2] | (data[pos + 3] << 8);
        int width = data[pos + 4] | (data[pos + 5] << 8);
        int height = data[pos + 6] | (data[pos + 7] << 8);
        byte packed = data[pos + 8];
        pos += 9;

        bool interlaced = (packed & 0x40) != 0;
        byte[]? localPalette = null;
        if ((packed & 0x80) != 0)
        {
            int size = 2 << (packed & 0x07);
            localPalette = ReadPalette(data, ref pos, size);
        }

        byte[] palette = localPalette ?? image.GlobalPalette
            ?? throw new ImageException("GIF image has neither a local nor a global colour table.");

        // F-1 / O-3: refuse an oversized frame before allocating its index buffer.
        CheckPixelCeiling(width, height, limits, "GIF image");
        int pixelCount = width * height;

        int minCodeSize = data[pos++];
        byte[] lzw = ReadImageData(data, ref pos);
        byte[] indices = DecodeLzw(lzw, minCodeSize, pixelCount, out int decodedCount);

        // O-2: the LZW data ended before filling the frame. Leave the undecoded
        // pixels transparent (not a made-up palette colour) and report it.
        bool[]? mask = null;
        if (decodedCount < pixelCount)
        {
            mask = new bool[pixelCount];
            for (int i = 0; i < decodedCount; i++)
            {
                mask[i] = true;
            }

            onWarning?.Invoke(
                $"GIF image data ended early: {decodedCount} of {pixelCount} pixels decoded; the rest are left transparent.");
        }

        if (interlaced)
        {
            indices = Deinterlace(indices, width, height);
            if (mask is not null)
            {
                mask = DeinterlaceMask(mask, width, height);
            }
        }

        return new GifFrame
        {
            Left = left,
            Top = top,
            Width = width,
            Height = height,
            Palette = palette,
            TransparentIndex = transparentIndex,
            DisposalMethod = disposal,
            Indices = indices,
            DecodedMask = mask,
        };
    }

    private static byte[] ReadPalette(byte[] data, ref int pos, int entries)
    {
        int bytes = entries * 3;
        if (pos + bytes > data.Length)
        {
            throw new ImageException("GIF colour table is truncated.");
        }

        byte[] palette = new byte[bytes];
        Array.Copy(data, pos, palette, 0, bytes);
        pos += bytes;
        return palette;
    }

    // Concatenates the length-prefixed data sub-blocks into one buffer.
    private static byte[] ReadImageData(byte[] data, ref int pos)
    {
        List<byte> buffer = new List<byte>();
        while (pos < data.Length)
        {
            int len = data[pos++];
            if (len == 0)
            {
                break;
            }

            if (pos + len > data.Length)
            {
                throw new ImageException("GIF image data sub-block is truncated.");
            }

            for (int i = 0; i < len; i++)
            {
                buffer.Add(data[pos + i]);
            }

            pos += len;
        }

        return buffer.ToArray();
    }

    private static void SkipSubBlocks(byte[] data, ref int pos)
    {
        while (pos < data.Length)
        {
            int len = data[pos++];
            if (len == 0)
            {
                break;
            }

            pos += len;
        }
    }

    // ── LZW decode (GIF89a Appendix F): variable-width, LSB-first ───────────

    private static byte[] DecodeLzw(byte[] data, int minCodeSize, int pixelCount, out int decodedCount)
    {
        if (minCodeSize < 2 || minCodeSize > 8)
        {
            throw new ImageException($"Invalid GIF LZW minimum code size {minCodeSize}.");
        }

        int clearCode = 1 << minCodeSize;
        int endCode = clearCode + 1;

        int[] prefix = new int[MaxCodes];
        byte[] suffix = new byte[MaxCodes];
        byte[] stack = new byte[MaxCodes];

        for (int i = 0; i < clearCode; i++)
        {
            prefix[i] = -1;
            suffix[i] = (byte)i;
        }

        byte[] output = new byte[pixelCount];
        int outPos = 0;

        int codeSize = minCodeSize + 1;
        int available = clearCode + 2;
        int oldCode = -1;
        int firstByte = 0;
        int stackTop = 0;

        int bitBuffer = 0;
        int bitCount = 0;
        int dataIndex = 0;

        while (outPos < pixelCount)
        {
            // Read one variable-width code, LSB-first across the byte stream.
            while (bitCount < codeSize)
            {
                if (dataIndex >= data.Length)
                {
                    // Data exhausted before the end code; stop with what we have.
                    decodedCount = outPos;
                    return output;
                }

                bitBuffer |= data[dataIndex++] << bitCount;
                bitCount += 8;
            }

            int code = bitBuffer & ((1 << codeSize) - 1);
            bitBuffer >>= codeSize;
            bitCount -= codeSize;

            if (code == endCode)
            {
                break;
            }

            if (code == clearCode)
            {
                codeSize = minCodeSize + 1;
                available = clearCode + 2;
                oldCode = -1;
                continue;
            }

            if (oldCode == -1)
            {
                // First code after a clear is always a root.
                if (code >= clearCode)
                {
                    throw new ImageException("GIF LZW stream starts with a non-root code.");
                }

                firstByte = suffix[code];
                output[outPos++] = suffix[code];
                oldCode = code;
                continue;
            }

            int inCode = code;
            if (code >= available)
            {
                // Not yet in the table (the KwKwK case): emit the previous
                // string followed by its own first byte.
                stack[stackTop++] = (byte)firstByte;
                code = oldCode;
            }

            while (code >= clearCode)
            {
                if (stackTop >= stack.Length || code < 0)
                {
                    throw new ImageException("Corrupt GIF LZW code chain.");
                }

                stack[stackTop++] = suffix[code];
                code = prefix[code];
            }

            firstByte = suffix[code];
            stack[stackTop++] = (byte)firstByte;

            if (available < MaxCodes)
            {
                prefix[available] = oldCode;
                suffix[available] = (byte)firstByte;
                available++;

                if (available == (1 << codeSize) && codeSize < 12)
                {
                    codeSize++;
                }
            }

            oldCode = inCode;

            while (stackTop > 0 && outPos < pixelCount)
            {
                output[outPos++] = stack[--stackTop];
            }
        }

        decodedCount = outPos;
        return output;
    }

    private static byte[] Deinterlace(byte[] indices, int width, int height)
    {
        byte[] result = new byte[indices.Length];
        int srcRow = 0;
        for (int pass = 0; pass < 4; pass++)
        {
            for (int y = InterlaceRowStart[pass]; y < height; y += InterlaceRowStep[pass])
            {
                Array.Copy(indices, srcRow * width, result, y * width, width);
                srcRow++;
            }
        }

        return result;
    }

    // De-interlaces the decoded-pixel mask the same way as the index data, so a
    // truncated interlaced frame's undecoded pixels stay marked after reordering.
    private static bool[] DeinterlaceMask(bool[] mask, int width, int height)
    {
        bool[] result = new bool[mask.Length];
        int srcRow = 0;
        for (int pass = 0; pass < 4; pass++)
        {
            for (int y = InterlaceRowStart[pass]; y < height; y += InterlaceRowStep[pass])
            {
                Array.Copy(mask, srcRow * width, result, y * width, width);
                srcRow++;
            }
        }

        return result;
    }

    // ── Composition ─────────────────────────────────────────────────────────

    // Places a single frame on the logical screen. Pixels the frame does not
    // cover, and the frame's transparent-index pixels, are fully transparent.
    private static ImageFrame ComposeSingle(GifImage image, GifFrame frame, ImageDecodeLimits limits)
    {
        int w = image.Width > 0 ? image.Width : frame.Width;
        int h = image.Height > 0 ? image.Height : frame.Height;
        CheckPixelCeiling(w, h, limits, "GIF logical screen");
        PixelBuffer buffer = new PixelBuffer(w, h);

        bool coversScreen = frame.Left == 0 && frame.Top == 0 && frame.Width == w && frame.Height == h;
        bool hasAlpha = frame.TransparentIndex >= 0 || frame.DecodedMask is not null || !coversScreen;

        BlitFrame(buffer, frame);

        ImageColorFormat format = hasAlpha ? ImageColorFormat.Rgba32 : ImageColorFormat.Rgb24;
        return new ImageFrame(buffer, format);
    }

    // Draws a frame's pixels onto the buffer at its offset. A transparent-index
    // pixel, or an undecoded pixel (truncated data, O-2), is left untouched (so
    // the buffer's existing content shows through — transparent for a fresh
    // buffer, the prior frame during disposal composition).
    internal static void BlitFrame(PixelBuffer buffer, GifFrame frame)
    {
        int paletteEntries = frame.Palette.Length / 3;
        bool[]? mask = frame.DecodedMask;
        for (int y = 0; y < frame.Height; y++)
        {
            for (int x = 0; x < frame.Width; x++)
            {
                int pos = (y * frame.Width) + x;
                if (mask is not null && !mask[pos])
                {
                    continue;
                }

                int index = frame.Indices[pos];
                if (index == frame.TransparentIndex)
                {
                    continue;
                }

                byte r = 0, g = 0, b = 0;
                if (index < paletteEntries)
                {
                    int p = index * 3;
                    r = frame.Palette[p];
                    g = frame.Palette[p + 1];
                    b = frame.Palette[p + 2];
                }

                buffer.SetPixelBgra(frame.Left + x, frame.Top + y, b, g, r, 255);
            }
        }
    }
}
