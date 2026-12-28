// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.38.0 (D-1114) — text whose widths the file does not state is removed
//        whole, and the verifier does not call its page clean.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Graphics;
using Chuvadi.Pdf.Primitives;
using Chuvadi.Pdf.Rendering.DisplayList;
using Xunit;

namespace Chuvadi.Pdf.Redaction.Tests;

/// <summary>
/// A font that is not embedded, is not one of the standard 14 and states no widths:
/// each viewer draws it with its own, so no glyph can be matched with a rectangle.
/// The Checker's files (D-1113) are in Fixtures/D1114; the boxes are where Poppler
/// draws the words.
/// </summary>
public sealed class RedactionWidthDoubt3380Tests
{
    private const string Verdana = "<</Type/Font/Subtype/TrueType/BaseFont/Verdana/Encoding/WinAnsiEncoding>>";
    private const string Helvetica = "<</Type/Font/Subtype/Type1/BaseFont/Helvetica/Encoding/WinAnsiEncoding>>";
    private const string Descriptor =
        "/FontDescriptor<</Type/FontDescriptor/FontName/Foo/Flags 32/ItalicAngle 0/Ascent 800/Descent -200"
        + "/CapHeight 700/StemV 80/FontBBox[0 -200 1000 800]";

    // ── The Checker's files ──────────────────────────────────────────────

    [Theory]
    [InlineData("verdana-nowidths.pdf", 225.8, 271.5)]
    [InlineData("verdana-nowidths.pdf", 299.2, 324.2)]
    [InlineData("georgia-bold-nowidths.pdf", 225.8, 271.5)]
    [InlineData("georgia-bold-nowidths.pdf", 299.2, 324.2)]
    [InlineData("arial-nowidths.pdf", 233.5, 283.2)]
    [InlineData("arial-nowidths.pdf", 314.9, 342.6)]
    public void Font_without_widths_loses_the_whole_run_under_a_box(string file, double x0, double x1)
    {
        Result result = Redact(Fixture(file), Box(x0, x1));

        Assert.Equal(string.Empty, result.Text);
        Assert.Equal(1, result.Report.Pages[0].UncertainTextRunsRemoved);
        Assert.Equal(54, result.Report.Pages[0].GlyphsRemoved);
        PdfWarning warning = Assert.Single(result.Warnings, w => w.Kind == PdfWarningKind.TextPositionUncertain);
        Assert.Equal(1, warning.PageNumber);
        Assert.Equal("font /F1", warning.Subject);
        Assert.True(result.Verification.IsClean);
        Assert.Empty(result.Verification.UncertainPages);
    }

    [Theory]
    [InlineData("verdana-nowidths.pdf")]
    [InlineData("georgia-bold-nowidths.pdf")]
    [InlineData("arial-nowidths.pdf")]
    public void Verifier_does_not_call_such_a_page_clean(string file)
    {
        // A strip of the line that holds no glyph by the assumed widths, as in the
        // files 3.37.0 left behind.
        using PdfDocument document = Open(Fixture(file));
        RedactionVerification found = RedactionVerifier.Verify(document, new[] { new RedactionRect(0, Box(345, 350)) });

        Assert.Equal(new[] { 0 }, found.UncertainPages);
        Assert.False(found.IsClean);
    }

    [Fact]
    public void Control_with_known_widths_loses_only_the_word()
    {
        Result result = Redact(Fixture("helvetica-control.pdf"), Box(233.5, 283.2));

        Assert.Contains("Account holder: Mr Wilkinson,", result.Text, StringComparison.Ordinal);
        Assert.Contains("code 4471 follows", result.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("SECRET", result.Text, StringComparison.Ordinal);
        Assert.Equal(0, result.Report.Pages[0].UncertainTextRunsRemoved);
        Assert.Empty(result.Warnings);
        Assert.True(result.Verification.IsClean);
    }

    // ── What follows on the line ─────────────────────────────────────────

    [Theory]
    [InlineData("(Will ill till fill all illicit filling ) Tj")]
    [InlineData("[(Will ill till fill)-20( all illicit filling )] TJ")]
    public void Text_after_it_on_the_line_is_uncertain_too(string first)
    {
        // Helvetica states its widths, but where it starts depends on the Verdana
        // before it: Poppler draws the word at 201.7 to 250.4.
        byte[] pdf = Page(
            "BT /F1 12 Tf 20 100 Td " + first + " /F2 12 Tf (Name SECRET then more) Tj 0 -20 Td (Next line) Tj ET",
            Verdana, Helvetica);

        Result result = Redact(pdf, new RectangleF(201.7f, 95, 48.7f, 16));

        Assert.DoesNotContain("SECRET", result.Text, StringComparison.Ordinal);
        Assert.Contains("Next line", result.Text, StringComparison.Ordinal);
        Assert.Equal(2, result.Report.Pages[0].UncertainTextRunsRemoved);
        Assert.True(result.Verification.IsClean);
    }

    [Fact]
    public void Text_after_a_removed_run_keeps_its_place()
    {
        byte[] pdf = Page("BT /F1 12 Tf 20 100 Td (SECRET) Tj /F2 12 Tf [-30000 (far away)] TJ ET", Verdana, Helvetica);

        using PdfDocument before = Open(pdf);
        Result result = Redact(pdf, new RectangleF(20, 95, 30, 16));

        Assert.Equal("far away", result.Text.Trim());
        using PdfDocument after = Open(result.Bytes);
        Assert.Equal(
            before.GetTextRuns(0).Single(r => r.Unicode.Contains("far", StringComparison.Ordinal)).BoundingBox.X,
            after.GetTextRuns(0).Single(r => r.Unicode.Contains("far", StringComparison.Ordinal)).BoundingBox.X, 3);
    }

    // ── No more than needed ──────────────────────────────────────────────

    [Fact]
    public void Runs_out_of_reach_and_other_lines_are_kept()
    {
        byte[] pdf = Page(
            "BT /F1 12 Tf 20 100 Td (Name) Tj ET BT /F1 12 Tf 400 100 Td (SECRET code) Tj ET BT /F1 12 Tf 20 60 Td (Line below) Tj ET",
            Verdana);

        Result result = Redact(pdf, new RectangleF(400, 95, 50, 16));

        Assert.Contains("Name", result.Text, StringComparison.Ordinal);
        Assert.Contains("Line below", result.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("SECRET", result.Text, StringComparison.Ordinal);
        Assert.Equal(1, result.Report.Pages[0].UncertainTextRunsRemoved);
        Assert.True(result.Verification.IsClean);
    }

    [Fact]
    public void A_page_it_does_not_touch_is_clean()
    {
        using PdfDocument document = Open(Fixture("verdana-nowidths.pdf"));
        RedactionVerification found = RedactionVerifier.Verify(
            document, new[] { new RedactionRect(0, new RectangleF(20, 20, 100, 30)) });

        Assert.True(found.IsClean);
        Assert.Empty(found.UncertainPages);
    }

    [Fact]
    public void A_pattern_still_removes_only_its_match()
    {
        RedactionOptions options = new RedactionOptions();
        options.Patterns.Add(new PatternRule(new Regex("SECRET")));
        Result result = Redact(Fixture("verdana-nowidths.pdf"), options);

        Assert.Contains("Mr Wilkinson,", result.Text, StringComparison.Ordinal);
        Assert.Contains("code 4471 follows", result.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("SECRET", result.Text, StringComparison.Ordinal);
        Assert.Equal(6, result.Report.Pages[0].GlyphsRemoved);
        Assert.Equal(0, result.Report.Pages[0].UncertainTextRunsRemoved);
    }

    // ── Which fonts ──────────────────────────────────────────────────────

    public static TheoryData<string, string> Unstated => new TheoryData<string, string>
    {
        // Only /MissingWidth: viewers use it, the redactor assumed 500.
        { "<</Type/Font/Subtype/TrueType/BaseFont/Foo/Encoding/WinAnsiEncoding" + Descriptor + "/MissingWidth 700>>>>", "iiiiiiii SECRET" },
        // Codes outside /Widths, no /MissingWidth.
        { "<</Type/Font/Subtype/TrueType/BaseFont/Foo/Encoding/WinAnsiEncoding/FirstChar 97/LastChar 122/Widths["
            + "500 500 500 500 500 500 500 500 500 500 500 500 500 500 500 500 500 500 500 500 500 500 500 500 500 500]" + Descriptor + ">>>>", "iiiiiiii SECRET" },
        // A standard 14 font whose encoding puts W where i was.
        { "<</Type/Font/Subtype/Type1/BaseFont/Helvetica/Encoding<</Type/Encoding/BaseEncoding/WinAnsiEncoding/Differences[105/W]>>>>", "iiiiiiii SECRET" },
        // A relative of a standard 14 font, with widths of its own.
        { "<</Type/Font/Subtype/Type1/BaseFont/HelveticaNeue-Condensed/Encoding/WinAnsiEncoding>>", "iiiiiiii SECRET" },
    };

    [Theory]
    [MemberData(nameof(Unstated))]
    public void Widths_the_file_does_not_state(string font, string text)
    {
        Result result = Redact(Page("BT /F1 12 Tf 20 100 Td (" + text + ") Tj ET", font), new RectangleF(110, 95, 50, 16));

        Assert.Equal(string.Empty, result.Text);
        Assert.Equal(1, result.Report.Pages[0].UncertainTextRunsRemoved);
        Assert.True(result.Verification.IsClean);
    }

    [Theory]
    [InlineData("Helvetica")]
    [InlineData("Helvetica-BoldOblique")]
    [InlineData("TimesNewRomanPSMT")]
    [InlineData("TimesNewRomanPS-BoldItalicMT")]
    [InlineData("CourierNew,Bold")]
    [InlineData("Helvetica,Bold")]
    [InlineData("Times#20New#20Roman,Italic")]
    [InlineData("TimesNewRomanPS-BoldMT")]
    [InlineData("CourierNewPSMT")]
    public void Standard_fonts_and_their_other_names_are_known(string name)
    {
        string font = "<</Type/Font/Subtype/Type1/BaseFont/" + name + "/Encoding/WinAnsiEncoding>>";
        byte[] pdf = Page("BT /F1 12 Tf 20 100 Td (keep it's ) Tj ET BT /F1 12 Tf 300 100 Td (SECRET) Tj ET", font);

        Result result = Redact(pdf, new RectangleF(300, 95, 60, 16));

        Assert.Equal("keep it's", result.Text.Trim());
        Assert.Equal(0, result.Report.Pages[0].UncertainTextRunsRemoved);
        Assert.True(result.Verification.IsClean);
    }

    // Viewers do not take these for a standard 14 font: each draws another in its
    // place (D-1132). r8 trusted them for the start of their names.
    [Theory]
    [InlineData("Courier-Regular")]
    [InlineData("CourierStd")]
    [InlineData("CourierStd-Bold")]
    [InlineData("CourierNewPS")]
    [InlineData("CourierLTStd")]
    [InlineData("Times")]
    [InlineData("Times,Bold")]
    [InlineData("TimesLTStd-Roman")]
    [InlineData("TimesNewRomanMT")]
    [InlineData("Helvetica-Regular")]
    [InlineData("HelveticaLTStd-Roman")]
    [InlineData("ABCDEF+Courier")]
    public void Names_that_only_resemble_a_standard_font_are_not_known(string name)
    {
        string font = "<</Type/Font/Subtype/Type1/BaseFont/" + name + "/Encoding/WinAnsiEncoding>>";
        byte[] pdf = Page("BT /F1 12 Tf 72 100 Td (Account holder: Mr Wilkinson, SECRET code 4471 follows) Tj ET", font);

        // Where Poppler and MuPDF, and where PDFium, draw the word.
        foreach (RectangleF box in new[] { Box(226.3, 271.0), Box(250.2, 293.9) })
        {
            Result result = Redact(pdf, box);

            Assert.Equal(string.Empty, result.Text);
            Assert.Equal(1, result.Report.Pages[0].UncertainTextRunsRemoved);
        }

        using PdfDocument source = Open(pdf);
        Assert.False(RedactionVerifier.Verify(source, new[] { new RedactionRect(0, Box(345, 350)) }).IsClean);
    }

    // ── Text that stays is the text that was there (D-1133, F-1) ─────────

    [Theory]
    [InlineData("(SECRET \\rows) Tj")]
    [InlineData("[(SECRET )-10(\\rows)] TJ")]
    [InlineData("<534543524554200D6F7773> Tj")]
    public void Code_13_in_kept_text_stays_code_13(string show)
    {
        // A raw CR in a string is read back as LF (7.3.4.2): "flows", as TeX writes
        // it, came back with another glyph for "fl", or none.
        string widths = string.Join(' ', Enumerable.Repeat("600", 114));
        string font = "<</Type/Font/Subtype/Type1/BaseFont/ABCDEF+Foo/FirstChar 13/LastChar 126/Widths[" + widths + "]"
            + "/Encoding<</Type/Encoding/BaseEncoding/WinAnsiEncoding/Differences[10/Omega 13/fl]>>" + Descriptor + ">>>>";

        Result result = Redact(Page("BT /F1 10 Tf 20 100 Td " + show + " ET", font), new RectangleF(20.5f, 95, 35, 16));

        Assert.Equal("\uFB02ows", result.Text.Trim());
        Assert.Empty(result.Verification.UncertainPages);
        Assert.True(result.Verification.IsClean);
    }

    [Fact]
    public void Two_byte_codes_with_CR_and_LF_keep_their_bytes()
    {
        string font = "<</Type/Font/Subtype/Type0/BaseFont/Foo/Encoding/Identity-H/DescendantFonts[<</Type/Font/Subtype"
            + "/CIDFontType2/BaseFont/Foo/CIDSystemInfo<</Registry(Adobe)/Ordering(Identity)/Supplement 0>>/DW 600"
            + Descriptor + ">>>>]>>";

        Result result = Redact(
            Page("BT /F1 10 Tf 20 100 Td <0053004500430D0A000D0D0D> Tj ET", font), new RectangleF(20.5f, 95, 17, 16));

        Assert.Equal(3, result.Report.Pages[0].GlyphsRemoved / 2);
        Assert.Contains("(\\r\n\0\\r\\r\\r)", Content(result.Bytes), StringComparison.Ordinal);
    }

    [Fact]
    public void A_font_with_widths_is_untouched_by_the_rule()
    {
        string widths = string.Join(' ', Enumerable.Repeat("600", 95));
        string font = "<</Type/Font/Subtype/TrueType/BaseFont/Foo/Encoding/WinAnsiEncoding/FirstChar 32/LastChar 126/Widths["
            + widths + "]" + Descriptor + ">>>>";

        Result result = Redact(
            Page("BT /F1 10 Tf 20 100 Td (abcdefghi SECRET then) Tj ET", font), new RectangleF(80.5f, 95, 35, 16));

        // Ten characters before, six removed, all 6 points wide.
        Assert.Equal(6, result.Report.Pages[0].GlyphsRemoved);
        Assert.Contains("[(abcdefghi ) -3600 ( then)] TJ", Content(result.Bytes), StringComparison.Ordinal);
        Assert.Empty(result.Warnings);
    }

    // ── Where it can be ──────────────────────────────────────────────────

    [Fact]
    public void Text_in_a_form_is_removed_whole()
    {
        byte[] pdf = Page(
            "q 1 0 0 1 100 0 cm /X1 Do Q", new[] { Verdana },
            "BT /F1 12 Tf 20 100 Td (Will ill till fill SECRET) Tj ET");

        Result result = Redact(pdf, new RectangleF(212, 95, 40, 16));

        Assert.Equal(string.Empty, result.Text);
        Assert.Equal(1, result.Report.Pages[0].UncertainTextRunsRemoved);
        Assert.True(result.Verification.IsClean);

        using PdfDocument source = Open(pdf);
        Assert.Equal(
            new[] { 0 },
            RedactionVerifier.Verify(source, new[] { new RedactionRect(0, new RectangleF(212, 95, 40, 16)) }).UncertainPages);
    }

    [Fact]
    public void Replacement_text_stands_at_the_start_of_the_run()
    {
        RedactionOptions options = new RedactionOptions
        {
            Rectangles = new List<RedactionRect> { new RedactionRect(0, Box(225.8, 271.5), "[removed]") },
        };
        Result result = Redact(Fixture("verdana-nowidths.pdf"), options);

        Assert.Equal("[removed]", result.Text.Trim());
    }

    [Fact]
    public void Verifying_changes_nothing_and_warns_of_nothing()
    {
        List<PdfWarning> warnings = new List<PdfWarning>();
        using PdfDocument document = Open(Fixture("verdana-nowidths.pdf"), warnings);
        string before = Text(document);
        RedactionVerification found = RedactionVerifier.Verify(document, new[] { new RedactionRect(0, Box(345, 350)) });

        Assert.False(found.IsClean);
        Assert.Empty(warnings);
        Assert.Equal(before, Text(document));
    }

    // ── Helpers ──────────────────────────────────────────────────────────

    private sealed record Result(byte[] Bytes, RedactionReport Report, string Text, RedactionVerification Verification, List<PdfWarning> Warnings);

    // The Checker's box: the word as Poppler places it, half a point wider each side.
    private static RectangleF Box(double x0, double x1) => new RectangleF((float)(x0 - 0.5), 96, (float)(x1 - x0 + 1), 18);

    private static byte[] Fixture(string name) =>
        File.ReadAllBytes(System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures", "D1114", name));

    private static PdfDocument Open(byte[] pdf, List<PdfWarning>? warnings = null) =>
        PdfDocument.Open(new MemoryStream(pdf), new PdfOpenOptions { OnWarning = warnings is null ? null : warnings.Add });

    private static string Text(PdfDocument document) => string.Concat(document.GetTextRuns(0).Select(r => r.Unicode));

    private static Result Redact(byte[] pdf, RectangleF box) =>
        Redact(pdf, new RedactionOptions { Rectangles = new List<RedactionRect> { new RedactionRect(0, box) } });

    private static Result Redact(byte[] pdf, RedactionOptions options)
    {
        List<PdfWarning> warnings = new List<PdfWarning>();
        using PdfDocument document = Open(pdf, warnings);
        using MemoryStream output = new MemoryStream();
        RedactionReport report = Redactor.ApplyWithReport(output, document, options);
        byte[] bytes = output.ToArray();
        using PdfDocument written = Open(bytes);
        return new Result(
            bytes, report, Text(written), RedactionVerifier.Verify(written, options.Rectangles.ToList()), warnings);
    }

    private static string Content(byte[] pdf) => Encoding.Latin1.GetString(pdf);

    private static byte[] Page(string content, params string[] fonts) => Page(content, fonts, null);

    private static byte[] Page(string content, string[] fonts, string? form)
    {
        string resources = "<</Font<<"
            + string.Concat(fonts.Select((_, i) => string.Create(CultureInfo.InvariantCulture, $"/F{i + 1} {6 + i} 0 R"))) + ">>"
            + (form is null ? string.Empty : "/XObject<</X1 5 0 R>>") + ">>";
        List<string> objects = new List<string>
        {
            "<</Type/Catalog/Pages 2 0 R>>",
            "<</Type/Pages/Kids[3 0 R]/Count 1>>",
            "<</Type/Page/Parent 2 0 R/MediaBox[0 0 700 200]/Contents 4 0 R/Resources" + resources + ">>",
            Stream(string.Empty, content),
            form is null
                ? "null"
                : Stream("/Type/XObject/Subtype/Form/BBox[0 0 700 200]/Resources<</Font<</F1 6 0 R>>>>", form),
        };
        objects.AddRange(fonts);
        StringBuilder pdf = new StringBuilder("%PDF-1.4\n");
        List<int> offsets = new List<int>();
        for (int i = 0; i < objects.Count; i++)
        {
            offsets.Add(pdf.Length);
            pdf.Append(CultureInfo.InvariantCulture, $"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }

        int xref = pdf.Length;
        pdf.Append(CultureInfo.InvariantCulture, $"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (int offset in offsets)
        {
            pdf.Append(CultureInfo.InvariantCulture, $"{offset:D10} 00000 n \n");
        }

        pdf.Append(CultureInfo.InvariantCulture, $"trailer\n<</Size {objects.Count + 1}/Root 1 0 R>>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.Latin1.GetBytes(pdf.ToString());
    }

    private static string Stream(string entries, string content) =>
        string.Create(CultureInfo.InvariantCulture, $"<<{entries}/Length {content.Length}>>\nstream\n{content}\nendstream");
}
