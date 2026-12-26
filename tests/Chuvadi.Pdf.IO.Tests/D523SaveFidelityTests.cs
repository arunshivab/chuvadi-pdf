// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §7.3.5 (name objects), §7.5.5 (trailer)
// PHASE: 3.37.0 (D-523) — two save-fidelity fixes the Checker found in the
//        shared writer (they affect the plain and the linearized save alike):
//   B  a name whose value contains a delimiter ( ) < > [ ] { } / % must be
//      #XX-escaped, or e.g. the MIME subtype "text/plain" is written as the two
//      names /text /plain and the surrounding dictionary is corrupted.
//   C  Write must not mutate the caller's trailer dictionary (it used to add its
//      synthesized /Info, /Size and /ID to it), or a reused trailer dangles.
// (D-523 A, the real-precision fix, is covered by RealPrecision3350Tests.)

using System.Collections.Generic;
using System.IO;
using System.Text;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.IO.Tests;

public sealed class D523SaveFidelityTests
{
    [Fact]
    public void NameValueWithDelimiter_IsEscapedAndRoundTrips()
    {
        PdfDictionary catalog = new PdfDictionary();
        catalog.Set(PdfName.Type, PdfName.Intern("Catalog"));
        catalog.Set(PdfName.Intern("Pages"), new PdfReference(2, 0));
        // A name whose value is "text/plain" (a real MIME subtype, PDF/A-3 and
        // e-invoice attachments use these).
        catalog.Set(PdfName.Intern("TestName"), PdfName.Intern("text/plain"));

        PdfDictionary pages = new PdfDictionary();
        pages.Set(PdfName.Type, PdfName.Intern("Pages"));
        pages.Set(PdfName.Intern("Kids"), new PdfArray(new PdfPrimitive[] { new PdfReference(3, 0) }));
        pages.Set(PdfName.Intern("Count"), 1);

        PdfDictionary page = new PdfDictionary();
        page.Set(PdfName.Type, PdfName.Intern("Page"));
        page.Set(PdfName.Intern("Parent"), new PdfReference(2, 0));
        page.Set(PdfName.MediaBox, new PdfArray(new PdfPrimitive[]
        {
            new PdfInteger(0), new PdfInteger(0), new PdfInteger(612), new PdfInteger(792),
        }));

        PdfDictionary trailer = new PdfDictionary();
        trailer.Set(PdfName.Root, new PdfReference(1, 0));

        using MemoryStream output = new MemoryStream();
        PdfWriter.Write(output, new List<PdfIndirectObject>
        {
            new PdfIndirectObject(new PdfObjectId(1, 0), catalog),
            new PdfIndirectObject(new PdfObjectId(2, 0), pages),
            new PdfIndirectObject(new PdfObjectId(3, 0), page),
        }, trailer);

        byte[] bytes = output.ToArray();

        // The delimiter is escaped: the name is /text#2Fplain, not /text/plain.
        string text = Encoding.ASCII.GetString(bytes);
        text.Should().Contain("text#2Fplain");
        text.Should().NotContain("/text/plain");

        // And it reads back as the single name "text/plain".
        using PdfDocument doc = PdfDocument.Open(new MemoryStream(bytes), leaveOpen: false);
        PdfDictionary reopened = (PdfDictionary)doc.Objects.Resolve(new PdfReference(1, 0));
        reopened.TryGetValue(PdfName.Intern("TestName"), out PdfPrimitive? value).Should().BeTrue();
        (value as PdfName)!.Value.Should().Be("text/plain");
    }

    [Fact]
    public void Write_DoesNotMutateTheCallerTrailer()
    {
        PdfDictionary dict = new PdfDictionary();
        dict.Set(PdfName.Type, PdfName.Intern("Catalog"));

        PdfDictionary trailer = new PdfDictionary();
        trailer.Set(PdfName.Root, new PdfReference(1, 0));

        using MemoryStream output = new MemoryStream();
        PdfWriter.Write(output, new List<PdfIndirectObject> { new PdfIndirectObject(new PdfObjectId(1, 0), dict) }, trailer);

        // The writer adds /Size, /ID and /Info as it serializes — but to its own
        // copy, never the dictionary the caller passed (D-523 C).
        trailer.ContainsKey(PdfName.Intern("Info")).Should().BeFalse("the writer must not add /Info to the caller's trailer");
        trailer.ContainsKey(PdfName.Size).Should().BeFalse("the writer must not add /Size to the caller's trailer");
        trailer.ContainsKey(PdfName.Intern("ID")).Should().BeFalse("the writer must not add /ID to the caller's trailer");
        trailer.Keys.Should().ContainSingle().Which.Value.Should().Be("Root");
    }
}
