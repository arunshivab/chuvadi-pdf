// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.38.0 (D-1065) — where a page can be read in more than one way, search
//        finds a phrase in each of them, once.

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

public sealed class SearchOtherReadings3380Tests
{
    // Courier 10: every letter is 6 points wide, and 1 point is a tenth of an em.

    // ── Spaces that can be read or not ────────────────────────────────────

    // Logos such as pdfTEX are set with gaps nearly as wide as a word space.
    [Theory]
    [InlineData("(pdf) Tj 19.3 0 Td (TEX) Tj")]
    [InlineData("(pdf) Tj 19.45 0 Td (TEX) Tj")]
    public async Task ALetterSpacedWord_IsFoundAsAWordAndAsItsParts(string shown)
    {
        byte[] pdf = Page("BT /F1 10 Tf 50 300 Td (the ) Tj 24 0 Td " + shown + " ( team) Tj ET");

        foreach (string query in new List<string> { "pdfTEX", "pdf TEX", "the pdfTEX team", "pdf", "TEX" })
        {
            (await Find(pdf, query)).Should().ContainSingle(query);
            (await Find(pdf, query, wholeWord: true)).Should().ContainSingle(query);
        }
    }

    [Fact]
    public async Task AWordSpace_IsNeverReadAsNone()
    {
        (await Find(Page("BT /F1 10 Tf 50 300 Td (to) Tj 13.6 0 Td (day) Tj ET"), "today")).Should().BeEmpty();
        (await Find(Page("BT /F1 10 Tf 50 300 Td (to ) Tj (day) Tj ET"), "today")).Should().BeEmpty();
    }

    // Some producers write a word space as a tab, in a piece of its own.
    [Theory]
    [InlineData("0009")]
    [InlineData("00A0")]
    [InlineData("0020")]
    public async Task ASpaceDrawnAsAPiece_IsASpace(string space)
    {
        byte[] pdf = Page("BT /F1 10 Tf 50 300 Td (text) Tj /Span <</ActualText <FEFF" + space + ">>> BDC (x) Tj EMC (stamps) Tj ET");

        (await Find(pdf, "texts")).Should().BeEmpty();
        (await Find(pdf, "text stamps", wholeWord: true)).Should().ContainSingle();
    }

    // Before 3.38.0 a space was read between any two pieces. What was found by it still is.
    [Fact]
    public async Task ASpaceBetweenPiecesThatTouch_CanBeInTheQuery()
    {
        byte[] pdf = Page("BT /F1 10 Tf 50 300 Td (office) Tj (:) Tj ( foot) Tj (note) Tj ET");

        foreach (string query in new List<string> { "office:", "office :", "footnote", "foot note", "office : foot note" })
        {
            (await Find(pdf, query, wholeWord: true)).Should().ContainSingle(query);
        }

        (await Find(pdf, "foot", wholeWord: true)).Should().BeEmpty("it is a part of footnote");
        (await Find(pdf, "offi ce")).Should().BeEmpty("no two pieces meet there");
    }

    // ── Orders ────────────────────────────────────────────────────────────

    // The left column is drawn first; its first line runs over the right one, so on
    // the page "ument" stands between "Core" and "concepts".
    [Fact]
    public async Task TwoColumns_APhraseIsFoundDownItsColumnAndAlongTheLine()
    {
        byte[] pdf = Page("BT /F1 10 Tf 50 300 Td (the Core) Tj 0 -12 Td (concepts) Tj 62 12 Td (ument) Tj 0 -12 Td (values) Tj ET");

        SearchMatch down = (await Find(pdf, "Core concepts", wholeWord: true)).Should().ContainSingle().Which;
        down.BoundingBoxes.Should().HaveCount(2);
        down.BoundingBoxes[0].X.Should().BeApproximately(74, 0.01);
        down.BoundingBoxes[0].Width.Should().BeApproximately(24, 0.01);
        down.BoundingBoxes[1].X.Should().BeApproximately(50, 0.01);
        down.BoundingBoxes[1].Y.Should().BeLessThan(down.BoundingBoxes[0].Y);

        (await Find(pdf, "ument values")).Should().ContainSingle();
        (await Find(pdf, "Core ument")).Should().ContainSingle();
        (await Find(pdf, "concepts values")).Should().ContainSingle();
        (await Find(pdf, "Coreconcepts")).Should().BeEmpty("a new line is a space");
    }

    // Two pieces that touch are read together; something else drawn between them on
    // the same line can still be searched with either.
    [Fact]
    public async Task APieceDrawnBetweenTwoThatTouch_IsFoundWithBoth()
    {
        byte[] pdf = Page("BT /F1 10 Tf 60 300 Td (X) Tj -10 0 Td (ab) Tj (cd) Tj ET");

        (await Find(pdf, "abcd", wholeWord: true)).Should().ContainSingle();
        (await Find(pdf, "ab X")).Should().ContainSingle();
        (await Find(pdf, "X cd")).Should().ContainSingle();
    }

    // "Name 24" along the line and down the column share "Name": one match, not two.
    [Fact]
    public async Task APhraseFoundInTwoOrders_IsOneMatch()
    {
        byte[] pdf = Page("BT /F1 10 Tf 50 300 Td (Name) Tj 0 -12 Td (24) Tj 50 12 Td (24) Tj ET");

        (await Find(pdf, "Name 24")).Should().ContainSingle();
        (await Find(pdf, "24")).Should().HaveCount(2);
    }

    [Fact]
    public async Task Matches_AreGivenInTheOrderOfTheText()
    {
        byte[] pdf = Page("BT /F1 10 Tf 50 300 Td (a) Tj (b) Tj 60 0 Td (a b) Tj 60 0 Td (a) Tj (b) Tj ET");

        List<SearchMatch> matches = await Find(pdf, "a b");
        matches.Should().HaveCount(3);
        matches.Select(match => match.CharacterOffset).Should().BeInAscendingOrder();
    }

    // The same without the compatibility forms.
    [Fact]
    public async Task ExactCharacters_AreReadTheSameWay()
    {
        byte[] pdf = Page("BT /F1 10 Tf 50 300 Td (pdf) Tj 19.3 0 Td (TEX) Tj ET");
        using PdfDocument document = Open(pdf);
        List<SearchMatch> matches = new List<SearchMatch>();
        await foreach (SearchMatch match in DocumentSearch.SearchAsync(document, "pdfTEX", new SearchOptions { MatchCompatibilityForms = false, CaseSensitive = true }))
        {
            matches.Add(match);
        }

        matches.Should().ContainSingle().Which.BoundingBoxes.Should().HaveCount(2);
    }

    [Theory]
    [InlineData("in ", 1)]
    [InlineData(" in", 1)]
    [InlineData(" in ", 0)]
    [InlineData(" ", 2)]
    [InlineData("in  voice", 1)]
    public async Task SpacesAroundTheQuery_Count(string query, int hits)
    {
        byte[] pdf = Page("BT /F1 10 Tf 50 300 Td (in voice in) Tj ET");

        (await Find(pdf, query)).Should().HaveCount(hits);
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
        string[] bodies =
        {
            "<</Type/Catalog/Pages 2 0 R>>",
            "<</Type/Pages/Kids[3 0 R]/Count 1>>",
            "<</Type/Page/Parent 2 0 R/MediaBox[0 0 400 400]/Contents 4 0 R/Resources<</Font<</F1 5 0 R>>>>>>",
            string.Create(CultureInfo.InvariantCulture, $"<</Length {content.Length}>>\nstream\n{content}\nendstream"),
            "<</Type/Font/Subtype/Type1/BaseFont/Courier/Encoding/WinAnsiEncoding>>",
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
}
