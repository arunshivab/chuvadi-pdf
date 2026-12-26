// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §7.3.3 (numeric objects)
// PHASE: 3.35.0 (backlog 66, D-385) — reals keep enough digits not to change.
//        3.37.0 (D-523 A, data integrity) — a value that originated in single
//        precision stays short, but any higher-precision real is written with
//        FULL round-trip precision, so a real read from the source never loses a
//        digit on save (58.421211 must not become 58.42121).

using System.Collections.Generic;
using System.IO;
using System.Text;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.IO.Tests;

public sealed class RealPrecision3350Tests
{
    [Theory]
    [InlineData(1.0833334d, "1.0833334")]       // issue18529's /BBox value
    [InlineData(0.1f, "0.1")]                    // a genuine single-precision value stays short
    [InlineData(612.5d, "612.5")]
    [InlineData(0.3333333f, "0.3333333")]        // single precision at 7 digits
    [InlineData(1.0000001f, "1.0000001")]        // the float just above 1 needs 8
    [InlineData(123456.75d, "123456.75")]
    public void Reals_KeepSinglePrecision_InTheFewestDigits(double value, string expected)
    {
        Write(value).Should().Contain("/V " + expected + "\n");
    }

    [Theory]
    [InlineData(58.421211d, "58.421211")]        // the Checker's LiveCycle /R value (D-523 A)
    [InlineData(0.333333333333d, "0.333333333333")]
    [InlineData(1.00000012d, "1.00000012")]
    [InlineData(0.00001234d, "0.00001234")]      // D-525 A-2: tiny values must not cap at 6 decimals
    [InlineData(0.0000001d, "0.0000001")]        // 1E-07 had collapsed to 0.0
    [InlineData(1.23e-10d, "0.000000000123")]    // 1.23E-10 had collapsed to 0.0
    [InlineData(1234567.25d, "1234567.25")]      // D-525 A-3: large float-exact value; had become 1234567.2
    [InlineData(-1234567.25d, "-1234567.25")]    // A-3, negative
    [InlineData(524288.0625d, "524288.0625")]    // A-3, just below 2^20 (float spacing 0.0625)
    public void Reals_ReadAtHigherPrecision_KeepEveryDigit(double value, string expected)
    {
        // A double that is not a single-precision value is written with full
        // round-trip precision, so a real read from the source is not truncated.
        Write(value).Should().Contain("/V " + expected + "\n");
    }

    [Fact]
    public void ARealWrittenAndReadBack_KeepsSinglePrecision()
    {
        string text = Write(1.0833334d);
        int start = text.IndexOf("/V ", System.StringComparison.Ordinal) + 3;
        string written = text.Substring(start, text.IndexOf('\n', start) - start);

        double back = double.Parse(written, System.Globalization.CultureInfo.InvariantCulture);
        ((float)back).Should().Be((float)1.0833334d);
    }

    private static string Write(double value)
    {
        PdfDictionary dict = new PdfDictionary();
        dict.Set(PdfName.Intern("V"), new PdfReal(value));
        PdfDictionary trailer = new PdfDictionary();
        trailer.Set(PdfName.Root, new PdfReference(1, 0));
        using MemoryStream output = new MemoryStream();
        PdfWriter.Write(output, new List<PdfIndirectObject> { new PdfIndirectObject(new PdfObjectId(1, 0), dict) }, trailer);
        return Encoding.ASCII.GetString(output.ToArray());
    }
}
