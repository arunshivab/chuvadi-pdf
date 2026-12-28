// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §14.9.4 (replacement text)
// PHASE: 3.38.0 (D-1041) — search reads /ActualText, and adds no space between
//        pieces of text that touch. Latin text that was found is still found.

using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Chuvadi.Pdf.Documents;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Rendering.DisplayList.Tests;

public sealed class SearchReadsThePageText3380Tests
{
    // Courier 10: every letter is 6 points wide, so positions are exact.
    // Glyphs "abc" stand for மொழி, "de" for हिन्दी.
    private const string Tamil = "<FEFF0BAE0BCA0BB40BBF>";
    private const string Hindi = "<FEFF0939093F0928094D09260940>";

    // ── /ActualText ───────────────────────────────────────────────────────

    [Theory]
    [InlineData("/Span <</ActualText " + Tamil + ">> BDC (abc) Tj EMC", "மொழி")]
    [InlineData("/Span <</Lang (hi) /MCID 0 /E [(x) (y)] /ActualText " + Hindi + ">> BDC (de) Tj EMC", "हिन्दी")]
    [InlineData("/Span /P0 BDC (abc) Tj EMC", "மொழி")]
    [InlineData("/Span <</ActualText " + Tamil + ">> BDC (a) Tj 3 0 Td (b) Tj 1 0 Td (c) Tj EMC", "மொழி")]
    [InlineData("(No. ) Tj /Span <</ActualText " + Tamil + ">> BDC (abc) Tj EMC ( 5) Tj", "No. மொழி 5")]
    [InlineData("/Span <</ActualText " + Tamil + ">> BDC /Span <</ActualText (inner)>> BDC (abc) Tj EMC EMC", "மொழி")]
    [InlineData("/Span <</ActualText " + Tamil + ">> BDC /Fm0 Do EMC", "மொழி")]
    public async Task ReplacementText_IsWhatIsSearched(string shown, string query)
    {
        byte[] pdf = Page("BT /F1 10 Tf 50 300 Td " + shown + " ET");

        (await Find(pdf, query)).Should().ContainSingle();
        (await Find(pdf, "abc")).Should().BeEmpty("the glyphs' own text is replaced");
    }

    [Fact]
    public async Task ReplacementText_IsHighlightedOverItsGlyphs()
    {
        byte[] pdf = Page("BT /F1 10 Tf 50 300 Td (12) Tj /Span <</ActualText " + Tamil + ">> BDC (abc) Tj EMC (34) Tj ET");

        SearchMatch match = (await Find(pdf, "ழி")).Should().ContainSingle().Which;
        Rect box = match.BoundingBoxes.Should().ContainSingle().Which;
        box.X.Should().BeApproximately(62, 0.01);
        box.Width.Should().BeApproximately(18, 0.01);
    }

    [Fact]
    public async Task EmptyReplacementText_ReadsAsNothing()
    {
        byte[] pdf = Page("BT /F1 10 Tf 50 300 Td (co) Tj /Span <</ActualText ()>> BDC (-) Tj EMC (op) Tj ET");

        (await Find(pdf, "coop")).Should().ContainSingle();
    }

    // As text extraction does: a sequence with no end replaces nothing.
    [Fact]
    public async Task ReplacementTextThatNeverEnds_ReplacesNothing()
    {
        byte[] pdf = Page("BT /F1 10 Tf 50 300 Td /Span <</ActualText (gone)>> BDC (invoice) Tj ET");

        (await Find(pdf, "invoice")).Should().ContainSingle();
        (await Find(pdf, "gone")).Should().BeEmpty();
    }

    [Fact]
    public async Task AStrayEndInAForm_DoesNotEndThePagesReplacementText()
    {
        byte[] pdf = Page("BT /F1 10 Tf 50 300 Td /Span <</ActualText " + Tamil + ">> BDC /Fm1 Do (xyz) Tj EMC ET");

        (await Find(pdf, "மொழி")).Should().ContainSingle();
        (await Find(pdf, "xyz")).Should().BeEmpty();
    }

    [Fact]
    public async Task ReplacementTextLeftOpenInAForm_IsNotEndedByItsPage()
    {
        byte[] pdf = Page("/Span BMC /Fm2 Do EMC");

        (await Find(pdf, "abc")).Should().ContainSingle();
        (await Find(pdf, "gone")).Should().BeEmpty();
    }

    [Fact]
    public void TextRunsAndTheDisplayList_KeepTheGlyphsOwnText()
    {
        using PdfDocument document = Open(Page("BT /F1 10 Tf 50 300 Td /Span <</ActualText " + Tamil + ">> BDC (abc) Tj EMC ET"));

        document.GetTextRuns(0).Select(run => run.Unicode).Should().Equal("abc");
        DisplayListBuilder.Build(document, 0).OfType<TextOp>().Should().ContainSingle();
    }

    // ── Pieces that touch ─────────────────────────────────────────────────

    [Theory]
    [InlineData("(Inv) Tj (oice) Tj")]
    [InlineData("(Inv) Tj /F2 10 Tf (oice) Tj")]
    [InlineData("(I) Tj 6 0 Td (n) Tj 6 0 Td (voice) Tj")]
    [InlineData("(Inv) Tj 17 0 Td (oice) Tj")]
    [InlineData("(Inv) Tj 19 0 Td (oice) Tj")]
    [InlineData("[(Inv) -100 (oice)] TJ")]
    public async Task PiecesThatTouch_AreOneWord(string shown)
    {
        byte[] pdf = Page("BT /F1 10 Tf 50 300 Td " + shown + " ET");

        (await Find(pdf, "Invoice", wholeWord: true)).Should().ContainSingle();
        (await Find(pdf, "Inv", wholeWord: true)).Should().BeEmpty("it is a part of the word");
    }

    [Theory]
    [InlineData("0 1 -1 0 200 100 Tm", "0 1 -1 0 200 118 Tm")]
    [InlineData("0.7071 0.7071 -0.7071 0.7071 100 100 Tm", "0.7071 0.7071 -0.7071 0.7071 112.728 112.728 Tm")]
    [InlineData("0 -1 1 0 200 300 Tm", "0 -1 1 0 200 282 Tm")]
    public async Task PiecesThatTouch_AreOneWordAtAnyAngle(string first, string second)
    {
        byte[] pdf = Page("BT /F1 10 Tf " + first + " (Inv) Tj " + second + " (oice) Tj ET");

        (await Find(pdf, "Invoice")).Should().ContainSingle();
    }

    [Theory]
    [InlineData("(Total) Tj 36 0 Td (due) Tj")]
    [InlineData("(Total ) Tj (due) Tj")]
    [InlineData("(Total) Tj ( due) Tj")]
    [InlineData("[(Total) -600 (due)] TJ")]
    [InlineData("(Total) Tj 31.6 0 Td (due) Tj")]
    [InlineData("(Total) Tj 0 -12 Td (due) Tj")]
    [InlineData("(Total) Tj 200 0 Td (due) Tj")]
    public async Task PiecesWithAGap_StayTwoWords(string shown)
    {
        byte[] pdf = Page("BT /F1 10 Tf 50 300 Td " + shown + " ET");

        (await Find(pdf, "Total due")).Should().ContainSingle();
        (await Find(pdf, "Total", wholeWord: true)).Should().ContainSingle();
        (await Find(pdf, "due", wholeWord: true)).Should().ContainSingle();
        (await Find(pdf, "Totaldue")).Should().BeEmpty();
    }

    // Letters drawn twice, a little apart, to look bold.
    [Fact]
    public async Task AWordDrawnTwice_IsNotJoinedToItself()
    {
        byte[] pdf = Page("BT /F1 10 Tf 50 300 Td (Total) Tj 0.3 0 Td (Total) Tj ET");

        (await Find(pdf, "Total", wholeWord: true)).Should().HaveCount(2);
    }

    // The same with each letter of a word drawn twice before the next.
    [Fact]
    public async Task AThinLetterDrawnTwice_IsNotReadAsTwoLetters()
    {
        byte[] pdf = Page("BT /F4 10 Tf 50 300 Td (a) Tj 0.3 0 Td (a) Tj ET");

        (await Find(pdf, "aa")).Should().BeEmpty();
        (await Find(pdf, "a", wholeWord: true)).Should().HaveCount(2);
    }

    // A footnote mark touches its word. The word is still a whole word.
    [Theory]
    [InlineData("/F1 6 Tf 4 Ts")]
    [InlineData("3 Ts")]
    public async Task ARaisedMark_DoesNotHideItsWord(string raised)
    {
        byte[] pdf = Page("BT /F1 10 Tf 50 300 Td (Total) Tj " + raised + " (1) Tj 0 Ts /F1 10 Tf ( due) Tj ET");

        (await Find(pdf, "Total", wholeWord: true)).Should().ContainSingle();
        (await Find(pdf, "1", wholeWord: true)).Should().ContainSingle();
        (await Find(pdf, "Total1 due")).Should().ContainSingle();
    }

    [Fact]
    public async Task AFormulaWithALoweredDigit_IsFound()
    {
        byte[] pdf = Page("BT /F1 10 Tf 50 300 Td (H) Tj /F1 6 Tf -2 Ts (2) Tj 0 Ts /F1 10 Tf (O) Tj ET");

        (await Find(pdf, "H2O", wholeWord: true)).Should().ContainSingle();
    }

    // A small label right against larger text: one string, two words.
    [Fact]
    public async Task AChangeOfSize_IsTheEdgeOfAWord()
    {
        byte[] pdf = Page("BT /F1 6 Tf 50 300 Td (No) Tj /F1 10 Tf (Total) Tj ET");

        (await Find(pdf, "Total", wholeWord: true)).Should().ContainSingle();
        (await Find(pdf, "NoTotal")).Should().ContainSingle();
    }

    // Marks with no width of their own (F5), in a table: far apart, not one word.
    [Fact]
    public async Task MarksWithNoWidth_DoNotJoinWhatStandsApart()
    {
        byte[] pdf = Page("BT /F5 10 Tf 50 300 Td (a) Tj 40 0 Td (b) Tj /F1 10 Tf 40 0 Td (due) Tj ET");

        (await Find(pdf, "a b due")).Should().ContainSingle();
    }

    // ── Whole words ───────────────────────────────────────────────────────

    [Theory]
    [InlineData("மொழி", "மொழி", true)]
    [InlineData("மொழி", "மொழ", false)]        // stops before a vowel sign
    [InlineData("மொழி", "ழி", false)]          // starts after one
    [InlineData("மொழி", "மெ", false)]          // stops inside one: ொ is ெ and ா
    [InlineData("மொழி", "ொழி", false)]
    [InlineData("(மொழி) 5", "மொழி", true)]
    [InlineData("தமிழ் மொழி", "தமிழ்", true)]
    [InlineData("தமிழ் மொழி", "தமிழ", false)]  // stops before the virama
    [InlineData("हिन्दी", "हिन्दी", true)]
    [InlineData("हिन्दी", "हिन्", false)]
    [InlineData("हिन्दी", "दी", false)]
    [InlineData("हिन्दी", "हिन्द", false)]
    [InlineData("ക്\u200Dഷ", "ക്", false)]      // stops before a joiner
    [InlineData("cafe\u0301 menu", "cafe\u0301", true)]
    [InlineData("cafe\u0301 menu", "cafe", true)]  // an accent left over is not looked at
    [InlineData("cafe\u0301s menu", "cafe", false)]
    [InlineData("1\uFE0F\u20E3 menu", "1", true)] // a keycap
    [InlineData("café menu", "café", true)]
    [InlineData("café menu", "cafe", true)]     // as before 3.38.0
    [InlineData("naïve résumé", "résumé", true)]
    [InlineData("office offices", "office", true)]
    public async Task WholeWord_CountsMarksWithTheirLetter(string text, string query, bool found)
    {
        System.ArgumentNullException.ThrowIfNull(text);
        string hex = string.Concat(text.Select(c => ((int)c).ToString("X4", CultureInfo.InvariantCulture)));
        byte[] pdf = Page("BT /F1 10 Tf 50 300 Td /Span <</ActualText <FEFF" + hex + ">>> BDC (abc) Tj EMC ET");

        (await Find(pdf, query, wholeWord: true)).Should().HaveCount(found ? 1 : 0);
        (await Find(pdf, query)).Should().NotBeEmpty("it is there, as part of a word at least");
    }

    // A vowel sign drawn higher than its letter is still part of the word.
    [Fact]
    public async Task ARaisedVowelSign_IsNotTheEdgeOfAWord()
    {
        byte[] pdf = Page("BT /F1 10 Tf 50 300 Td /Span <</ActualText <FEFF0BB4>>> BDC (a) Tj EMC " +
            "3 Ts /Span <</ActualText <FEFF0BBF>>> BDC (b) Tj EMC ET");

        (await Find(pdf, "ழி", wholeWord: true)).Should().ContainSingle();
        (await Find(pdf, "ழ", wholeWord: true)).Should().BeEmpty();
    }

    // ── Highlights ────────────────────────────────────────────────────────

    // F4 is 3 points wide for every letter, by a /Widths array that is an indirect
    // object, as most producers write it. Taken for 5 points, "cd" seemed to
    // start before "ab" ended and was highlighted too far to the right.
    [Fact]
    public async Task IndirectWidths_AreReadForGapsAndHighlights()
    {
        byte[] pdf = Page("BT /F4 10 Tf 50 300 Td (ab) Tj 8 0 Td (cdef) Tj ET");

        (await Find(pdf, "ab cdef")).Should().ContainSingle();
        Rect box = (await Find(pdf, "ef")).Should().ContainSingle().Which.BoundingBoxes.Should().ContainSingle().Which;
        box.X.Should().BeApproximately(64, 0.01);
        box.Width.Should().BeApproximately(6, 0.01);
    }

    // F3 maps "Q" to three characters: letters after it were highlighted two
    // glyphs too far to the right.
    [Fact]
    public async Task AGlyphThatStandsForSeveralCharacters_DoesNotShiftTheHighlight()
    {
        byte[] pdf = Page("BT /F3 10 Tf 50 300 Td (oQcexyz) Tj ET");

        Rect box = (await Find(pdf, "ce")).Should().ContainSingle().Which.BoundingBoxes.Should().ContainSingle().Which;
        box.X.Should().BeApproximately(62, 0.01);
        box.Width.Should().BeApproximately(12, 0.01);
    }

    private static async Task<List<SearchMatch>> Find(byte[] pdf, string query, bool wholeWord = false)
    {
        using PdfDocument document = Open(pdf);
        List<SearchMatch> matches = new List<SearchMatch>();
        await foreach (SearchMatch match in DocumentSearch.SearchAsync(document, query, new SearchOptions { WholeWord = wholeWord }))
        {
            matches.Add(match);
        }

        return matches;
    }

    private static PdfDocument Open(byte[] pdf) => PdfDocument.Open(new MemoryStream(pdf));

    private static byte[] Page(string content)
    {
        const string Cmap =
            "/CIDInit /ProcSet findresource begin 12 dict begin begincmap /CMapName /T def " +
            "1 begincodespacerange <00> <FF> endcodespacerange 1 beginbfrange <20> <7E> <0020> endbfrange " +
            "1 beginbfchar <51> <006600660069> endbfchar endcmap CMapName currentdict /CMap defineresource pop end end";
        string[] bodies =
        {
            "<</Type/Catalog/Pages 2 0 R>>",
            "<</Type/Pages/Kids[3 0 R]/Count 1>>",
            "<</Type/Page/Parent 2 0 R/MediaBox[0 0 400 400]/Contents 4 0 R/Resources<</Font<</F1 5 0 R/F2 6 0 R/F3 7 0 R/F4 11 0 R/F5 15 0 R>>" +
                "/XObject<</Fm0 9 0 R/Fm1 10 0 R/Fm2 16 0 R>>/Properties<</P0<</ActualText " + Tamil + ">>>>>>>>",
            Stream(string.Empty, content),
            "<</Type/Font/Subtype/Type1/BaseFont/Courier/Encoding/WinAnsiEncoding>>",
            "<</Type/Font/Subtype/Type1/BaseFont/Courier-Bold/Encoding/WinAnsiEncoding>>",
            "<</Type/Font/Subtype/Type1/BaseFont/Courier/Encoding/WinAnsiEncoding/ToUnicode 8 0 R>>",
            Stream(string.Empty, Cmap),
            Stream("/Type/XObject/Subtype/Form/BBox[0 0 400 400]/Resources<</Font<</F1 5 0 R>>>>", "BT /F1 10 Tf 50 300 Td (abc) Tj ET"),
            Stream("/Type/XObject/Subtype/Form/BBox[0 0 400 400]", "EMC EMC"),
            "<</Type/Font/Subtype/TrueType/BaseFont/Narrow/Encoding/WinAnsiEncoding/FirstChar 12 0 R/LastChar 102/Widths 13 0 R>>",
            "97",
            "[300 300 300 14 0 R 300 300]",
            "300",
            "<</Type/Font/Subtype/TrueType/BaseFont/Marks/Encoding/WinAnsiEncoding/FirstChar 97/LastChar 98/Widths[0 0]>>",
            Stream("/Type/XObject/Subtype/Form/BBox[0 0 400 400]/Resources<</Font<</F1 5 0 R>>>>", "/Span <</ActualText (gone)>> BDC BT /F1 10 Tf 50 300 Td (abc) Tj ET"),
        };

        StringBuilder pdf = new StringBuilder("%PDF-1.7\n");
        List<int> offsets = new List<int>();
        for (int i = 0; i < bodies.Length; i++)
        {
            offsets.Add(pdf.Length);
            pdf.Append(CultureInfo.InvariantCulture, $"{i + 1} 0 obj\n{bodies[i]}\nendobj\n");
        }

        int xref = pdf.Length;
        pdf.Append(CultureInfo.InvariantCulture, $"xref\n0 {bodies.Length + 1}\n0000000000 65535 f \n");
        foreach (int offset in offsets)
        {
            pdf.Append(CultureInfo.InvariantCulture, $"{offset:D10} 00000 n \n");
        }

        pdf.Append(CultureInfo.InvariantCulture, $"trailer\n<</Size {bodies.Length + 1}/Root 1 0 R>>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.Latin1.GetBytes(pdf.ToString());
    }

    private static string Stream(string entries, string data) =>
        string.Create(CultureInfo.InvariantCulture, $"<<{entries}/Length {data.Length}>>\nstream\n{data}\nendstream");
}
