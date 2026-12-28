// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §9.4 (text showing), §9.7 (composite fonts),
//        §9.10.3 (ToUnicode), §14.9.4 (replacement text)
// PHASE: 3.36.0 (D-412 / D-424) — the one path every mark (stamps, watermarks,
//        page numbers, headers and footers) draws its text through: segment by
//        script, shape with the LiPi Sans face for the script (or a chosen
//        font), fall back to the embedded monochrome Noto Emoji for code points
//        the primary face does not cover, and subset-embed every face used.
//        Replaces the old WinAnsi Helvetica standard-14 path, so marks render
//        Latin, Indic and emoji and are always embedded.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Chuvadi.Pdf.Fonts.Rendering;
using Chuvadi.Pdf.Graphics;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;
using Chuvadi.Pdf.Text.Shaping;
using Chuvadi.Fonts;

namespace Chuvadi.Pdf.Authoring;

/// <summary>
/// The composed form of a line of mark text: a content fragment that draws it,
/// the embedded-font objects to add to the document, the resource names those
/// fonts take, and the advance width in points.
/// </summary>
internal sealed class ComposedMarkText
{
    internal ComposedMarkText(
        string contentFragment,
        IReadOnlyList<PdfIndirectObject> fontObjects,
        IReadOnlyDictionary<string, PdfObjectId> fontResources,
        double widthPoints)
    {
        ContentFragment = contentFragment;
        FontObjects = fontObjects;
        FontResources = fontResources;
        WidthPoints = widthPoints;
    }

    /// <summary>Content-stream operators (colour + BT…ET), no surrounding q/Q.</summary>
    internal string ContentFragment { get; }

    /// <summary>Embedded-font objects to add to the document being written.</summary>
    internal IReadOnlyList<PdfIndirectObject> FontObjects { get; }

    /// <summary>Resource name (as used by the fragment's <c>Tf</c>) to Type0 font id.</summary>
    internal IReadOnlyDictionary<string, PdfObjectId> FontResources { get; }

    /// <summary>The line's advance width in points at the composed size.</summary>
    internal double WidthPoints { get; }
}

/// <summary>
/// Shapes and embeds mark text through the LiPi Sans faces (by script) with a
/// monochrome Noto Emoji fallback, and an optional caller-chosen primary font.
/// A code point is drawn by the first face that covers it in the order: chosen
/// font (if any), the LiPi face for the run's script, then emoji. Create one
/// per stamp operation; faces are loaded lazily and cached on the instance.
/// </summary>
internal sealed class MarkTextComposer
{
    // Readers take a wide forward gap within one string for a space between
    // words. A part of an Indic letter can stand that far ahead, so from this
    // width (in 1000ths of an em, well under a third of a space) the glyph starts
    // a new string.
    private const double WordGap = 50;

    private readonly FontFace? _chosen;
    private readonly Dictionary<LipiScript, FontFace> _lipi = new Dictionary<LipiScript, FontFace>();
    private FontFace? _emoji;

    /// <summary>
    /// Creates a composer. When <paramref name="chosenFontProgram"/> is given
    /// (raw sfnt bytes), it is the primary face for every code point it covers;
    /// otherwise the LiPi face for each run's script is primary.
    /// </summary>
    internal MarkTextComposer(byte[]? chosenFontProgram = null)
    {
        _chosen = chosenFontProgram is null ? null : FontFace.Load(chosenFontProgram);
    }

    /// <summary>The advance width of <paramref name="text"/> in points at <paramref name="fontSize"/>.</summary>
    internal double Measure(string text, double fontSize)
    {
        ArgumentNullException.ThrowIfNull(text);
        double width1000 = 0.0;
        foreach (Piece piece in Pieces(text))
        {
            foreach (ShapedGlyph glyph in TextShaper.Shape(piece.Face, piece.Text, piece.ShapingScript))
            {
                width1000 += glyph.XAdvance;
            }
        }

        return width1000 / 1000.0 * fontSize;
    }

    /// <summary>
    /// Composes <paramref name="text"/> in local text space — baseline on y = 0,
    /// starting at x = 0 and advancing in +x — at <paramref name="fontSize"/>
    /// and <paramref name="color"/>. The caller places and rotates it by wrapping
    /// the fragment in its own <c>q … cm … Q</c>. Font resource names are prefixed
    /// with <paramref name="resourcePrefix"/> so several marks on one page do not
    /// collide.
    /// </summary>
    internal ComposedMarkText Compose(
        string text,
        double fontSize,
        ColorF color,
        Func<PdfObjectId> allocateId,
        string resourcePrefix)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(allocateId);
        ArgumentNullException.ThrowIfNull(resourcePrefix);

        double scale = fontSize / 1000.0;
        ColorF rgb = color.ToRgb();

        StringBuilder body = new StringBuilder();
        double penX = 0.0;

        // One accumulator per face, in first-seen order, so each face is
        // embedded once and keeps a stable resource name.
        List<FaceUse> faces = new List<FaceUse>();
        Dictionary<FontFace, FaceUse> byFace = new Dictionary<FontFace, FaceUse>();

        // The faces and the code points each one draws come first: a glyph that a
        // code point maps to stands for that code point throughout the mark.
        List<Piece> pieces = Pieces(text);
        foreach (Piece piece in pieces)
        {
            if (!byFace.TryGetValue(piece.Face, out FaceUse? use))
            {
                use = new FaceUse(piece.Face, resourcePrefix + "F" + faces.Count.ToString(CultureInfo.InvariantCulture));
                byFace[piece.Face] = use;
                faces.Add(use);
            }

            foreach (int cp in Codepoints(piece.Text))
            {
                use.AddCodepoint(cp);
            }
        }

        foreach (Piece piece in pieces)
        {
            FaceUse use = byFace[piece.Face];
            body.Append('/').Append(use.ResourceName).Append(' ').Append(Fmt(fontSize)).Append(" Tf\n");
            penX = AppendPiece(body, piece, use, scale, penX);
        }

        List<PdfIndirectObject> objects = new List<PdfIndirectObject>();
        Dictionary<string, PdfObjectId> resources = new Dictionary<string, PdfObjectId>();
        foreach (FaceUse use in faces)
        {
            EmbeddedFontObjects embedded = FontEmbedder.Build(
                use.Face, use.Codepoints, use.SubstitutedText, use.BaseFont, allocateId, use.Glyphs, use.ExtraCodes);
            objects.AddRange(embedded.Objects);
            resources[use.ResourceName] = embedded.Type0FontId;
        }

        StringBuilder fragment = new StringBuilder();
        fragment.Append(Fmt(rgb.R)).Append(' ').Append(Fmt(rgb.G)).Append(' ')
            .Append(Fmt(rgb.B)).Append(" rg\n");
        fragment.Append("BT\n").Append(body).Append("ET\n");

        return new ComposedMarkText(fragment.ToString(), objects, resources, penX);
    }

    // Draws one shaped piece at penX and returns the pen position after it.
    //
    // 3.38.0 (D-1036, D-1050): the shaper may draw text with glyphs no code point
    // maps to (another hyphen between capitals or digits, a ligature, an Indic
    // conjunct). Each cluster of glyphs therefore carries the text it was shaped
    // from, shared out so that the glyphs' own text, read in order, is exactly the
    // mark's: a glyph that stands for different text elsewhere in the mark gets a
    // second code. A cluster that is not one glyph for each character also carries
    // /ActualText, for readers that put glyphs in order by where they stand.
    private static double AppendPiece(StringBuilder body, Piece piece, FaceUse use, double scale, double penX)
    {
        IReadOnlyList<ShapedGlyph> glyphs = TextShaper.Shape(piece.Face, piece.Text, piece.ShapingScript);

        SortedSet<int> starts = new SortedSet<int>();
        foreach (ShapedGlyph glyph in glyphs)
        {
            starts.Add(glyph.Cluster);
        }

        HashSet<int> told = new HashSet<int>();
        GlyphRun run = new GlyphRun(body, scale);
        double pen = 0.0;
        int from = 0;
        while (from < glyphs.Count)
        {
            int boxes = UncoveredRightToLeft(piece.Text, glyphs, from);
            if (boxes > 0)
            {
                pen += AppendRightToLeft(run, use, piece.Text, glyphs, starts, told, from, boxes, penX, pen);
                from += boxes;
                continue;
            }

            List<string> texts = new List<string>();
            int to = AddCluster(texts, piece.Text, glyphs, starts, told, from);
            bool plain = IsPlain(glyphs, texts, use, from, to);

            // A part of an Indic letter can stand ahead of where the letters before
            // it end, which reads as a space between words: both tell their text as
            // one (D-1041). So does the rest of a cluster that was split.
            while (to < glyphs.Count
                && (told.Contains(glyphs[to].Cluster)
                    || (GapBefore(glyphs, to, use) >= WordGap
                        && LastCharacter(texts) is char last && !char.IsWhiteSpace(last))))
            {
                to = AddCluster(texts, piece.Text, glyphs, starts, told, to);
                plain = false;
            }

            if (!plain && use.TryCompose(glyphs, from, to, string.Concat(texts), out int whole, out int wholeWidth))
            {
                run.Add(whole, wholeWidth, penX, pen, 0);
                for (; from < to; from++)
                {
                    pen += glyphs[from].XAdvance;
                }

                continue;
            }

            if (!plain)
            {
                run.End();
                BeginActualText(body, string.Concat(texts));
            }

            for (int i = from; i < to; i++)
            {
                ShapedGlyph glyph = glyphs[i];
                int code = use.CodeFor(glyph.GlyphId, texts[i - from]);
                run.Add(code, use.WidthOf(glyph.GlyphId), penX, pen + glyph.XOffset, glyph.YOffset);
                pen += glyph.XAdvance;
            }

            if (!plain)
            {
                run.End();
                body.Append("EMC\n");
            }

            from = to;
        }

        run.End();
        return penX + (pen * scale);
    }

    // How many glyphs from here are boxes for right-to-left characters that no
    // font covers. The shaper leaves them in the order given.
    private static int UncoveredRightToLeft(string text, IReadOnlyList<ShapedGlyph> glyphs, int from)
    {
        int to = from;
        while (to < glyphs.Count && glyphs[to].GlyphId == 0 && IsRightToLeft(char.ConvertToUtf32(text, glyphs[to].Cluster))
            && (to == from || glyphs[to].Cluster > glyphs[to - 1].Cluster))
        {
            to++;
        }

        return to - from;
    }

    // Draws those boxes, all alike, from the right: readers put right-to-left
    // text in order by where it stands. Returns how far the pen moves.
    private static double AppendRightToLeft(
        GlyphRun run, FaceUse use, string text, IReadOnlyList<ShapedGlyph> glyphs, SortedSet<int> starts,
        HashSet<int> told, int from, int count, double penX, double pen)
    {
        double advance = 0.0;
        for (int i = from; i < from + count; i++)
        {
            advance += glyphs[i].XAdvance;
        }

        double x = pen + advance;
        for (int i = from; i < from + count; i++)
        {
            told.Add(glyphs[i].Cluster);
            x -= glyphs[i].XAdvance;
            run.Add(use.CodeFor(0, ClusterText(text, starts, glyphs[i].Cluster)), use.WidthOf(0), penX, x, 0);
        }

        return advance;
    }

    private static void BeginActualText(StringBuilder body, string text) =>
        body.Append("/Span <</ActualText <FEFF").Append(TrueTypeFontEmbedder.Utf16BeHex(text)).Append(">>> BDC\n");

    // Hebrew, Arabic and the scripts near them, with their presentation forms.
    private static bool IsRightToLeft(int codepoint) =>
        codepoint is (>= 0x0590 and <= 0x08FF) or (>= 0xFB1D and <= 0xFDFF) or (>= 0xFE70 and <= 0xFEFE)
            or (>= 0x10800 and <= 0x10FFF) or (>= 0x1E800 and <= 0x1EFFF);

    // Adds the text of each glyph of the cluster that starts at from, and returns
    // where the cluster ends. The characters go to the glyphs in order, the last
    // to the last glyph, so that a reader that ignores /ActualText and measures
    // from glyph to glyph finds text at both ends; glyphs left over have none.
    private static int AddCluster(
        List<string> texts, string text, IReadOnlyList<ShapedGlyph> glyphs, SortedSet<int> starts, HashSet<int> told, int from)
    {
        int start = glyphs[from].Cluster;
        int to = from + 1;
        while (to < glyphs.Count && glyphs[to].Cluster == start)
        {
            to++;
        }

        // A cluster split by reordering tells its text once.
        List<string> characters = new List<string>();
        foreach (int codepoint in Codepoints(told.Add(start) ? ClusterText(text, starts, start) : string.Empty))
        {
            characters.Add(char.ConvertFromUtf32(codepoint));
        }

        int count = to - from;
        for (int i = 0; i < count; i++)
        {
            if (i == count - 1)
            {
                texts.Add(string.Concat(characters.Skip(i)));
            }
            else if (characters.Count >= count || i < characters.Count - 1)
            {
                texts.Add(characters[i]);
            }
            else
            {
                texts.Add(string.Empty);
            }
        }

        // Fewer characters than glyphs: the last character ends the cluster.
        if (characters.Count > 0 && characters.Count < count)
        {
            if (characters.Count == 1)
            {
                texts[^count] = characters[0];
            }
            else
            {
                texts[^1] = characters[^1];
            }
        }

        return to;
    }

    // Glyphs that need no /ActualText: one for each character, each drawn where
    // its own advance puts it (Tamil ச then the vowel sign ி).
    private static bool IsPlain(IReadOnlyList<ShapedGlyph> glyphs, List<string> texts, FaceUse use, int from, int to)
    {
        if (to - from == 1)
        {
            return texts[0].Length is > 0 and <= 256;
        }

        for (int i = from; i < to; i++)
        {
            ShapedGlyph glyph = glyphs[i];
            string text = texts[i - from];
            if (text.Length == 0 || text.Length != (char.IsHighSurrogate(text[0]) ? 2 : 1)
                || glyph.XOffset != 0 || glyph.YOffset != 0
                || !(Math.Abs(glyph.XAdvance - use.ExactWidthOf(glyph.GlyphId)) < 0.5))
            {
                return false;
            }
        }

        return true;
    }

    private static char? LastCharacter(List<string> texts)
    {
        for (int i = texts.Count - 1; i >= 0; i--)
        {
            if (texts[i].Length > 0)
            {
                return texts[i][^1];
            }
        }

        return null;
    }

    // How far a glyph stands ahead of where the one before it ends, as a reader
    // sees it: by the width in /W, not by what the shaper advanced.
    private static double GapBefore(IReadOnlyList<ShapedGlyph> glyphs, int index, FaceUse use)
    {
        ShapedGlyph previous = glyphs[index - 1];
        return previous.XAdvance + glyphs[index].XOffset - previous.XOffset - use.WidthOf(previous.GlyphId);
    }

    // Collects glyphs that stand on one baseline and shows them as one string,
    // so a word is one piece of text to a reader (before 3.38.0 every glyph was
    // shown on its own, and a search met a word as separate letters). Positions
    // are in 1000ths of an em; what the shaper moved is adjusted within TJ.
    private sealed class GlyphRun
    {
        private readonly StringBuilder _body;
        private readonly double _scale;
        private readonly StringBuilder _shown = new StringBuilder();
        private bool _open;
        private bool _adjusted;
        private double _next;
        private double _rise;

        internal GlyphRun(StringBuilder body, double scale)
        {
            _body = body;
            _scale = scale;
        }

        /// <summary>Adds a glyph at <paramref name="x"/>; <paramref name="width"/> is its /W width.</summary>
        internal void Add(int code, int width, double originX, double x, double rise)
        {
            if (_open && (rise != _rise || x - _next >= WordGap))
            {
                End();
            }

            if (!_open)
            {
                _body.Append("1 0 0 1 ").Append(Fmt(originX + (x * _scale))).Append(' ').Append(Fmt(rise * _scale)).Append(" Tm\n");
                _open = true;
                _rise = rise;
                _shown.Append('<');
            }
            else
            {
                // A positive number in TJ moves the next glyph left (§9.4.3).
                double back = _next - x;
                if (Math.Abs(back) >= 0.001)
                {
                    _shown.Append("> ").Append(back.ToString("0.###", CultureInfo.InvariantCulture)).Append(" <");
                    _adjusted = true;
                }
            }

            _shown.Append(Hex(code));
            _next = x + width;
        }

        internal void End()
        {
            if (!_open)
            {
                return;
            }

            _shown.Append('>');
            if (_adjusted)
            {
                _body.Append('[').Append(_shown).Append("] TJ\n");
            }
            else
            {
                _body.Append(_shown).Append(" Tj\n");
            }

            _shown.Clear();
            _open = false;
            _adjusted = false;
        }
    }

    // The text from a cluster's start to the next cluster's. Characters before
    // the first cluster that the shaper left no glyph for belong to the first.
    private static string ClusterText(string text, SortedSet<int> starts, int start)
    {
        int begin = start == starts.Min ? 0 : start;
        int end = text.Length;
        foreach (int next in starts.GetViewBetween(start, Math.Max(start, text.Length)))
        {
            if (next > start)
            {
                end = next;
                break;
            }
        }

        return text.Substring(begin, end - begin);
    }

    // ── Face selection + segmentation ────────────────────────────────────

    // A run of text that one face draws, with the script to shape it as.
    private readonly record struct Piece(FontFace Face, string Text, LipiScript ShapingScript);

    private sealed class FaceUse
    {
        internal FaceUse(FontFace face, string resourceName)
        {
            Face = face;
            ResourceName = resourceName;
            BaseFont = "CvMark+F" + resourceName;
        }

        internal FontFace Face { get; }

        internal string ResourceName { get; }

        internal string BaseFont { get; }

        internal HashSet<int> Codepoints { get; } = new HashSet<int>();

        internal List<int> Glyphs { get; } = new List<int>();

        /// <summary>The text of drawn glyphs that no code point of the mark maps to.</summary>
        internal Dictionary<int, string> SubstitutedText { get; } = new Dictionary<int, string>();

        /// <summary>Codes above the glyph ids, for what no glyph's own code stands for.</summary>
        internal Dictionary<int, ExtraGlyph> ExtraCodes { get; } = new Dictionary<int, ExtraGlyph>();

        // The text each glyph's own code stands for. FontEmbedder gives a glyph the
        // first of the code points that map to it; this follows the same order.
        private readonly Dictionary<int, string> _textByGlyph = new Dictionary<int, string>();

        private readonly Dictionary<string, int> _extraCodeByUse = new Dictionary<string, int>(StringComparer.Ordinal);

        // The glyph's advance in 1000ths of an em, and as FontEmbedder writes it in /W.
        internal double ExactWidthOf(int gid) => Face.GetAdvanceWidth(gid) * 1000.0 / Face.UnitsPerEm;

        internal int WidthOf(int gid) => (int)Math.Round(Face.GetAdvanceWidth(gid) * (1000.0 / Face.UnitsPerEm));

        internal void AddCodepoint(int codepoint)
        {
            if (Codepoints.Add(codepoint))
            {
                int gid = Face.GetGlyphIndex(codepoint);
                if (gid > 0)
                {
                    _textByGlyph.TryAdd(gid, char.ConvertFromUtf32(codepoint));
                }
            }
        }

        /// <summary>
        /// The code that draws <paramref name="gid"/> and stands for
        /// <paramref name="text"/>: the glyph's own while it has no other text,
        /// otherwise one above the glyph ids.
        /// </summary>
        internal int CodeFor(int gid, string text)
        {
            // Glyph 0 (nothing covers the character) has no text of its own, and a
            // glyph that draws a part without text must not keep others from
            // giving it one.
            bool own = gid > 0 && text.Length > 0;
            if (own && _textByGlyph.TryAdd(gid, text))
            {
                SubstitutedText[gid] = text;
            }

            if ((!own || _textByGlyph[gid] != text)
                && ExtraCode(new ExtraGlyph(new[] { new ExtraGlyphPart(gid, 0, 0) }, Face.GetAdvanceWidth(gid), text)) is int code)
            {
                return code;
            }

            // Its own code, also when the font has none to spare: /ActualText, if
            // any, then tells the right text.
            Glyphs.Add(gid);
            return gid;
        }

        /// <summary>
        /// Makes one glyph of a cluster drawn from several, so that every reader
        /// finds one code with all of its text and its true width.
        /// </summary>
        internal bool TryCompose(
            IReadOnlyList<ShapedGlyph> glyphs, int from, int to, string text, out int code, out int width)
        {
            code = 0;
            width = 0;
            if (to - from < 2 || text.Length is 0 or > 256)
            {
                return false;
            }

            double units = Face.UnitsPerEm / 1000.0;
            double pen = 0.0;
            List<ExtraGlyphPart> parts = new List<ExtraGlyphPart>();
            for (int i = from; i < to; i++)
            {
                ShapedGlyph glyph = glyphs[i];
                if (glyph.GlyphId <= 0)
                {
                    return false;
                }

                parts.Add(new ExtraGlyphPart(
                    glyph.GlyphId, (int)Math.Round((pen + glyph.XOffset) * units), (int)Math.Round(glyph.YOffset * units)));
                pen += glyph.XAdvance;
            }

            int advance = (int)Math.Round(pen * units);
            if (advance < 0 || ExtraCode(new ExtraGlyph(parts, advance, text)) is not int made)
            {
                return false;
            }

            code = made;
            width = (int)Math.Round(advance * (1000.0 / Face.UnitsPerEm));
            return true;
        }

        // The extra code for this drawing and text, or null when none is left.
        private int? ExtraCode(ExtraGlyph extra)
        {
            string key = string.Join(' ', extra.Parts) + ' ' + extra.Text;
            if (!_extraCodeByUse.TryGetValue(key, out int code))
            {
                code = FontEmbedder.GlyphCount(Face) + ExtraCodes.Count;
                if (code > 0xFFFF)
                {
                    return null;
                }

                ExtraCodes.Add(code, extra);
                _extraCodeByUse.Add(key, code);
            }

            return code;
        }
    }

    // Splits text into script runs, then each run into maximal pieces drawn by
    // one face (chosen → LiPi(script) → emoji; the primary carries notdef).
    private List<Piece> Pieces(string text)
    {
        List<Piece> pieces = new List<Piece>();
        foreach (ScriptRun run in ScriptClassifier.Split(text))
        {
            FontFace lipi = LipiFace(run.Script);
            FontFace emoji = EmojiFace();
            StringBuilder current = new StringBuilder();
            FontFace? currentFace = null;
            bool currentIsEmoji = false;

            foreach (int cp in Codepoints(run.Text))
            {
                bool useEmoji = _chosen is null
                    ? lipi.GetGlyphIndex(cp) <= 0 && emoji.GetGlyphIndex(cp) > 0
                    : _chosen.GetGlyphIndex(cp) <= 0 && lipi.GetGlyphIndex(cp) <= 0 && emoji.GetGlyphIndex(cp) > 0;
                FontFace face = useEmoji ? emoji : Primary(cp, lipi);

                if (currentFace is not null && (!ReferenceEquals(face, currentFace) || useEmoji != currentIsEmoji))
                {
                    pieces.Add(new Piece(currentFace, current.ToString(), currentIsEmoji ? LipiScript.Latin : run.Script));
                    current.Clear();
                }

                current.Append(char.ConvertFromUtf32(cp));
                currentFace = face;
                currentIsEmoji = useEmoji;
            }

            if (currentFace is not null && current.Length > 0)
            {
                pieces.Add(new Piece(currentFace, current.ToString(), currentIsEmoji ? LipiScript.Latin : run.Script));
            }
        }

        return pieces;
    }

    // The primary (non-emoji) face for a code point: the chosen font when it
    // covers the code point, otherwise the LiPi face for the run's script. The
    // LiPi face also carries code points nothing covers (drawn as .notdef).
    private FontFace Primary(int codepoint, FontFace lipi)
    {
        if (_chosen is not null && _chosen.GetGlyphIndex(codepoint) > 0)
        {
            return _chosen;
        }

        return lipi;
    }

    private FontFace LipiFace(LipiScript script)
    {
        if (!_lipi.TryGetValue(script, out FontFace? face))
        {
            face = FontFace.Load(FontPack.ReadAllBytes(LipiFontSet.FileName(script)));
            _lipi[script] = face;
        }

        return face;
    }

    private FontFace EmojiFace() => _emoji ??= FontFace.Load(FontPack.ReadAllBytes("NotoEmoji-Regular.ttf"));

    private static IEnumerable<int> Codepoints(string text)
    {
        for (int i = 0; i < text.Length; i += char.IsHighSurrogate(text[i]) && i + 1 < text.Length ? 2 : 1)
        {
            yield return char.ConvertToUtf32(text, i);
        }
    }

    private static string Hex(int glyphId) => (glyphId & 0xFFFF).ToString("X4", CultureInfo.InvariantCulture);

    private static string Fmt(double value) => value.ToString("0.######", CultureInfo.InvariantCulture);
}
