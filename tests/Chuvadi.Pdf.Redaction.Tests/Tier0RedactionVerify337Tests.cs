// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.37.0 (D-434, Tier 0 / RED-19) — ApplyWithReport fails closed on a
//        pattern match the verifier still finds outside the rewritten page
//        content (here an optional-content layer name), and the verifier now
//        matches XMP metadata written as XML numeric character references.

using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Chuvadi.Pdf.Documents;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Redaction.Tests;

public sealed class Tier0RedactionVerify337Tests
{
    [Fact]
    public void PatternInLayerName_FailsClosed_RED19()
    {
        // The secret is only in an OCG (layer) /Name, which the page-content
        // redactor does not rewrite. The verifier finds it, so ApplyWithReport
        // must refuse rather than write an output that still contains it.
        using PdfDocument doc = Open(new[]
        {
            "<</Type/Catalog/Pages 2 0 R/OCProperties<</OCGs[5 0 R]/D<</ON[5 0 R]>>>>>>",
            "<</Type/Pages/Kids[3 0 R]/Count 1>>",
            "<</Type/Page/Parent 2 0 R/MediaBox[0 0 200 200]/Contents 4 0 R>>",
            "<</Length 5>>\nstream\nBT ET\nendstream",
            "<</Type/OCG/Name(SECRET123)>>",
        });

        RedactionOptions options = new RedactionOptions
        {
            Patterns = new List<PatternRule> { new PatternRule("SECRET123") },
        };

        using MemoryStream output = new MemoryStream();
        Assert.Throws<RedactionException>(() => Redactor.ApplyWithReport(output, doc, options));
    }

    [Fact]
    public void VerifyPatterns_MatchesXmpNumericEntities_RED19()
    {
        // "SECRET123" written as XML decimal character references in XMP.
        const string xmp = "<x:xmpmeta xmlns:x='adobe:ns:meta/'><rdf>"
            + "&#83;&#69;&#67;&#82;&#69;&#84;&#49;&#50;&#51;</rdf></x:xmpmeta>";
        using PdfDocument doc = Open(new[]
        {
            "<</Type/Catalog/Pages 2 0 R/Metadata 5 0 R>>",
            "<</Type/Pages/Kids[3 0 R]/Count 1>>",
            "<</Type/Page/Parent 2 0 R/MediaBox[0 0 200 200]/Contents 4 0 R>>",
            "<</Length 5>>\nstream\nBT ET\nendstream",
            "<</Type/Metadata/Subtype/XML/Length " + xmp.Length.ToString(CultureInfo.InvariantCulture)
                + ">>\nstream\n" + xmp + "\nendstream",
        });

        RedactionVerification result = RedactionVerifier.VerifyPatterns(doc, new List<PatternRule> { new PatternRule("SECRET123") });

        result.IsClean.Should().BeFalse("the secret is present as XML numeric character references");
    }

    private static PdfDocument Open(string[] bodies)
    {
        StringBuilder pdf = new StringBuilder("%PDF-1.7\n");
        List<int> offsets = new List<int>();
        for (int i = 0; i < bodies.Length; i++)
        {
            offsets.Add(pdf.Length);
            pdf.Append((i + 1).ToString(CultureInfo.InvariantCulture)).Append(" 0 obj\n").Append(bodies[i]).Append("\nendobj\n");
        }

        int xref = pdf.Length;
        pdf.Append("xref\n0 ").Append((bodies.Length + 1).ToString(CultureInfo.InvariantCulture)).Append("\n0000000000 65535 f \n");
        foreach (int off in offsets)
        {
            pdf.Append(off.ToString("D10", CultureInfo.InvariantCulture)).Append(" 00000 n \n");
        }

        pdf.Append("trailer\n<</Size ").Append((bodies.Length + 1).ToString(CultureInfo.InvariantCulture)).Append("/Root 1 0 R>>\nstartxref\n").Append(xref.ToString(CultureInfo.InvariantCulture)).Append("\n%%EOF\n");
        return PdfDocument.Open(new MemoryStream(Encoding.Latin1.GetBytes(pdf.ToString())), leaveOpen: false);
    }
}
