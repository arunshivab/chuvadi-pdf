// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  Adobe Technical Note #5176 — CFF File Format
//        Adobe Technical Note #5177 — Type 2 Charstring Format
// PHASE: 3.38.0 (D-1074) — a Type 1 program as an OpenType font, so that an SVG
//        can embed it.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Chuvadi.Pdf.Graphics;
using Path = Chuvadi.Pdf.Graphics.Path;

namespace Chuvadi.Pdf.Fonts.Rendering;

/// <summary>
/// The glyphs a Type 1 font draws for its character codes, and an OpenType font
/// made of them. Browsers cannot read a Type 1 program.
/// </summary>
/// <remarks>
/// The outlines are the ones the raster renderer draws, written out as Type 2
/// charstrings: accented letters built from two glyphs are one outline, and hints
/// are left out. Coordinates are kept to 1/65536 of a unit.
/// </remarks>
internal sealed class Type1Converter
{
    private const int StandardStrings = 391;

    // defaultWidthX and nominalWidthX, both 0: every charstring gives its own width.
    private static readonly byte[] PrivateDict = { 139, 20, 139, 21 };

    private readonly List<(string Name, Path Outline, double Advance)> _glyphs = new List<(string, Path, double)>();
    private readonly Dictionary<int, int> _glyphByCode = new Dictionary<int, int>();
    private readonly int _unitsPerEm;

    /// <summary>Reads the glyphs of <paramref name="font"/>'s 256 codes.</summary>
    internal Type1Converter(Type1FontRenderer font)
    {
        _unitsPerEm = font.UnitsPerEm;
        _glyphs.Add((".notdef", new Path(), 0));
        Dictionary<string, int> byName = new Dictionary<string, int>(StringComparer.Ordinal) { [".notdef"] = 0 };
        for (int code = 0; code < 256; code++)
        {
            if (font.GetGlyphName(code) is not string name)
            {
                continue;
            }

            if (!byName.TryGetValue(name, out int glyph))
            {
                Path outline;
                double advance;
                try
                {
                    outline = font.GetGlyphPath(code, _unitsPerEm, out advance);
                }
                catch (Exception ex) when (!Chuvadi.Pdf.Primitives.PdfWorkScope.IsAbort(ex))
                {
                    // A damaged charstring: this glyph is left out.
                    continue;
                }

                glyph = _glyphs.Count;
                byName.Add(name, glyph);
                _glyphs.Add((name, outline, advance));
            }

            _glyphByCode[code] = glyph;
        }
    }

    /// <summary>The glyph id of each code that has a glyph.</summary>
    internal IReadOnlyDictionary<int, int> GlyphByCode => _glyphByCode;

    /// <summary>The outline of a glyph id.</summary>
    internal GlyphOutline GetGlyphOutline(int glyph) => new GlyphOutline(
        _glyphs[glyph].Outline,
        new GlyphMetrics((int)Math.Round(_glyphs[glyph].Advance), 0, _unitsPerEm, default));

    /// <summary>The OpenType font, with a cmap for <paramref name="characterToGlyph"/>.</summary>
    internal byte[] ToOpenType(IReadOnlyDictionary<int, int> characterToGlyph, string postScriptName, bool isBold, bool isItalic)
    {
        byte[] cff = BuildCff();
        return OpenTypeFontBuilder.Build(cff, new CffLoader(cff), characterToGlyph, postScriptName, isBold, isItalic);
    }

    // ── CFF ───────────────────────────────────────────────────────────────

    private byte[] BuildCff()
    {
        List<byte[]> strings = new List<byte[]>();
        MemoryStream charset = new MemoryStream();
        charset.WriteByte(0);   // format 0: one string id for each glyph after .notdef
        List<byte[]> charStrings = new List<byte[]>(_glyphs.Count);
        foreach ((string name, Path outline, double advance) in _glyphs)
        {
            charStrings.Add(CharString(outline, advance));
            if (charStrings.Count > 1)
            {
                WriteU16(charset, StringId(name, strings));
            }
        }

        byte[] nameIndex = Index(new List<byte[]> { Encoding.ASCII.GetBytes("Type1") });
        byte[] stringIndex = Index(strings);
        byte[] globalSubrs = Index(new List<byte[]>());
        byte[] charStringIndex = Index(charStrings);

        // The offsets in the top DICT have a fixed size, so its own size is known.
        int top = 4 + nameIndex.Length;
        int charsetAt = top + Index(new List<byte[]> { TopDict(0, 0, 0) }).Length + stringIndex.Length + globalSubrs.Length;
        int charStringsAt = charsetAt + (int)charset.Length;
        int privateAt = charStringsAt + charStringIndex.Length;

        MemoryStream cff = new MemoryStream();
        cff.Write(new byte[] { 1, 0, 4, 4 });
        cff.Write(nameIndex);
        cff.Write(Index(new List<byte[]> { TopDict(charsetAt, charStringsAt, privateAt) }));
        cff.Write(stringIndex);
        cff.Write(globalSubrs);
        cff.Write(charset.ToArray());
        cff.Write(charStringIndex);
        cff.Write(PrivateDict);
        return cff.ToArray();
    }

    private byte[] TopDict(int charsetAt, int charStringsAt, int privateAt)
    {
        MemoryStream dict = new MemoryStream();
        if (_unitsPerEm != 1000)
        {
            WriteReal(dict, 1.0 / _unitsPerEm);
            WriteInt32(dict, 0);
            WriteInt32(dict, 0);
            WriteReal(dict, 1.0 / _unitsPerEm);
            WriteInt32(dict, 0);
            WriteInt32(dict, 0);
            dict.WriteByte(12);
            dict.WriteByte(7);      // FontMatrix
        }

        WriteInt32(dict, charsetAt);
        dict.WriteByte(15);         // charset
        WriteInt32(dict, charStringsAt);
        dict.WriteByte(17);         // CharStrings
        WriteInt32(dict, PrivateDict.Length);
        WriteInt32(dict, privateAt);
        dict.WriteByte(18);         // Private: size and offset
        return dict.ToArray();
    }

    // The outline as a Type 2 charstring. Operands are distances from the last
    // point; the advance comes before the first operator's operands.
    private static byte[] CharString(Path outline, double advance)
    {
        const int LineTo = 5;
        const int CurveTo = 8;
        const int EndChar = 14;
        const int MoveTo = 21;
        const int MaxOperands = 48;

        MemoryStream output = new MemoryStream();
        int x = 0;
        int y = 0;
        int pending = 0;        // the operator whose operands are on the stack
        int operands = 0;
        WriteFixed(output, ToFixed(advance));
        foreach (PathSegment segment in outline.Segments)
        {
            switch (segment.Kind)
            {
                case PathSegmentKind.MoveTo:
                    Flush();
                    Step(segment.P0);
                    output.WriteByte(MoveTo);
                    break;

                case PathSegmentKind.LineTo:
                    Begin(LineTo, 2);
                    Step(segment.P0);
                    break;

                case PathSegmentKind.CubicBezierTo:
                    Begin(CurveTo, 6);
                    Step(segment.P0);
                    Step(segment.P1);
                    Step(segment.P2);
                    break;

                default:
                    break;      // a contour is closed by the next one, or by the end
            }
        }

        Flush();
        output.WriteByte(EndChar);
        return output.ToArray();

        // Lines, or curves, that follow each other share one operator.
        void Begin(int op, int count)
        {
            if (pending != op || operands + count > MaxOperands)
            {
                Flush();
            }

            pending = op;
            operands += count;
        }

        void Flush()
        {
            if (pending != 0)
            {
                output.WriteByte((byte)pending);
            }

            pending = 0;
            operands = 0;
        }

        void Step(PointF point)
        {
            int toX = ToFixed(point.X);
            int toY = ToFixed(point.Y);
            WriteFixed(output, toX - x);
            WriteFixed(output, toY - y);
            (x, y) = (toX, toY);
        }
    }

    private static int StringId(string name, List<byte[]> strings)
    {
        for (int sid = 0; sid < StandardStrings; sid++)
        {
            if (CffStandardStrings.Get(sid) == name)
            {
                return sid;
            }
        }

        strings.Add(Encoding.Latin1.GetBytes(name));
        return StandardStrings + strings.Count - 1;
    }

    // An INDEX (§5): a count, the size of an offset, the offsets, the data.
    private static byte[] Index(List<byte[]> items)
    {
        MemoryStream index = new MemoryStream();
        WriteU16(index, items.Count);
        if (items.Count == 0)
        {
            return index.ToArray();
        }

        index.WriteByte(4);
        int offset = 1;
        WriteU32(index, offset);
        foreach (byte[] item in items)
        {
            offset += item.Length;
            WriteU32(index, offset);
        }

        foreach (byte[] item in items)
        {
            index.Write(item);
        }

        return index.ToArray();
    }

    private static int ToFixed(double value) => (int)Math.Round(Math.Clamp(value, -16000, 16000) * 65536);

    // A charstring number: 1 to 3 bytes for a whole number, 5 for any other.
    private static void WriteFixed(MemoryStream output, int value)
    {
        int whole = value >> 16;
        if ((value & 0xFFFF) != 0)
        {
            output.WriteByte(255);
            WriteU32(output, value);
        }
        else if (whole is >= -107 and <= 107)
        {
            output.WriteByte((byte)(whole + 139));
        }
        else if (whole is >= 108 and <= 1131)
        {
            output.WriteByte((byte)(((whole - 108) >> 8) + 247));
            output.WriteByte((byte)(whole - 108));
        }
        else if (whole is >= -1131 and <= -108)
        {
            output.WriteByte((byte)(((-whole - 108) >> 8) + 251));
            output.WriteByte((byte)(-whole - 108));
        }
        else
        {
            output.WriteByte(28);
            WriteU16(output, whole);
        }
    }

    // A DICT number of a fixed size.
    private static void WriteInt32(MemoryStream output, int value)
    {
        output.WriteByte(29);
        WriteU32(output, value);
    }

    // A DICT real: a half-byte for each digit, a for the point, f to end it (§4).
    private static void WriteReal(MemoryStream output, double value)
    {
        string digits = value.ToString("0.0#########", System.Globalization.CultureInfo.InvariantCulture);
        output.WriteByte(30);
        List<int> halves = new List<int>();
        foreach (char c in digits)
        {
            halves.Add(c == '.' ? 0xA : c - '0');
        }

        halves.Add(0xF);
        if (halves.Count % 2 != 0)
        {
            halves.Add(0xF);
        }

        for (int i = 0; i < halves.Count; i += 2)
        {
            output.WriteByte((byte)((halves[i] << 4) | halves[i + 1]));
        }
    }

    private static void WriteU16(MemoryStream output, int value)
    {
        output.WriteByte((byte)(value >> 8));
        output.WriteByte((byte)value);
    }

    private static void WriteU32(MemoryStream output, int value)
    {
        WriteU16(output, value >> 16);
        WriteU16(output, value);
    }
}
