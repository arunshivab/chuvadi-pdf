// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §9.6–9.7 — fonts; XFA text rendering
// PHASE: 3.37.0 (backlog #80) — XFA form text in a non-WinAnsi script (Tamil,
//        other Indic) renders with the bundled LiPi faces instead of '?'.

using System.IO;
using Chuvadi.Pdf.Authoring;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Text;
using Chuvadi.Pdf.Xfa.Layout;
using Chuvadi.Pdf.Xfa.Render;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Xfa.Tests;

public sealed class XfaLipiEmbed337Tests
{
    private const string Tamil = "தமிழ்"; // தமிழ்

    [Fact]
    public void XfaText_Tamil_RendersRealGlyphs_NotQuestionMarks()
    {
        byte[] pdf = RenderBox(Tamil);
        string extracted = Extract(pdf);

        extracted.Should().Contain(Tamil, "the Tamil run is drawn with the embedded LiPi face, not '?'");
        extracted.Should().NotContain("?", "non-WinAnsi characters are no longer replaced with '?'");
    }

    [Fact]
    public void XfaText_WinAnsi_Unchanged()
    {
        byte[] pdf = RenderBox("Hello");
        string extracted = Extract(pdf);

        extracted.Should().Contain("Hello", "WinAnsi text keeps its standard font and draws as before");
    }

    private static byte[] RenderBox(string text)
    {
        PdfDocumentBuilder builder = PdfDocumentBuilder.Create().UseLipiFonts();
        PageBuilder page = builder.AddPage(PageSize.A4);
        XfaBox box = new XfaBox(50, 50, 400, 24) { Text = text };
        XfaContentEmitter.Emit(page, new[] { box });
        return builder.ToByteArray();
    }

    private static string Extract(byte[] pdf)
    {
        using PdfDocument doc = PdfDocument.Open(new MemoryStream(pdf), leaveOpen: true);
        return new TextExtractor(doc.Objects).ExtractText(doc.Pages[0]);
    }
}
