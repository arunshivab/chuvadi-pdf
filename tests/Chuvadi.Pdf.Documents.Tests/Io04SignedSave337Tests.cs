// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §12.8 — Digital signatures
// PHASE: 3.37.0 (D-421, IO-04) — Save refuses a signed document unless the caller
//        opts in to overwriting the signature.

using System;
using System.Collections.Generic;
using System.IO;
using Chuvadi.Pdf.IO;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Documents.Tests;

public sealed class Io04SignedSave337Tests
{
    [Fact]
    public void Save_SignedDocument_NoOptIn_Throws()
    {
        using PdfDocument doc = PdfDocument.Open(new MemoryStream(SignedPdf()), leaveOpen: true);

        using MemoryStream output = new MemoryStream();
        Action act = () => doc.Save(output);

        act.Should().Throw<SignedDocumentModificationException>(
            "a full save would invalidate the existing signature");
    }

    [Fact]
    public void Save_SignedDocument_WithOptIn_Writes()
    {
        using PdfDocument doc = PdfDocument.Open(new MemoryStream(SignedPdf()), leaveOpen: true);

        using MemoryStream output = new MemoryStream();
        doc.Save(output, allowSignedOverwrite: true);

        // D-508 §D: a non-empty buffer is not proof of a valid save. Reopen the
        // output and confirm it parses as a one-page PDF.
        output.Length.Should().BeGreaterThan(0, "the opt-in flag allows the overwrite");
        using PdfDocument reopened = PdfDocument.Open(new MemoryStream(output.ToArray()), leaveOpen: true);
        reopened.PageCount.Should().Be(1, "the overwritten document must still be a valid one-page PDF");
    }

    [Fact]
    public void Save_UnsignedDocument_Writes()
    {
        using PdfDocument doc = PdfDocument.Open(new MemoryStream(UnsignedPdf()), leaveOpen: true);

        using MemoryStream output = new MemoryStream();
        doc.Save(output);

        // D-508 §D: reopen and verify, not just a non-empty buffer.
        output.Length.Should().BeGreaterThan(0, "an unsigned document saves as before");
        using PdfDocument reopened = PdfDocument.Open(new MemoryStream(output.ToArray()), leaveOpen: true);
        reopened.PageCount.Should().Be(1, "the saved document must reopen as a valid one-page PDF");
    }

    private static byte[] UnsignedPdf()
    {
        return BuildPdf(includeSignature: false);
    }

    private static byte[] SignedPdf()
    {
        return BuildPdf(includeSignature: true);
    }

    private static byte[] BuildPdf(bool includeSignature)
    {
        PdfObjectId catalogId = new(1, 0);
        PdfObjectId pagesId = new(2, 0);
        PdfObjectId pageId = new(3, 0);

        PdfDictionary pageDict = new();
        pageDict.Set(PdfName.Type, PdfName.Page);
        pageDict.Set(PdfName.Parent, new PdfReference(pagesId));
        pageDict.Set(PdfName.MediaBox, new PdfArray([
            new PdfInteger(0), new PdfInteger(0), new PdfInteger(612), new PdfInteger(792),
        ]));

        PdfDictionary pagesDict = new();
        pagesDict.Set(PdfName.Type, PdfName.Pages);
        pagesDict.Set(PdfName.Kids, new PdfArray([new PdfReference(pageId)]));
        pagesDict.Set(PdfName.Count, 1);

        PdfDictionary catalogDict = new();
        catalogDict.Set(PdfName.Type, PdfName.Catalog);
        catalogDict.Set(PdfName.Pages, new PdfReference(pagesId));

        List<PdfIndirectObject> objects = [
            new PdfIndirectObject(catalogId, catalogDict),
            new PdfIndirectObject(pagesId, pagesDict),
            new PdfIndirectObject(pageId, pageDict),
        ];

        if (includeSignature)
        {
            PdfObjectId acroFormId = new(4, 0);
            PdfObjectId sigFieldId = new(5, 0);
            PdfObjectId sigDictId = new(6, 0);

            PdfDictionary sigDict = new();
            sigDict.Set(PdfName.Type, PdfName.Intern("Sig"));
            sigDict.Set(PdfName.Intern("ByteRange"), new PdfArray([
                new PdfInteger(0), new PdfInteger(0), new PdfInteger(0), new PdfInteger(0),
            ]));
            sigDict.Set(PdfName.Intern("Contents"), new PdfString(new byte[8], preferHexForm: true));

            PdfDictionary sigField = new();
            sigField.Set(PdfName.Intern("FT"), PdfName.Intern("Sig"));
            sigField.Set(PdfName.Intern("T"), new PdfString("Signature1"));
            sigField.Set(PdfName.Intern("V"), new PdfReference(sigDictId));

            PdfDictionary acroForm = new();
            acroForm.Set(PdfName.Intern("Fields"), new PdfArray([new PdfReference(sigFieldId)]));
            acroForm.Set(PdfName.Intern("SigFlags"), 3);

            catalogDict.Set(PdfName.Intern("AcroForm"), new PdfReference(acroFormId));

            objects.Add(new PdfIndirectObject(acroFormId, acroForm));
            objects.Add(new PdfIndirectObject(sigFieldId, sigField));
            objects.Add(new PdfIndirectObject(sigDictId, sigDict));
        }

        PdfDictionary trailer = new();
        trailer.Set(PdfName.Root, new PdfReference(catalogId));

        using MemoryStream ms = new MemoryStream();
        PdfWriter.Write(ms, objects, trailer);
        return ms.ToArray();
    }
}
