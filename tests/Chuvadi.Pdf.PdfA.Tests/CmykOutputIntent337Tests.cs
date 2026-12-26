// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ISO 19005-2 §6.2.4 (OutputIntent); PDF 32000-1 §8.6.5.5 (ICCBased /N)
// PHASE: 3.37.0 (#76) — the PDF/A output intent reads /N from the ICC profile
//        header, so a CMYK output profile is labelled /N 4; and a CMYK output
//        intent makes DeviceCMYK colour conformant throughout the document.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Primitives;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.PdfA.Tests;

public sealed class CmykOutputIntent337Tests
{
    [Theory]
    [InlineData("CMYK", 4)]
    [InlineData("RGB ", 3)]
    [InlineData("GRAY", 1)]
    public void Build_SetsNFromProfileHeader(string space, int expectedN)
    {
        ArgumentNullException.ThrowIfNull(space);
        byte[] profile = Header(space);
        int next = 100;
        OutputIntentBuilder.Result result = OutputIntentBuilder.Build(
            profile, "test", null, () => new PdfObjectId(next++, 0));

        PdfStream? stream = result.Objects[0].GetAs<PdfStream>();
        stream.Should().NotBeNull();
        stream!.Dictionary.GetInteger(PdfName.Intern("N"), -1).Should().Be(expectedN);
    }

    [Fact]
    public void DeviceCmyk_WithCmykOutputIntent_Conforms()
    {
        PdfAResult result = Write(CmykPage(), Header("CMYK"));

        result.Succeeded.Should().BeTrue(string.Join("; ", result.Violations));
        result.Violations.Should().NotContain(v => v.Contains("DeviceCMYK", StringComparison.Ordinal));
    }

    [Fact]
    public void DeviceCmyk_WithDefaultRgbIntent_StillRefused()
    {
        // Null profile -> the bundled sRGB (N=3) output intent; DeviceCMYK is then
        // not permitted, so the file is refused (behaviour unchanged for RGB).
        PdfAResult result = Write(CmykPage(), null);

        result.Succeeded.Should().BeFalse();
        result.Violations.Should().Contain(v => v.Contains("DeviceCMYK", StringComparison.Ordinal));
    }

    private static PdfAResult Write(byte[] pdf, byte[]? outputProfile)
    {
        using PdfDocument document = PdfDocument.Open(new MemoryStream(pdf), leaveOpen: false);
        using MemoryStream output = new MemoryStream();
        return PdfAWriter.Write(output, document, new PdfAOptions
        {
            Conformance = PdfAConformance.PdfA2B,
            OutputIntentIccProfile = outputProfile,
        });
    }

    // A 132-byte ICC header carrying the given 4-char data colour-space signature
    // (bytes 16-19) and the 'acsp' marker (bytes 36-39). Enough for the output
    // intent to read /N; the checker does not parse the profile body.
    private static byte[] Header(string space)
    {
        byte[] d = new byte[132];
        for (int i = 0; i < 4; i++)
        {
            d[16 + i] = (byte)space[i];
        }

        d[36] = (byte)'a';
        d[37] = (byte)'c';
        d[38] = (byte)'s';
        d[39] = (byte)'p';
        return d;
    }

    private static byte[] CmykPage()
    {
        return Page("0 1 1 0 k 72 500 200 100 re f BT /F1 12 Tf 72 400 Td (x) Tj ET");
    }

    private static string Stream(string dict, string data) =>
        "<< " + dict + " /Length " + Encoding.Latin1.GetByteCount(data).ToString(CultureInfo.InvariantCulture) + " >>\nstream\n" + data + "\nendstream";

    private static byte[] Page(string content)
    {
        List<string> objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
            Stream(string.Empty, content),
        };

        StringBuilder sb = new StringBuilder("%PDF-1.7\n%âãÏÓ\n");
        List<int> offsets = new List<int>();
        for (int i = 0; i < objects.Count; i++)
        {
            offsets.Add(Encoding.Latin1.GetByteCount(sb.ToString()));
            sb.Append(CultureInfo.InvariantCulture, $"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }

        int xref = Encoding.Latin1.GetByteCount(sb.ToString());
        sb.Append(CultureInfo.InvariantCulture, $"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (int offset in offsets)
        {
            sb.Append(CultureInfo.InvariantCulture, $"{offset:D10} 00000 n \n");
        }

        sb.Append(CultureInfo.InvariantCulture, $"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.Latin1.GetBytes(sb.ToString());
    }
}
