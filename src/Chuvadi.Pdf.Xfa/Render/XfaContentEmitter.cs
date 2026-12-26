// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: LA-23b Phase B — content emission.

using System;
using System.Collections.Generic;
using System.Globalization;
using Chuvadi.Pdf.Authoring;
using Chuvadi.Pdf.Xfa.Layout;
using Chuvadi.Pdf.Xfa.Model;

namespace Chuvadi.Pdf.Xfa.Render;

/// <summary>
/// Emits a list of positioned <see cref="XfaBox"/>es onto a
/// <see cref="PageBuilder"/> using the authoring layer's drawing primitives.
/// </summary>
internal static class XfaContentEmitter
{
    private const string DefaultFont = "Helvetica";
    private const double DefaultFontSize = 10.0;

    internal static void Emit(PageBuilder page, IReadOnlyList<XfaBox> boxes)
    {
        foreach (XfaBox box in boxes)
        {
            EmitFillAndBorder(page, box);

            if (box.Widget == XfaUiKind.CheckButton)
            {
                XfaWidgetPainter.PaintCheckButton(page, box);
                continue;
            }

            if (box.Widget == XfaUiKind.Signature)
            {
                XfaWidgetPainter.PaintSignature(page, box);
                continue;
            }

            if (box.Widget == XfaUiKind.ImageEdit)
            {
                EmitImage(page, box);
                continue;
            }

            if (box.Text is { Length: > 0 })
            {
                EmitText(page, box);
            }
        }
    }

    // Draws an image field's payload when present (JPEG/PNG/TIFF/BMP per the
    // authoring layer), or a light placeholder outline when the field carries
    // no usable image data.
    private static void EmitImage(PageBuilder page, XfaBox box)
    {
        if (box.Width <= 0 || box.Height <= 0)
        {
            return;
        }

        if (box.ImageBytes is { } payload && IsSupportedImage(payload.Span))
        {
            page.DrawImage(payload.ToArray(), box.X, box.Y, box.Width, box.Height);
            return;
        }

        page.DrawRectangle(box.X, box.Y, box.Width, box.Height,
            fill: null, stroke: Colors.LightGray, strokeWidth: 0.5);
    }

    // Magic-number sniff for the formats the authoring layer decodes.
    private static bool IsSupportedImage(ReadOnlySpan<byte> data)
    {
        if (data.Length < 4)
        {
            return false;
        }

        bool png = data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47;
        bool jpeg = data[0] == 0xFF && data[1] == 0xD8;
        bool bmp = data[0] == 0x42 && data[1] == 0x4D;
        bool tiffLe = data[0] == 0x49 && data[1] == 0x49 && data[2] == 0x2A;
        bool tiffBe = data[0] == 0x4D && data[1] == 0x4D && data[2] == 0x00 && data[3] == 0x2A;
        return png || jpeg || bmp || tiffLe || tiffBe;
    }

    private static void EmitFillAndBorder(PageBuilder page, XfaBox box)
    {
        if (box.Border is null || box.Width <= 0 || box.Height <= 0)
        {
            return;
        }

        Color? fill = ParseColor(box.Border.FillColor);
        Color? stroke = box.Border.HasEdge ? ParseColor(box.Border.EdgeColor) ?? Colors.Black : null;
        double strokeWidth = box.Border.EdgeThickness.Points > 0 ? box.Border.EdgeThickness.Points : 0.5;

        if (fill is null && stroke is null)
        {
            return;
        }

        page.DrawRectangle(box.X, box.Y, box.Width, box.Height, fill, stroke, strokeWidth);
    }

    private static void EmitText(PageBuilder page, XfaBox box)
    {
        double size = box.Font?.Size > 0 ? box.Font.Size : DefaultFontSize;
        Color color = ParseColor(box.Font?.Color) ?? Colors.Black;

        // 3.37.0 (backlog #80): separators collapse to a space either way. If any
        // character is outside WinAnsi (Tamil/Indic and other scripts), draw the
        // run with the automatic LiPi faces so real glyphs appear instead of '?';
        // WinAnsi-only text keeps its standard font, so existing forms are
        // byte-identical.
        string cleaned = CollapseSeparators(box.Text!);
        bool useLipi = HasNonWinAnsi(cleaned);
        string fontName = useLipi ? LipiLogicalFont : ResolveFontName(box.Font);
        string text = useLipi ? cleaned : ForStandardFont(cleaned);

        double textWidth = EstimateTextWidth(text, size);
        double x = box.HAlign switch
        {
            XfaHAlign.Center => box.X + ((box.Width - textWidth) / 2.0),
            XfaHAlign.Right => box.Right - textWidth,
            _ => box.X,
        };

        // Baseline: place text within the box using a simple ascent approximation.
        double ascent = size * 0.8;
        double y = box.VAlign switch
        {
            XfaVAlign.Middle => box.Y + ((box.Height + ascent) / 2.0),
            XfaVAlign.Bottom => box.Bottom - (size * 0.2),
            _ => box.Y + ascent,
        };

        page.DrawText(text, x, y, fontName, size, color);
    }

    // The logical name that makes PageBuilder.DrawText select the bundled LiPi
    // faces per script (registered via PdfDocumentBuilder.UseLipiFonts).
    private const string LipiLogicalFont = "Lipi";

    // Replaces line/paragraph separators with a space, leaving every other
    // character intact (XFA boxes render as a single run).
    private static string CollapseSeparators(string text)
    {
        System.Text.StringBuilder? sb = null;
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            UnicodeCategory category = CharUnicodeInfo.GetUnicodeCategory(ch);
            if (category is UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)
            {
                sb ??= new System.Text.StringBuilder(text, 0, i, text.Length);
                sb.Append(' ');
                continue;
            }

            sb?.Append(ch);
        }

        return sb?.ToString() ?? text;
    }

    // True when any character is outside WinAnsiEncoding (so a standard font
    // could not draw it), e.g. Tamil or other Indic scripts.
    private static bool HasNonWinAnsi(string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            bool pair = char.IsHighSurrogate(ch) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]);
            int scalar = pair ? char.ConvertToUtf32(ch, text[i + 1]) : ch;
            if (!WinAnsiEncoding.CanEncode(scalar))
            {
                return true;
            }

            if (pair)
            {
                i++;
            }
        }

        return false;
    }

    // 3.35.0 (AUT-01): the form's text is drawn with a standard font, which
    // shows only WinAnsiEncoding characters. A line or paragraph separator is
    // drawn as a space and any other character outside the encoding as '?',
    // so a form renders as before; before, such a character was written as
    // whatever its low byte meant.
    private static string ForStandardFont(string text)
    {
        System.Text.StringBuilder? sb = null;
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            bool pair = char.IsHighSurrogate(ch) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]);
            int scalar = pair ? char.ConvertToUtf32(ch, text[i + 1]) : ch;
            if (WinAnsiEncoding.CanEncode(scalar))
            {
                sb?.Append(ch);
                continue;
            }

            sb ??= new System.Text.StringBuilder(text, 0, i, text.Length);
            UnicodeCategory category = CharUnicodeInfo.GetUnicodeCategory(ch);
            sb.Append(category is UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator ? ' ' : '?');
            if (pair)
            {
                i++;
            }
        }

        return sb?.ToString() ?? text;
    }

    private static string ResolveFontName(XfaFont? font)
    {
        if (font is null || string.IsNullOrEmpty(font.Typeface))
        {
            return DefaultFont;
        }

        string baseName = MapTypeface(font.Typeface!);

        // Times uses distinct Standard-14 names (Times-Bold, Times-Italic,
        // Times-BoldItalic) rather than the Helvetica/Courier suffix scheme.
        if (baseName == "Times-Roman")
        {
            if (font.Bold && font.Italic)
            {
                return "Times-BoldItalic";
            }

            if (font.Bold)
            {
                return "Times-Bold";
            }

            if (font.Italic)
            {
                return "Times-Italic";
            }

            return "Times-Roman";
        }

        if (font.Bold && font.Italic)
        {
            return baseName + "-BoldOblique";
        }

        if (font.Bold)
        {
            return baseName + "-Bold";
        }

        if (font.Italic)
        {
            return baseName + "-Oblique";
        }

        return baseName;
    }

    // Maps common XFA typeface names onto the Standard-14 base families the
    // authoring layer measures. Unknown faces fall back to Helvetica.
    private static string MapTypeface(string typeface)
    {
        string lower = typeface.ToUpperInvariant();
        if (lower.Contains("TIMES", StringComparison.Ordinal)
            || lower.Contains("SERIF", StringComparison.Ordinal)
            || lower.Contains("GEORGIA", StringComparison.Ordinal))
        {
            return "Times-Roman";
        }

        if (lower.Contains("COURIER", StringComparison.Ordinal)
            || lower.Contains("MONO", StringComparison.Ordinal)
            || lower.Contains("CONSOLAS", StringComparison.Ordinal))
        {
            return "Courier";
        }

        return "Helvetica";
    }

    // Approximate text width for alignment within a box. Standard-14 proportional
    // faces average roughly 0.5em per character; this is adequate for positioning
    // text within an explicitly-sized XFA box. Exact metrics are applied by the
    // glyph-level emission in the authoring layer.
    private static double EstimateTextWidth(string text, double size)
    {
        return text.Length * size * 0.5;
    }

    // Parses an XFA "r,g,b" colour triple (each 0-255) into an authoring Color.
    internal static Color? ParseColor(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string[] parts = value.Split(',');
        if (parts.Length != 3)
        {
            return null;
        }

        if (byte.TryParse(parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out byte r)
            && byte.TryParse(parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out byte g)
            && byte.TryParse(parts[2].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out byte b))
        {
            return Color.FromBytes(r, g, b);
        }

        return null;
    }
}
