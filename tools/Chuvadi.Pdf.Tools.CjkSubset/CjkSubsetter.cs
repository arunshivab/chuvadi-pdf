// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  Adobe Technical Note #5176 (CFF); OpenType cmap formats 4 and 12;
//        ISO/IEC 14496-22 (OpenType) sfnt wrapper.
//
// Subsets a CFF-based OpenType font to the glyphs a set of characters needs — using
// Chuvadi's own CFF subsetter (Chuvadi.Pdf.Authoring.CffSubsetter) — and wraps the
// result in a standalone OpenType (OTTO) font with a synthesised Unicode cmap
// (Chuvadi.Pdf.Fonts.Rendering.OpenTypeFontBuilder). No third-party font tooling.

using System;
using System.Collections.Generic;
using Chuvadi.Pdf.Authoring;
using Chuvadi.Pdf.Fonts.Rendering;

namespace Chuvadi.Pdf.Tools.CjkSubset;

/// <summary>
/// What a subsetting run produced: how many of the requested characters were mapped
/// to glyphs, how many glyphs the subset kept, and which characters the source font
/// could not map.
/// </summary>
public sealed class CjkSubsetReport
{
    /// <summary>Initializes a report.</summary>
    /// <param name="requestedCodePoints">Distinct code points requested.</param>
    /// <param name="mappedCodePoints">Requested code points the source font mapped to a glyph.</param>
    /// <param name="keptGlyphs">Glyphs in the output font (including <c>.notdef</c>).</param>
    /// <param name="faceCount">Faces in the source (1 for a single font, more for a collection).</param>
    /// <param name="unmappedCodePoints">Requested code points the source font did not map.</param>
    public CjkSubsetReport(
        int requestedCodePoints, int mappedCodePoints, int keptGlyphs, int faceCount, IReadOnlyList<int> unmappedCodePoints)
    {
        ArgumentNullException.ThrowIfNull(unmappedCodePoints);
        RequestedCodePoints = requestedCodePoints;
        MappedCodePoints = mappedCodePoints;
        KeptGlyphs = keptGlyphs;
        FaceCount = faceCount;
        UnmappedCodePoints = unmappedCodePoints;
    }

    /// <summary>Gets the number of distinct code points requested.</summary>
    public int RequestedCodePoints { get; }

    /// <summary>Gets the number of requested code points mapped to a glyph by the source font.</summary>
    public int MappedCodePoints { get; }

    /// <summary>Gets the number of glyphs in the output font, including <c>.notdef</c>.</summary>
    public int KeptGlyphs { get; }

    /// <summary>Gets the number of faces in the source (1 for a single font, more for a collection).</summary>
    public int FaceCount { get; }

    /// <summary>Gets the requested code points the source font did not map (dropped from the output cmap).</summary>
    public IReadOnlyList<int> UnmappedCodePoints { get; }
}

/// <summary>
/// Subsets a CFF-based OpenType font to a set of characters and emits a standalone
/// OpenType (OTTO) font. The output keeps only the glyphs the requested characters
/// need (plus <c>.notdef</c>), as a CID-keyed CFF, and carries a freshly built Unicode
/// cmap mapping each mapped character to its glyph in the subset.
/// </summary>
public static class CjkSubsetter
{
    /// <summary>
    /// Subsets <paramref name="sourceFont"/> to the glyphs needed by
    /// <paramref name="codePoints"/> and returns a standalone OpenType font.
    /// </summary>
    /// <param name="sourceFont">
    /// A CFF-based OpenType font (OTTO), or a font collection (<c>.ttc</c>/<c>.otc</c>)
    /// from which <paramref name="faceIndex"/> selects the face.
    /// </param>
    /// <param name="faceIndex">The face to subset (0 for a single font).</param>
    /// <param name="codePoints">The Unicode code points to keep.</param>
    /// <param name="postScriptName">The output font's PostScript name.</param>
    /// <param name="isBold">Whether to flag the output bold.</param>
    /// <param name="isItalic">Whether to flag the output italic.</param>
    /// <param name="report">Receives what the run mapped and kept.</param>
    /// <returns>The subsetted OpenType font program bytes.</returns>
    /// <exception cref="ArgumentNullException">A reference argument is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// The source is not an OpenType font or collection, the chosen face is not CFF-based,
    /// has no usable Unicode cmap, the face index is out of range, or none of the requested
    /// code points are mapped.
    /// </exception>
    public static byte[] SubsetToOtf(
        byte[] sourceFont,
        int faceIndex,
        IReadOnlyCollection<int> codePoints,
        string postScriptName,
        bool isBold,
        bool isItalic,
        out CjkSubsetReport report)
    {
        ArgumentNullException.ThrowIfNull(sourceFont);
        ArgumentNullException.ThrowIfNull(codePoints);
        ArgumentNullException.ThrowIfNull(postScriptName);

        // A collection (.ttc/.otc) yields the chosen face as a standalone sfnt; a single
        // font is returned unchanged. Font-level problems become a clean message.
        int faceCount = 0;
        byte[] face;
        try
        {
            faceCount = SfntFile.FaceCount(sourceFont);
            face = SfntFile.ExtractFace(sourceFont, faceIndex);
        }
        catch (FontRenderingException ex)
        {
            throw new InvalidOperationException(ex.Message, ex);
        }
        catch (ArgumentOutOfRangeException ex)
        {
            throw new InvalidOperationException(
                "Face index " + faceIndex.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + " is out of range; the source has "
                + faceCount.ToString(System.Globalization.CultureInfo.InvariantCulture) + " face(s).", ex);
        }

        byte[]? sourceCff = CffSubsetter.FindCffTable(face)
            ?? throw new InvalidOperationException(
                "The selected face is not CFF-based (no 'CFF ' table). TrueType (glyf) fonts are not supported.");

        if (!OpenTypeCmap.TryRead(face, out OpenTypeCmap? cmap))
        {
            throw new InvalidOperationException("The selected face has no usable Unicode cmap (format 4 or 12).");
        }

        // Map each requested code point to a source glyph id. Distinct code points only.
        HashSet<int> distinct = new HashSet<int>(codePoints);
        HashSet<int> usedGlyphs = new HashSet<int>();
        Dictionary<int, int> codePointToSourceGid = new Dictionary<int, int>();
        List<int> unmapped = new List<int>();
        foreach (int cp in distinct)
        {
            int gid = cmap!.Lookup(cp);
            if (gid > 0)
            {
                usedGlyphs.Add(gid);
                codePointToSourceGid[cp] = gid;
            }
            else
            {
                unmapped.Add(cp);
            }
        }

        unmapped.Sort();
        if (usedGlyphs.Count == 0)
        {
            throw new InvalidOperationException("The source font maps none of the requested code points.");
        }

        // Subset the CFF. The result is CID-keyed; each kept glyph's CID is its original
        // source glyph id, so the loader's CID->GID gives original gid -> output gid.
        byte[] subsetCff = CffSubsetter.Subset(sourceCff, usedGlyphs);
        CffLoader subsetLoader = new CffLoader(subsetCff);
        IReadOnlyDictionary<int, int> sourceGidToOutputGid = subsetLoader.CidToGid;

        // Build the output cmap: requested code point -> output glyph id.
        Dictionary<int, int> unicodeToGid = new Dictionary<int, int>();
        foreach (KeyValuePair<int, int> entry in codePointToSourceGid)
        {
            if (sourceGidToOutputGid.TryGetValue(entry.Value, out int outputGid) && outputGid > 0)
            {
                unicodeToGid[entry.Key] = outputGid;
            }
        }

        byte[] otf = OpenTypeFontBuilder.Build(
            subsetCff, subsetLoader, unicodeToGid, SanitizePostScriptName(postScriptName), isBold, isItalic);

        report = new CjkSubsetReport(distinct.Count, unicodeToGid.Count, subsetLoader.NumGlyphs, faceCount, unmapped);
        return otf;
    }

    // A PostScript name is printable ASCII excluding '[](){}<>/% ' and at most 63 bytes.
    private static string SanitizePostScriptName(string name)
    {
        System.Text.StringBuilder sb = new System.Text.StringBuilder(name.Length);
        foreach (char c in name)
        {
            bool allowed = c > 0x20 && c < 0x7F
                && c != '[' && c != ']' && c != '(' && c != ')'
                && c != '{' && c != '}' && c != '<' && c != '>'
                && c != '/' && c != '%';
            sb.Append(allowed ? c : '-');
            if (sb.Length >= 63)
            {
                break;
            }
        }

        return sb.Length == 0 ? "ChuvadiSubset" : sb.ToString();
    }
}
