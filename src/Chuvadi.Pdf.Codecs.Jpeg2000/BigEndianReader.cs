// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 1
// A bounds-checked big-endian cursor over the codestream bytes. JPEG 2000 is
// big-endian throughout (T.800 §A.1).

using System;

namespace Chuvadi.Pdf.Codecs.Jpeg2000;

/// <summary>
/// A forward, bounds-checked big-endian reader over a byte buffer. Every read
/// past the end throws <see cref="Jpeg2000Exception"/> rather than returning
/// garbage, so a truncated codestream fails cleanly.
/// </summary>
public sealed class BigEndianReader
{
    private readonly byte[] _data;

    /// <summary>Initialises a reader over <paramref name="data"/>.</summary>
    /// <param name="data">The buffer to read. Not copied.</param>
    public BigEndianReader(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        _data = data;
    }

    /// <summary>Gets the total length of the buffer.</summary>
    public int Length => _data.Length;

    /// <summary>Gets or sets the current read position.</summary>
    public int Position { get; set; }

    /// <summary>Gets the number of bytes remaining from the current position.</summary>
    public int Remaining => _data.Length - Position;

    /// <summary>Reads one unsigned byte.</summary>
    public byte ReadByte()
    {
        Require(1);
        return _data[Position++];
    }

    /// <summary>Reads a big-endian unsigned 16-bit value.</summary>
    public int ReadUInt16()
    {
        Require(2);
        int v = (_data[Position] << 8) | _data[Position + 1];
        Position += 2;
        return v;
    }

    /// <summary>Reads a big-endian unsigned 32-bit value.</summary>
    public uint ReadUInt32()
    {
        Require(4);
        uint v = ((uint)_data[Position] << 24)
            | ((uint)_data[Position + 1] << 16)
            | ((uint)_data[Position + 2] << 8)
            | _data[Position + 3];
        Position += 4;
        return v;
    }

    /// <summary>Reads a big-endian unsigned 64-bit value.</summary>
    public ulong ReadUInt64()
    {
        ulong hi = ReadUInt32();
        ulong lo = ReadUInt32();
        return (hi << 32) | lo;
    }

    /// <summary>Advances the position by <paramref name="count"/> bytes.</summary>
    /// <param name="count">The number of bytes to skip. Must be non-negative.</param>
    public void Skip(int count)
    {
        if (count < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(count));
        }

        Require(count);
        Position += count;
    }

    /// <summary>Peeks a big-endian unsigned 16-bit value without advancing.</summary>
    public int PeekUInt16()
    {
        Require(2);
        return (_data[Position] << 8) | _data[Position + 1];
    }

    /// <summary>
    /// Reads a big-endian unsigned 16-bit value at an absolute index without
    /// moving the cursor. Throws if the index is out of range.
    /// </summary>
    /// <param name="index">The absolute byte offset.</param>
    public int PeekUInt16At(int index)
    {
        if (index < 0 || index + 2 > _data.Length)
        {
            throw new Jpeg2000Exception("PeekUInt16At out of range.");
        }

        return (_data[index] << 8) | _data[index + 1];
    }

    private void Require(int count)
    {
        if (Position + (long)count > _data.Length)
        {
            throw new Jpeg2000Exception("Truncated JPEG 2000 codestream: read past the end of the buffer.");
        }
    }
}
