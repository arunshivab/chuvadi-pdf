// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.34.0 — shaped clusters drawn in text order get per-glyph
//        ToUnicode instead of /ActualText, so viewers that copy span by span
//        (Edge) do not put a space between them ("அருண் சி வா").
// SPEC:  PDF 32000-1:2008 §9.10.3 (ToUnicode CMaps), §14.9.4 (/ActualText).

using System.Globalization;
using System.IO;
using System.Text;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Operations;
using Chuvadi.Pdf.TestSupport;
using Chuvadi.Pdf.Text;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Integration.Tests;

public sealed class IndicCopyText3340Tests
{
    private const string HelvResources = "<</Font<</Helv<</Type/Font/Subtype/Type1/BaseFont/Helvetica/Encoding/WinAnsiEncoding>>>>>>";

    [Fact]
    public void InOrderClusters_UseToUnicode_NotActualText()
    {
        const string Value = "அருண் சிவா";
        PdfFileOracle flat = FlattenedOracle(Value, out string text);

        text.Should().Be(Value);
        // D-508 §A: search the WHOLE file (oracle: xref + raw scan + decoded
        // streams), not the lazily-loaded object set — a negative check over
        // the lazy set passes trivially when the appearance stream was never
        // loaded. The reordered-cluster test below is the positive control, so
        // neither assertion can hold vacuously.
        flat.Contains("/ActualText").Should().BeFalse(
            "சி and வா are drawn in text order, one glyph per code point");
    }

    [Fact]
    public void ReorderedCluster_KeepsActualText()
    {
        // கொ draws the vowel sign ெ before க, so its text cannot come from the
        // glyphs in order.
        const string Value = "கொ";
        PdfFileOracle flat = FlattenedOracle(Value, out string text);

        text.Should().Be(Value);
        flat.Contains("/ActualText").Should().BeTrue();
    }

    private static PdfFileOracle FlattenedOracle(string value, out string text)
    {
        string widget = "<</Type/Annot/Subtype/Widget/FT/Tx/T(name)/V" + Hex(value) + "/Rect[10 100 190 130]/F 4/P PAGE/DA(/Helv 12 Tf 0 g)>>";
        byte[] pdf = TestPdf.OnePage(string.Empty, HelvResources, new[] { widget }, "<</Fields[FIELDS]/NeedAppearances false/DR " + HelvResources + ">>");
        using PdfDocument doc = TestPdf.Open(pdf);
        using MemoryStream output = new MemoryStream();
        AnnotationFlattener.Flatten(output, doc);
        byte[] flattened = output.ToArray();

        using PdfDocument flat = PdfDocument.Open(new MemoryStream(flattened));
        text = new TextExtractor(flat.Objects).ExtractText(flat.Pages[0]).Trim();
        return PdfFileOracle.Read(flattened);
    }

    private static string Hex(string text)
    {
        StringBuilder sb = new StringBuilder("<FEFF");
        foreach (char c in text)
        {
            sb.Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
        }

        return sb.Append('>').ToString();
    }
}
