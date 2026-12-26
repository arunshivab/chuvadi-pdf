// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// 3.37.0 cp5 (D-708): input-hardening for the image decoders.
//   F-1  a tiny file that declares a huge size is refused before any allocation
//        (GIF logical screen + GIF image descriptor + PNG IHDR), computed in 64
//        bits; PixelBuffer has a last-ditch guard.
//   O-1  DecodeAll returns the frames decoded so far and reports a later frame
//        that fails, instead of discarding everything.
//   O-2  truncated image data leaves the undecoded pixels transparent and reports
//        it, instead of silently filling an opaque colour.
//   O-3  a frame/pixel budget stops a runaway animation with a clear error by
//        default, and the budget is raised through ImageDecodeLimits.
// GIF byte sequences are hand-built here so the declared sizes are exact; the LZW
// payloads are the minimal clear/index/end streams for the stated pixel counts.

using System.IO;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Images.Tests;

public sealed class ImageDecodeHardeningTests
{
    private static readonly string GifFixtureDir =
        Path.Combine(System.AppContext.BaseDirectory, "Fixtures", "Gif");

    private static byte[] GifFixture(string name) => File.ReadAllBytes(Path.Combine(GifFixtureDir, name));

    // ── F-1: GIF image descriptor declaring a huge frame ────────────────────

    [Fact]
    public void Decode_GifFrameDeclaringHugeSize_IsRefusedWithoutAllocating()
    {
        // 40000×40000 = 1.6e9 pixels, far past the default ceiling. The refusal
        // happens in ReadImage before the pixel buffer is sized, so it is instant.
        byte[] gif = BuildGif(screenWidth: 1, screenHeight: 1, frames: new[] { Frame(1, 1, OnePixelLzw) },
            overrideFirstFrameSize: (40000, 40000));

        System.Action act = () => GifDecoder.Decode(gif);

        act.Should().Throw<ImageException>().WithMessage("*40000*");
    }

    // ── F-1: GIF logical screen declaring a huge canvas ─────────────────────

    [Fact]
    public void Decode_GifScreenDeclaringHugeSize_IsRefused()
    {
        // The frame itself is a valid 1×1, but the logical screen claims 40000².
        byte[] gif = BuildGif(screenWidth: 40000, screenHeight: 40000, frames: new[] { Frame(1, 1, OnePixelLzw) });

        System.Action act = () => GifDecoder.Decode(gif);

        act.Should().Throw<ImageException>().WithMessage("*40000*");
    }

    // ── F-1: PNG IHDR declaring a huge image ────────────────────────────────

    [Fact]
    public void Decode_PngHeaderDeclaringHugeSize_IsRefusedNotOverflow()
    {
        // A tiny file whose IHDR claims 65535×65535 must fail with ImageException
        // from the header, never OverflowException or a multi-gigabyte allocation.
        byte[] png = BuildPngHeaderOnly(65535, 65535);

        System.Action act = () => PngDecoder.Decode(png);

        act.Should().Throw<ImageException>().WithMessage("*65535*");
    }

    // ── F-1: PixelBuffer last-ditch overflow guard ──────────────────────────

    [Fact]
    public void PixelBuffer_DimensionsOverflowingArrayLength_Throw()
    {
        // 40000×40000×4 bytes overflows a .NET array; the int multiply would wrap
        // to a small positive length without the 64-bit guard.
        System.Action act = () => new Chuvadi.Pdf.Graphics.PixelBuffer(40000, 40000);

        act.Should().Throw<System.ArgumentOutOfRangeException>();
    }

    // ── O-1: a later frame fails → earlier frames kept and reported ─────────

    [Fact]
    public void DecodeAll_LaterFrameUndecodable_ReturnsEarlierFramesAndWarns()
    {
        // Frame 0 is a valid 1×1; frame 1's descriptor declares 40000² so it is
        // refused mid-animation. The first frame must survive; the failure must be
        // reported rather than swallowed.
        byte[] gif = BuildGif(
            screenWidth: 1, screenHeight: 1,
            frames: new[] { Frame(1, 1, OnePixelLzw), Frame(40000, 40000, OnePixelLzw) });

        System.Collections.Generic.List<string> warnings = new System.Collections.Generic.List<string>();
        System.Collections.Generic.List<ImageFrame> frames = GifDecoder.DecodeAll(gif, limits: null, onWarning: warnings.Add);

        frames.Count.Should().Be(1);
        warnings.Should().ContainSingle().Which.Should().Contain("frame 1");
    }

    [Fact]
    public void DecodeAll_FirstFrameUndecodable_Throws()
    {
        // With nothing good to return, the first frame failing is fatal.
        byte[] gif = BuildGif(screenWidth: 1, screenHeight: 1, frames: new[] { Frame(40000, 40000, OnePixelLzw) });

        System.Action act = () => GifDecoder.DecodeAll(gif);

        act.Should().Throw<ImageException>();
    }

    // ── O-2: truncated image data → transparent, not a made-up colour ───────

    [Fact]
    public void Decode_TruncatedImageData_LeavesPixelsTransparentAndWarns()
    {
        // A 2×2 frame whose LZW stream is just clear+end: zero pixels decoded. The
        // four pixels must be fully transparent (alpha 0), and it must be reported.
        byte[] gif = BuildGif(screenWidth: 2, screenHeight: 2, frames: new[] { Frame(2, 2, EmptyLzw) });

        System.Collections.Generic.List<string> warnings = new System.Collections.Generic.List<string>();
        ImageFrame frame = GifDecoder.Decode(gif, limits: null, onWarning: warnings.Add);

        for (int y = 0; y < 2; y++)
        {
            for (int x = 0; x < 2; x++)
            {
                frame.Pixels.GetPixelBgra(x, y).A.Should().Be(0, "undecoded pixel ({0},{1}) must be transparent", x, y);
            }
        }

        warnings.Should().ContainSingle().Which.Should().Contain("ended early");
    }

    // ── O-3: a frame / pixel budget, default-on and caller-raisable ─────────

    [Fact]
    public void DecodeAll_FrameCountOverBudget_ThrowsByDefault()
    {
        byte[] anim = GifFixture("anim.gif"); // four frames

        System.Action act = () => GifDecoder.DecodeAll(anim, new ImageDecodeLimits { MaxFrames = 2 });

        act.Should().Throw<ImageException>().WithMessage("*frames*");
    }

    [Fact]
    public void DecodeAll_FrameBudgetRaised_DecodesAllFrames()
    {
        byte[] anim = GifFixture("anim.gif");

        System.Collections.Generic.List<ImageFrame> frames =
            GifDecoder.DecodeAll(anim, new ImageDecodeLimits { MaxFrames = 100 });

        frames.Count.Should().Be(4);
    }

    [Fact]
    public void Decode_PixelCountOverBudget_Throws()
    {
        // The plain fixture is larger than one pixel; a one-pixel ceiling refuses it.
        byte[] gif = GifFixture("gplain.gif");

        System.Action act = () => GifDecoder.Decode(gif, new ImageDecodeLimits { MaxPixels = 1 });

        act.Should().Throw<ImageException>();
    }

    // ── F-4: total animation pixel budget (frames × screen) ─────────────────

    [Fact]
    public void DecodeAll_TotalPixelsOverBudget_Throws()
    {
        // 6 one-pixel frames on a 100×100 screen = 6 × 10,000 px of composited
        // work. Each frame (1 px) is within MaxPixels and the count is within
        // MaxFrames, but the product crosses a 30,000-pixel total budget, so the
        // 4th frame is refused (F-4). Before cp8 nothing bounded frames × screen.
        GifFrameSpec[] six =
        {
            Frame(1, 1, OnePixelLzw), Frame(1, 1, OnePixelLzw), Frame(1, 1, OnePixelLzw),
            Frame(1, 1, OnePixelLzw), Frame(1, 1, OnePixelLzw), Frame(1, 1, OnePixelLzw),
        };
        byte[] gif = BuildGif(screenWidth: 100, screenHeight: 100, frames: six);

        System.Action act = () => GifDecoder.DecodeAll(gif, new ImageDecodeLimits { MaxTotalPixels = 30_000 });

        act.Should().Throw<ImageException>().WithMessage("*total-pixel*");
    }

    [Fact]
    public void DecodeAll_WithinTotalPixelBudget_DecodesAllFrames()
    {
        GifFrameSpec[] three = { Frame(1, 1, OnePixelLzw), Frame(1, 1, OnePixelLzw), Frame(1, 1, OnePixelLzw) };
        byte[] gif = BuildGif(screenWidth: 100, screenHeight: 100, frames: three);

        System.Collections.Generic.List<ImageFrame> frames =
            GifDecoder.DecodeAll(gif, new ImageDecodeLimits { MaxTotalPixels = 1_000_000 });

        frames.Count.Should().Be(3);
    }

    [Fact]
    public void DecodeAll_TotalPixelsOverBudget_RefusedUpFrontWithoutLargeAllocation()
    {
        // G-2 (D-755): an over-budget animation is refused the moment the frame
        // count is known — before the canvas is allocated or any frame composited.
        // 48 one-pixel frames on a 256×256 screen cross a 2,000,000-pixel budget
        // (48 × 65,536 = 3,145,728). The up-front check throws having composited
        // nothing; before D-755 the per-frame backstop composited ~30 screen-sized
        // snapshots (~7.9 MB) before refusing. Assert the throwing call allocates
        // well under that bound — one the old per-frame-only path would exceed.
        GifFrameSpec[] many = new GifFrameSpec[48];
        for (int i = 0; i < many.Length; i++)
        {
            many[i] = Frame(1, 1, OnePixelLzw);
        }

        byte[] gif = BuildGif(screenWidth: 256, screenHeight: 256, frames: many);
        ImageDecodeLimits limits = new ImageDecodeLimits { MaxTotalPixels = 2_000_000 };

        // T-1 (D-765): measure this thread's allocations, not the whole process's.
        // DecodeAll runs on the calling thread, so GetAllocatedBytesForCurrentThread
        // isolates it from images another xUnit class decodes in parallel —
        // GetTotalAllocatedBytes counts every thread and made this test flaky.
        long before = System.GC.GetAllocatedBytesForCurrentThread();
        System.Action act = () => GifDecoder.DecodeAll(gif, limits);
        act.Should().Throw<ImageException>().WithMessage("*total-pixel*");
        long allocated = System.GC.GetAllocatedBytesForCurrentThread() - before;

        allocated.Should().BeLessThan(
            2_000_000,
            "the over-budget animation is refused up front, before any screen-sized frame is composited");
    }

    // ── Concatenated GIFs: keep the good frames of the first ────────────────

    [Fact]
    public void DecodeAll_TwoGifsJoinedWithoutTrailer_KeepsFirstAndWarns()
    {
        // Two GIFs concatenated, the first with its trailer removed, so the
        // second's header byte lands where a block is expected. DecodeAll must
        // keep the first GIF's frame and report the trailing data, instead of
        // throwing the whole thing away (D-731, extends O-1). Before cp8 it threw.
        byte[] first = BuildGif(screenWidth: 1, screenHeight: 1, frames: new[] { Frame(1, 1, OnePixelLzw) });
        byte[] second = BuildGif(screenWidth: 1, screenHeight: 1, frames: new[] { Frame(1, 1, OnePixelLzw) });
        byte[] firstNoTrailer = first[..^1]; // drop the 0x3B trailer
        byte[] joined = new byte[firstNoTrailer.Length + second.Length];
        System.Array.Copy(firstNoTrailer, 0, joined, 0, firstNoTrailer.Length);
        System.Array.Copy(second, 0, joined, firstNoTrailer.Length, second.Length);

        System.Collections.Generic.List<string> warnings = new System.Collections.Generic.List<string>();
        System.Collections.Generic.List<ImageFrame> frames = GifDecoder.DecodeAll(joined, limits: null, onWarning: warnings.Add);

        frames.Count.Should().Be(1, "the first GIF's frame is kept");
        warnings.Should().ContainSingle().Which.Should().Contain("unexpected data");
    }

    // ── GIF / PNG byte builders ─────────────────────────────────────────────

    // LZW for a single pixel of palette index 0 (minCodeSize 2): clear, 0, end.
    private static readonly byte[] OnePixelLzw = { 0x02, 0x02, 0x44, 0x01, 0x00 };

    // LZW that emits no pixels (minCodeSize 2): clear, end.
    private static readonly byte[] EmptyLzw = { 0x02, 0x01, 0x2C, 0x00 };

    private readonly struct GifFrameSpec
    {
        public GifFrameSpec(int width, int height, byte[] lzw)
        {
            Width = width;
            Height = height;
            Lzw = lzw;
        }

        public int Width { get; }

        public int Height { get; }

        public byte[] Lzw { get; }
    }

    private static GifFrameSpec Frame(int width, int height, byte[] lzw) => new GifFrameSpec(width, height, lzw);

    // Builds a GIF89a with a 2-entry global colour table and the given frames. When
    // overrideFirstFrameSize is set, the first frame's descriptor advertises that
    // size while still carrying the real LZW (used to test the size guard).
    private static byte[] BuildGif(
        int screenWidth, int screenHeight, GifFrameSpec[] frames, (int W, int H)? overrideFirstFrameSize = null)
    {
        System.Collections.Generic.List<byte> b = new System.Collections.Generic.List<byte>();
        b.AddRange(new byte[] { (byte)'G', (byte)'I', (byte)'F', (byte)'8', (byte)'9', (byte)'a' });
        AddUInt16(b, screenWidth);
        AddUInt16(b, screenHeight);
        b.Add(0x80); // global colour table present, 2 entries
        b.Add(0x00); // background colour index
        b.Add(0x00); // pixel aspect ratio
        b.AddRange(new byte[] { 0x00, 0x00, 0x00, 0xFF, 0xFF, 0xFF }); // GCT: black, white

        for (int i = 0; i < frames.Length; i++)
        {
            GifFrameSpec f = frames[i];
            int w = f.Width;
            int h = f.Height;
            if (i == 0 && overrideFirstFrameSize is { } ov)
            {
                w = ov.W;
                h = ov.H;
            }

            b.Add(0x2C); // image separator
            AddUInt16(b, 0); // left
            AddUInt16(b, 0); // top
            AddUInt16(b, w);
            AddUInt16(b, h);
            b.Add(0x00); // packed: no local colour table, not interlaced
            b.AddRange(f.Lzw);
        }

        b.Add(0x3B); // trailer
        return b.ToArray();
    }

    private static void AddUInt16(System.Collections.Generic.List<byte> b, int value)
    {
        b.Add((byte)(value & 0xFF));
        b.Add((byte)((value >> 8) & 0xFF));
    }

    // A PNG with only the signature, an IHDR advertising the given size, a stub
    // IDAT and IEND. The size guard rejects it before the IDAT is ever inflated.
    private static byte[] BuildPngHeaderOnly(int width, int height)
    {
        System.Collections.Generic.List<byte> b = new System.Collections.Generic.List<byte>();
        b.AddRange(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });

        byte[] ihdr = new byte[13];
        WriteUInt32Be(ihdr, 0, (uint)width);
        WriteUInt32Be(ihdr, 4, (uint)height);
        ihdr[8] = 8;  // bit depth
        ihdr[9] = 2;  // colour type (truecolour)
        ihdr[10] = 0; // compression
        ihdr[11] = 0; // filter
        ihdr[12] = 0; // interlace
        AddChunk(b, "IHDR", ihdr);
        AddChunk(b, "IDAT", new byte[] { 0x78, 0x01 }); // never inflated
        AddChunk(b, "IEND", System.Array.Empty<byte>());
        return b.ToArray();
    }

    private static void AddChunk(System.Collections.Generic.List<byte> b, string type, byte[] data)
    {
        byte[] len = new byte[4];
        WriteUInt32Be(len, 0, (uint)data.Length);
        b.AddRange(len);

        byte[] typeBytes = { (byte)type[0], (byte)type[1], (byte)type[2], (byte)type[3] };
        b.AddRange(typeBytes);
        b.AddRange(data);

        byte[] crcInput = new byte[typeBytes.Length + data.Length];
        System.Array.Copy(typeBytes, 0, crcInput, 0, typeBytes.Length);
        System.Array.Copy(data, 0, crcInput, typeBytes.Length, data.Length);
        byte[] crc = new byte[4];
        WriteUInt32Be(crc, 0, Crc32(crcInput));
        b.AddRange(crc);
    }

    private static void WriteUInt32Be(byte[] buffer, int offset, uint value)
    {
        buffer[offset] = (byte)((value >> 24) & 0xFF);
        buffer[offset + 1] = (byte)((value >> 16) & 0xFF);
        buffer[offset + 2] = (byte)((value >> 8) & 0xFF);
        buffer[offset + 3] = (byte)(value & 0xFF);
    }

    // Standard CRC-32 (ISO 3309 / PNG Annex D), polynomial 0xEDB88320.
    private static uint Crc32(byte[] data)
    {
        uint crc = 0xFFFFFFFFu;
        foreach (byte value in data)
        {
            crc ^= value;
            for (int k = 0; k < 8; k++)
            {
                uint mask = (uint)-(int)(crc & 1u);
                crc = (crc >> 1) ^ (0xEDB88320u & mask);
            }
        }

        return crc ^ 0xFFFFFFFFu;
    }
}
