// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ICC.1:2022 (and ICC.1:2010 v4.3 / ICC.1:2004 v2)
// PHASE: Phase 2.1 — ICC profile parser; 3.37.0 (D-445) matrix/TRC + CLUT transforms

using System;
using System.Collections.Generic;
using System.Text;

namespace Chuvadi.Pdf.ColorManagement;

/// <summary>The source color space declared by an ICC profile.</summary>
public enum IccColorSpace
{
    /// <summary>Unknown / unsupported.</summary>
    Unknown = 0,
    /// <summary>Single-channel gray.</summary>
    Gray = 1,
    /// <summary>RGB.</summary>
    Rgb = 2,
    /// <summary>CMYK.</summary>
    Cmyk = 3,
    /// <summary>CIE XYZ.</summary>
    Xyz = 4,
    /// <summary>CIE Lab.</summary>
    Lab = 5,
}

/// <summary>
/// Parsed ICC color profile. Provides a <see cref="ToSrgb"/> method to
/// convert source-space color tuples to sRGB.
/// </summary>
/// <remarks>
/// <para>
/// Tag types supported: <c>desc</c>, <c>XYZ</c> (XYZType colorants), <c>curv</c>
/// and <c>para</c> (tone curves), and the tag-based 8/16-bit lookup tables
/// <c>mft1</c> (lut8Type) / <c>mft2</c> (lut16Type) for A2B0. The lut path runs
/// the full input-table → multidimensional CLUT (multilinear interpolation) →
/// output-table pipeline and decodes the PCS result (Lab or XYZ) to sRGB.
/// </para>
/// <para>
/// For a matrix/TRC RGB profile the colorant matrix (<c>rXYZ</c>/<c>gXYZ</c>/
/// <c>bXYZ</c>) and tone curves (<c>rTRC</c>/<c>gTRC</c>/<c>bTRC</c>) are honoured.
/// </para>
/// <para>
/// Modern <c>mAB</c> (lutAtoBType) blocks are recognized but not yet evaluated;
/// when the A2B0 tag is <c>mAB</c> (or absent) <see cref="ToSrgb"/> returns the
/// pure-math fallback. The legacy 16-bit PCSLAB encoding (lut16Type) and the
/// PCSXYZ u1Fixed15 encoding follow ICC.1:2022 clause 6.3.4.2 and Tables 42/43.
/// </para>
/// </remarks>
public sealed class IccProfile
{
    private readonly Dictionary<string, IccTag> _tags = new();
    private readonly byte[] _data;
    private readonly bool _pcsIsLab;

    private IccProfile(byte[] data, IccColorSpace colorSpace, int colorChannels, bool pcsIsLab)
    {
        _data = data;
        ColorSpace = colorSpace;
        Channels = colorChannels;
        _pcsIsLab = pcsIsLab;
    }

    /// <summary>The color space declared by the profile header.</summary>
    public IccColorSpace ColorSpace { get; }

    /// <summary>Number of color channels in the input color space.</summary>
    public int Channels { get; }

    /// <summary>Parses an ICC profile from a byte buffer.</summary>
    public static IccProfile Parse(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length < 128) { throw new IccException("ICC data too small."); }

        // Header (128 bytes)
        // bytes 16-19: color space signature (4 chars)
        // bytes 20-23: PCS signature (4 chars): 'XYZ ' or 'Lab '
        // bytes 36-39: 'acsp' marker
        string acsp = Ascii(data, 36, 4);
        if (acsp != "acsp") { throw new IccException("Missing 'acsp' marker."); }
        string csSig = Ascii(data, 16, 4);
        (IccColorSpace cs, int channels) = csSig switch
        {
            "GRAY" => (IccColorSpace.Gray, 1),
            "RGB " => (IccColorSpace.Rgb, 3),
            "CMYK" => (IccColorSpace.Cmyk, 4),
            "XYZ " => (IccColorSpace.Xyz, 3),
            "Lab " => (IccColorSpace.Lab, 3),
            _ => (IccColorSpace.Unknown, 0),
        };
        bool pcsIsLab = Ascii(data, 20, 4) == "Lab ";
        IccProfile p = new(data, cs, channels, pcsIsLab);

        // Tag table starts at byte 128
        // bytes 128-131: tag count (uint32 BE)
        int tagCount = ReadInt32(data, 128);
        if (tagCount < 0 || 132 + tagCount * 12 > data.Length)
        {
            return p;  // malformed, no tags loaded
        }
        for (int i = 0; i < tagCount; i++)
        {
            int entry = 132 + i * 12;
            string sig = Ascii(data, entry, 4);
            int offset = ReadInt32(data, entry + 4);
            int size = ReadInt32(data, entry + 8);
            if (offset > 0 && offset + size <= data.Length)
            {
                p._tags[sig] = new IccTag(sig, offset, size);
            }
        }
        return p;
    }

    /// <summary>Converts source-space components to sRGB [0, 1].</summary>
    public (double R, double G, double B) ToSrgb(ReadOnlySpan<double> input)
    {
        if (ColorSpace == IccColorSpace.Cmyk && input.Length == 4)
        {
            // Try the A2B0 lookup-table path (CMYK device → PCS → sRGB).
            if (_tags.TryGetValue("A2B0", out IccTag a2b))
            {
                (double R, double G, double B)? srgb = ApplyA2BToSrgb(a2b, input.ToArray());
                if (srgb is (double, double, double) hit)
                {
                    return hit;
                }
            }
            // Math fallback (same as Phase 2.0 ImageEncoder.CmykToRgb)
            double c = input[0], m = input[1], y = input[2], k = input[3];
            return ((1 - c) * (1 - k), (1 - m) * (1 - k), (1 - y) * (1 - k));
        }
        if (ColorSpace == IccColorSpace.Rgb && input.Length == 3)
        {
            // 3.37.0 (D-445): a tagged RGB profile (rXYZ/gXYZ/bXYZ colorant matrix
            // + rTRC/gTRC/bTRC tone curves) is honoured — linearize each channel
            // through its TRC, apply the colorant matrix to D50 XYZ, then to sRGB.
            // Falls back to treating the input as sRGB when the matrix/TRC tags
            // are absent or malformed (as before).
            if (TryMatrixTrcToSrgb(input[0], input[1], input[2], out (double R, double G, double B) rgb))
            {
                return rgb;
            }

            return (input[0], input[1], input[2]);
        }
        if (ColorSpace == IccColorSpace.Gray && input.Length == 1)
        {
            return (input[0], input[0], input[0]);
        }
        return (0, 0, 0);
    }

    // Dispatches the A2B0 tag to its lookup-table implementation and decodes the
    // PCS result to sRGB. Returns null when the tag type is not an 8/16-bit LUT
    // (e.g. mAB) or the table is malformed, so the caller keeps the math fallback.
    private (double R, double G, double B)? ApplyA2BToSrgb(IccTag tag, double[] input)
    {
        if (tag.Size < 48)
        {
            return null;
        }

        string sig = Ascii(_data, tag.Offset, 4);
        if (sig == "mAB ")
        {
            double[]? mab = ApplyMab(tag.Offset, input);
            if (mab is null || mab.Length < 3)
            {
                return null;
            }

            // lutAtoBType uses the general (v4) PCS encoding, not the legacy Lab.
            return PcsNormToSrgb(mab, legacyLab: false);
        }

        bool sixteenBit = sig == "mft2";
        if (sig != "mft1" && !sixteenBit)
        {
            return null;
        }

        double[]? pcs = ApplyMft(tag.Offset, input, sixteenBit);
        if (pcs is null || pcs.Length < 3)
        {
            return null;
        }

        // lut16Type ('mft2') uses the legacy 16-bit PCSLAB encoding; lut8Type
        // ('mft1') uses the general 8-bit encoding.
        return PcsNormToSrgb(pcs, legacyLab: sixteenBit);
    }

    // Runs the lutAtoBType ('mAB ') device→PCS pipeline (ICC.1:2022 clause 10.12):
    // "A" curves → CLUT → "M" curves → matrix → "B" curves. Each element is
    // optional (a zero offset in the header means it is not present). Returns the
    // output components normalized to [0,1], or null on a malformed tag.
    // Header (Table 45): i@8, o@9, then uInt32 offsets (from the tag start) to the
    // first B-curve@12, matrix@16, first M-curve@20, CLUT@24, first A-curve@28.
    private double[]? ApplyMab(int offset, double[] input)
    {
        if (offset + 32 > _data.Length)
        {
            return null;
        }

        int inputChannels = _data[offset + 8];
        int outputChannels = _data[offset + 9];
        if (inputChannels < 1 || inputChannels > 8 || outputChannels < 1 || outputChannels > 8)
        {
            return null;
        }
        if (inputChannels != input.Length)
        {
            return null;
        }

        long bOffset = ReadUInt32(_data, offset + 12);
        long matrixOffset = ReadUInt32(_data, offset + 16);
        long mOffset = ReadUInt32(_data, offset + 20);
        long clutOffset = ReadUInt32(_data, offset + 24);
        long aOffset = ReadUInt32(_data, offset + 28);

        // "A" curves (one per input channel), then the CLUT.
        double[] work = new double[inputChannels];
        for (int c = 0; c < inputChannels; c++)
        {
            work[c] = Clamp01(input[c]);
        }
        if (aOffset != 0)
        {
            if (!ApplyCurveSet(offset + (int)aOffset, inputChannels, work))
            {
                return null;
            }
        }

        double[] pcs;
        if (clutOffset != 0)
        {
            double[]? clut = ApplyMabClut(offset + (int)clutOffset, inputChannels, outputChannels, work);
            if (clut is null)
            {
                return null;
            }

            pcs = clut;
        }
        else
        {
            // No CLUT: input and output channel counts must match (a pure
            // curve/matrix chain), otherwise the tag is unusable here.
            if (inputChannels != outputChannels)
            {
                return null;
            }

            pcs = work;
        }

        // "M" curves (one per output channel), then the 3x4 matrix.
        if (mOffset != 0)
        {
            if (!ApplyCurveSet(offset + (int)mOffset, outputChannels, pcs))
            {
                return null;
            }
        }
        if (matrixOffset != 0 && outputChannels == 3)
        {
            pcs = ApplyMabMatrix(offset + (int)matrixOffset, pcs);
        }

        // "B" curves (one per output channel).
        if (bOffset != 0)
        {
            if (!ApplyCurveSet(offset + (int)bOffset, outputChannels, pcs))
            {
                return null;
            }
        }
        return pcs;
    }

    // Applies a consecutive run of 'count' inline curves (curveType/parametricCurveType)
    // in place to the first 'count' values of 'values'. Returns false if a curve runs
    // past the end of the data.
    private bool ApplyCurveSet(int offset, int count, double[] values)
    {
        int cursor = offset;
        for (int c = 0; c < count; c++)
        {
            if (cursor + 12 > _data.Length)
            {
                return false;
            }

            values[c] = ApplyInlineCurve(cursor, values[c]);
            cursor += CurveLength(cursor);
        }
        return true;
    }

    private double ApplyInlineCurve(int offset, double v)
    {
        string sig = Ascii(_data, offset, 4);
        IccTag t = new(sig, offset, 0);
        if (sig == "curv")
        {
            return ApplyCurveType(t, v);
        }

        if (sig == "para")
        {
            return ApplyParametricCurve(t, v);
        }

        return v;
    }

    // Byte length of an inline curve, padded to a 4-byte boundary.
    private int CurveLength(int offset)
    {
        string sig = Ascii(_data, offset, 4);
        int length;
        if (sig == "curv")
        {
            long count = ReadUInt32(_data, offset + 8);
            length = 12 + (int)(count * 2);
        }
        else if (sig == "para")
        {
            int funcType = ReadUInt16(_data, offset + 8);
            int parameters = funcType switch
            {
                0 => 1,
                1 => 3,
                2 => 4,
                3 => 5,
                4 => 7,
                _ => 1,
            };
            length = 12 + (parameters * 4);
        }
        else
        {
            length = 12;
        }
        return (length + 3) & ~3;
    }

    // mAB CLUT (Table 46): bytes 0-15 grid points per dimension (uInt8[16], first
    // i used), byte 16 precision (1 or 2 bytes), 17-19 reserved, then the data.
    private double[]? ApplyMabClut(int clutBase, int inputChannels, int outputChannels, double[] coords)
    {
        if (clutBase + 20 > _data.Length)
        {
            return null;
        }

        int[] grid = new int[inputChannels];
        long nodes = 1;
        for (int d = 0; d < inputChannels; d++)
        {
            grid[d] = _data[clutBase + d];
            if (grid[d] < 2)
            {
                return null;
            }

            nodes *= grid[d];
        }

        int precision = _data[clutBase + 16];
        if (precision != 1 && precision != 2)
        {
            return null;
        }

        long dataStart = clutBase + 20;
        long values = nodes * outputChannels;
        if (dataStart + (values * precision) > _data.Length)
        {
            return null;
        }

        return ClutInterp(dataStart, grid, inputChannels, outputChannels, precision, coords);
    }

    // mAB 3x4 matrix (clause 10.12.5): 12 s15Fixed16 — e1..e9 the 3x3, e10..e12 the
    // offsets. Y = M*X + offset, then clipped to [0,1].
    private double[] ApplyMabMatrix(int offset, double[] x)
    {
        double[] e = new double[12];
        for (int k = 0; k < 12; k++)
        {
            e[k] = ReadS15Fixed16(_data, offset + (k * 4));
        }
        double y0 = (e[0] * x[0]) + (e[1] * x[1]) + (e[2] * x[2]) + e[9];
        double y1 = (e[3] * x[0]) + (e[4] * x[1]) + (e[5] * x[2]) + e[10];
        double y2 = (e[6] * x[0]) + (e[7] * x[1]) + (e[8] * x[2]) + e[11];
        return new double[] { Clamp01(y0), Clamp01(y1), Clamp01(y2) };
    }

    // Runs the lut8Type ('mft1') / lut16Type ('mft2') pipeline: per-channel input
    // tables → multidimensional CLUT (multilinear interpolation) → per-channel
    // output tables. Returns the output components normalized to [0,1] (the raw
    // PCS encoding divided by its full-scale), or null on a malformed table.
    // Layout (ICC.1:2022 clauses 10.10 / 10.11): 'mftN', reserved, i, o, g,
    // reserved, 3x3 s15Fixed16 matrix; then for mft2 the uInt16 input/output
    // entry counts; then input tables, CLUT, output tables.
    private double[]? ApplyMft(int offset, double[] input, bool sixteenBit)
    {
        int inputChannels = _data[offset + 8];
        int outputChannels = _data[offset + 9];
        int grid = _data[offset + 10];
        if (inputChannels < 1 || inputChannels > 8 || outputChannels < 1 || grid < 2)
        {
            return null;
        }
        if (inputChannels != input.Length)
        {
            return null;
        }

        double[] channels = new double[inputChannels];
        for (int c = 0; c < inputChannels; c++)
        {
            channels[c] = Clamp01(input[c]);
        }

        // The 3x3 matrix applies only when the input is PCSXYZ (never for a device
        // A2B input such as CMYK), so it is skipped here except for XYZ input.
        if (ColorSpace == IccColorSpace.Xyz && inputChannels == 3)
        {
            channels = ApplyMatrix(offset + 12, channels);
        }

        int valueBytes = sixteenBit ? 2 : 1;
        int inputEntries;
        int outputEntries;
        int inputTableBase;
        if (sixteenBit)
        {
            inputEntries = ReadUInt16(_data, offset + 48);
            outputEntries = ReadUInt16(_data, offset + 50);
            inputTableBase = offset + 52;
        }
        else
        {
            inputEntries = 256;
            outputEntries = 256;
            inputTableBase = offset + 48;
        }
        if (inputEntries < 2 || outputEntries < 2)
        {
            return null;
        }

        long inputTableValues = (long)inputChannels * inputEntries;
        long clutNodes = 1;
        for (int d = 0; d < inputChannels; d++)
        {
            clutNodes *= grid;
        }
        long clutValues = clutNodes * outputChannels;
        long outputTableValues = (long)outputChannels * outputEntries;
        long clutBase = inputTableBase + (inputTableValues * valueBytes);
        long outputTableBase = clutBase + (clutValues * valueBytes);
        long end = outputTableBase + (outputTableValues * valueBytes);
        if (end > _data.Length)
        {
            return null;
        }

        double[] afterInput = new double[inputChannels];
        for (int c = 0; c < inputChannels; c++)
        {
            long table = inputTableBase + ((long)c * inputEntries * valueBytes);
            afterInput[c] = Interp1D(table, inputEntries, valueBytes, channels[c]);
        }

        int[] gridPerDim = new int[inputChannels];
        for (int d = 0; d < inputChannels; d++)
        {
            gridPerDim[d] = grid;
        }
        double[] clutResult = ClutInterp(clutBase, gridPerDim, inputChannels, outputChannels, valueBytes, afterInput);

        double[] result = new double[outputChannels];
        for (int c = 0; c < outputChannels; c++)
        {
            long table = outputTableBase + ((long)c * outputEntries * valueBytes);
            result[c] = Interp1D(table, outputEntries, valueBytes, clutResult[c]);
        }
        return result;
    }

    // Multilinear interpolation across inputChannels dimensions of a CLUT with
    // 'grid[d]' nodes in dimension d and 'outputChannels' outputs per node. The
    // first input component varies least rapidly in storage (ICC.1:2022 §10.11/10.12).
    private double[] ClutInterp(long clutBase, int[] grid, int inputChannels, int outputChannels, int valueBytes, double[] coords)
    {
        int[] lower = new int[inputChannels];
        double[] frac = new double[inputChannels];
        for (int d = 0; d < inputChannels; d++)
        {
            int g = grid[d];
            double pos = Clamp01(coords[d]) * (g - 1);
            int lo = (int)Math.Floor(pos);
            if (lo < 0) { lo = 0; }
            if (lo > g - 1) { lo = g - 1; }
            lower[d] = lo;
            frac[d] = lo >= g - 1 ? 0.0 : pos - lo;
        }

        double[] output = new double[outputChannels];
        int corners = 1 << inputChannels;
        for (int corner = 0; corner < corners; corner++)
        {
            double weight = 1.0;
            long flat = 0;
            for (int d = 0; d < inputChannels; d++)
            {
                int g = grid[d];
                bool high = ((corner >> d) & 1) == 1;
                int index = lower[d] + (high ? 1 : 0);
                if (index > g - 1) { index = g - 1; }
                weight *= high ? frac[d] : 1.0 - frac[d];
                flat = (flat * g) + index;
            }
            if (weight == 0.0)
            {
                continue;
            }

            long node = flat * outputChannels;
            for (int oc = 0; oc < outputChannels; oc++)
            {
                double sample = ReadSample(clutBase + ((node + oc) * valueBytes), valueBytes);
                output[oc] += weight * sample;
            }
        }
        return output;
    }

    // One-dimensional table lookup with linear interpolation; returns a value
    // normalized to [0,1] (sample / full-scale).
    private double Interp1D(long tableOffset, int entries, int valueBytes, double x)
    {
        double pos = Clamp01(x) * (entries - 1);
        int i0 = (int)Math.Floor(pos);
        if (i0 < 0) { i0 = 0; }
        if (i0 > entries - 1) { i0 = entries - 1; }
        int i1 = Math.Min(i0 + 1, entries - 1);
        double f = pos - i0;
        double v0 = ReadSample(tableOffset + ((long)i0 * valueBytes), valueBytes);
        double v1 = ReadSample(tableOffset + ((long)i1 * valueBytes), valueBytes);
        return v0 + ((v1 - v0) * f);
    }

    // Reads one table/CLUT sample normalized to [0,1]: 8-bit /255, 16-bit /65535.
    private double ReadSample(long offset, int valueBytes)
    {
        int at = (int)offset;
        if (valueBytes == 1)
        {
            return _data[at] / 255.0;
        }
        return ReadUInt16(_data, at) / 65535.0;
    }

    // Applies the 3x3 s15Fixed16 matrix (row-major) to a 3-vector.
    private double[] ApplyMatrix(int offset, double[] v)
    {
        double m0 = ReadS15Fixed16(_data, offset);
        double m1 = ReadS15Fixed16(_data, offset + 4);
        double m2 = ReadS15Fixed16(_data, offset + 8);
        double m3 = ReadS15Fixed16(_data, offset + 12);
        double m4 = ReadS15Fixed16(_data, offset + 16);
        double m5 = ReadS15Fixed16(_data, offset + 20);
        double m6 = ReadS15Fixed16(_data, offset + 24);
        double m7 = ReadS15Fixed16(_data, offset + 28);
        double m8 = ReadS15Fixed16(_data, offset + 32);
        return new double[]
        {
            (m0 * v[0]) + (m1 * v[1]) + (m2 * v[2]),
            (m3 * v[0]) + (m4 * v[1]) + (m5 * v[2]),
            (m6 * v[0]) + (m7 * v[1]) + (m8 * v[2]),
        };
    }

    // Decodes a normalized PCS triple (each component = raw-encoding / full-scale)
    // to sRGB. Lab in lut16Type uses the legacy 16-bit encoding (ICC.1:2022
    // Tables 42/43: L* = v*100/65280, a*/b* = v/256 - 128); lut8Type and
    // lutAtoBType use the general encoding (L* = n*100, a*/b* = n*255 - 128).
    // PCSXYZ uses the u1Fixed15 encoding (X = n*65535/32768, white Y at n=0.5).
    private (double R, double G, double B) PcsNormToSrgb(double[] norm, bool legacyLab)
    {
        if (_pcsIsLab)
        {
            double l;
            double a;
            double b;
            if (legacyLab)
            {
                double v0 = norm[0] * 65535.0;
                double v1 = norm[1] * 65535.0;
                double v2 = norm[2] * 65535.0;
                l = v0 * 100.0 / 65280.0;
                a = (v1 / 256.0) - 128.0;
                b = (v2 / 256.0) - 128.0;
            }
            else
            {
                l = norm[0] * 100.0;
                a = (norm[1] * 255.0) - 128.0;
                b = (norm[2] * 255.0) - 128.0;
            }
            return LabToSrgb(l, a, b);
        }

        // PCSXYZ: u1Fixed15 (full-scale 0xFFFF -> 65535/32768). The 8-bit XYZ PCS
        // is vanishingly rare in A2B0 tables; it is scaled the same way here.
        double x = norm[0] * 65535.0 / 32768.0;
        double y = norm[1] * 65535.0 / 32768.0;
        double z = norm[2] * 65535.0 / 32768.0;
        return XyzD50ToSrgb(x, y, z);
    }

    private static (double R, double G, double B) LabToSrgb(double l, double a, double b)
    {
        // Lab → XYZ (D50)
        double fy = (l + 16.0) / 116.0;
        double fx = fy + (a / 500.0);
        double fz = fy - (b / 200.0);
        double xr = LabInverse(fx);
        double yr = LabInverse(fy);
        double zr = LabInverse(fz);
        // D50 white point
        double x = xr * 0.9642;
        double y = yr * 1.0000;
        double z = zr * 0.8249;
        return XyzD50ToSrgb(x, y, z);
    }

    // D50 PCS XYZ → sRGB: chromatic adaptation D50→D65 (Bradford), the XYZ(D65)→
    // linear-sRGB matrix, then the sRGB transfer function. Shared by the Lab and
    // the matrix/TRC RGB paths (3.37.0, D-445).
    private static (double R, double G, double B) XyzD50ToSrgb(double x, double y, double z)
    {
        double xn = 0.9555766 * x - 0.0230393 * y + 0.0631636 * z;
        double yn = -0.0282895 * x + 1.0099416 * y + 0.0210077 * z;
        double zn = 0.0122982 * x - 0.0204830 * y + 1.3299098 * z;
        double rL = 3.2404542 * xn - 1.5371385 * yn - 0.4985314 * zn;
        double gL = -0.9692660 * xn + 1.8760108 * yn + 0.0415560 * zn;
        double bL = 0.0556434 * xn - 0.2040259 * yn + 1.0572252 * zn;
        return (Gamma(rL), Gamma(gL), Gamma(bL));
    }

    // Matrix/TRC RGB → sRGB (ICC.1:2022 matrix/TRC model): linearize each channel
    // through its tone curve, apply the colorant matrix (rXYZ/gXYZ/bXYZ) to D50
    // XYZ, then convert to sRGB. Returns false when the tags are absent or
    // unreadable, so the caller keeps the sRGB pass-through fallback.
    private bool TryMatrixTrcToSrgb(double r, double g, double b, out (double R, double G, double B) result)
    {
        result = default;
        if (!TryReadColorant("rXYZ", out double rx, out double ry, out double rz)
            || !TryReadColorant("gXYZ", out double gx, out double gy, out double gz)
            || !TryReadColorant("bXYZ", out double bx, out double by, out double bz))
        {
            return false;
        }

        double lr = ApplyCurve("rTRC", Clamp01(r));
        double lg = ApplyCurve("gTRC", Clamp01(g));
        double lb = ApplyCurve("bTRC", Clamp01(b));

        double x = (rx * lr) + (gx * lg) + (bx * lb);
        double y = (ry * lr) + (gy * lg) + (by * lb);
        double z = (rz * lr) + (gz * lg) + (bz * lb);

        result = XyzD50ToSrgb(x, y, z);
        return true;
    }

    // Reads an XYZType tag ('XYZ ' + reserved + three s15Fixed16). The colorant
    // tags hold one XYZ triple each.
    private bool TryReadColorant(string tag, out double x, out double y, out double z)
    {
        x = y = z = 0;
        if (!_tags.TryGetValue(tag, out IccTag t) || t.Size < 20)
        {
            return false;
        }

        if (Ascii(_data, t.Offset, 4) != "XYZ ")
        {
            return false;
        }

        x = ReadS15Fixed16(_data, t.Offset + 8);
        y = ReadS15Fixed16(_data, t.Offset + 12);
        z = ReadS15Fixed16(_data, t.Offset + 16);
        return true;
    }

    // Evaluates a tone-reproduction curve at v in [0,1]. Supports curveType
    // ('curv': identity, single-value gamma, or a sampled LUT) and
    // parametricCurveType ('para': function types 0–4). An absent/unknown curve
    // is treated as the identity (linear).
    private double ApplyCurve(string tag, double v)
    {
        if (!_tags.TryGetValue(tag, out IccTag t) || t.Size < 12)
        {
            return v;
        }

        string sig = Ascii(_data, t.Offset, 4);
        if (sig == "curv")
        {
            return ApplyCurveType(t, v);
        }

        if (sig == "para")
        {
            return ApplyParametricCurve(t, v);
        }

        return v;
    }

    private double ApplyCurveType(IccTag t, double v)
    {
        long count = ReadUInt32(_data, t.Offset + 8);
        if (count == 0)
        {
            return v;  // identity
        }

        if (count == 1)
        {
            // Single u8Fixed8Number gamma value at offset 12.
            double gamma = ReadUInt16(_data, t.Offset + 12) / 256.0;
            return gamma > 0 ? Math.Pow(v, gamma) : v;
        }

        long tableStart = t.Offset + 12;
        if (tableStart + (count * 2) > _data.Length)
        {
            return v;
        }

        double pos = Clamp01(v) * (count - 1);
        int i0 = (int)Math.Floor(pos);
        int i1 = Math.Min(i0 + 1, (int)count - 1);
        double frac = pos - i0;
        double s0 = ReadUInt16(_data, (int)(tableStart + (i0 * 2))) / 65535.0;
        double s1 = ReadUInt16(_data, (int)(tableStart + (i1 * 2))) / 65535.0;
        return s0 + ((s1 - s0) * frac);
    }

    private double ApplyParametricCurve(IccTag t, double v)
    {
        int funcType = ReadUInt16(_data, t.Offset + 8);
        int p = t.Offset + 12;  // parameters start after funcType + 2 reserved
        double g = ReadS15Fixed16(_data, p);
        switch (funcType)
        {
            case 0:
                return Math.Pow(v, g);
            case 1:
                {
                    double a = ReadS15Fixed16(_data, p + 4);
                    double bb = ReadS15Fixed16(_data, p + 8);
                    return v >= -bb / a ? Math.Pow((a * v) + bb, g) : 0.0;
                }

            case 2:
                {
                    double a = ReadS15Fixed16(_data, p + 4);
                    double bb = ReadS15Fixed16(_data, p + 8);
                    double c = ReadS15Fixed16(_data, p + 12);
                    return v >= -bb / a ? Math.Pow((a * v) + bb, g) + c : c;
                }

            case 3:
                {
                    double a = ReadS15Fixed16(_data, p + 4);
                    double bb = ReadS15Fixed16(_data, p + 8);
                    double c = ReadS15Fixed16(_data, p + 12);
                    double d = ReadS15Fixed16(_data, p + 16);
                    return v >= d ? Math.Pow((a * v) + bb, g) : c * v;
                }

            case 4:
                {
                    // Y = (a*X + b)^g + e  for X >= d;  Y = c*X + f  for X < d.
                    double a = ReadS15Fixed16(_data, p + 4);
                    double bb = ReadS15Fixed16(_data, p + 8);
                    double c = ReadS15Fixed16(_data, p + 12);
                    double d = ReadS15Fixed16(_data, p + 16);
                    double e = ReadS15Fixed16(_data, p + 20);
                    double f = ReadS15Fixed16(_data, p + 24);
                    return v >= d ? Math.Pow((a * v) + bb, g) + e : (c * v) + f;
                }

            default:
                return v;
        }
    }

    private static double Clamp01(double v) => v < 0 ? 0 : (v > 1 ? 1 : v);

    private static double ReadS15Fixed16(byte[] data, int offset)
        => ReadInt32(data, offset) / 65536.0;

    private static int ReadUInt16(byte[] data, int offset)
        => (data[offset] << 8) | data[offset + 1];

    private static long ReadUInt32(byte[] data, int offset)
        => ((long)(uint)ReadInt32(data, offset)) & 0xFFFFFFFFL;

    private static double LabInverse(double f)
    {
        double f3 = f * f * f;
        return f3 > 0.008856 ? f3 : (f - 16.0 / 116.0) / 7.787;
    }

    private static double Gamma(double linear)
    {
        if (linear <= 0) { return 0; }
        if (linear >= 1) { return 1; }
        return linear <= 0.0031308
            ? 12.92 * linear
            : 1.055 * Math.Pow(linear, 1.0 / 2.4) - 0.055;
    }

    private static int ReadInt32(byte[] data, int offset)
        => (data[offset] << 24) | (data[offset + 1] << 16) | (data[offset + 2] << 8) | data[offset + 3];

    private static string Ascii(byte[] data, int offset, int length)
        => Encoding.ASCII.GetString(data, offset, length);

    private readonly record struct IccTag(string Signature, int Offset, int Size);
}

/// <summary>Thrown when an ICC profile is malformed or unsupported.</summary>
public sealed class IccException : Exception
{
    /// <summary>Initialises an empty <see cref="IccException"/>.</summary>
    public IccException() { }
    /// <summary>Initialises an <see cref="IccException"/> with a message.</summary>
    public IccException(string message) : base(message) { }
    /// <summary>Initialises an <see cref="IccException"/> with a message and inner exception.</summary>
    public IccException(string message, Exception inner) : base(message, inner) { }
}
