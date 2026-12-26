// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// D-528: a document that carries a digital signature — a signed /ByteRange or a
// catalog /Perms — is refused by redaction, linearization and a full re-save,
// because each renumbers the file and invalidates the signature. The caller
// opts in explicitly; when they do, the voided signature is reported
// (RedactionReport.SignaturesInvalidated, OnWarning, PdfWarningKind.
// SignaturesInvalidated). Signature DETECTION by /Perms, and the redaction and
// linearization guards, are new in d528; the Save guard existed (D-421) for
// /ByteRange and now also covers /Perms.
//
// On d527: redaction and linearization had no signature guard, and Save did not
// detect /Perms — so each "throws" assertion below fails there.

using System.Collections.Generic;
using System.IO;
using System.Text;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Graphics;
using Chuvadi.Pdf.IO;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Redaction.Tests;

public sealed class D528SignaturePolicyTests
{
    private static readonly RectangleF Box = new RectangleF(30, 690, 120, 30);

    [Fact]
    public void Redact_SignedByteRange_WithoutOptIn_FailsClosed()
    {
        using PdfDocument doc = PdfDocument.Open(new MemoryStream(BuildSignedByteRange()));
        using MemoryStream ms = new MemoryStream();
        System.Action act = () => Redactor.Apply(ms, doc, new RedactionOptions { Rectangles = { new RedactionRect(0, Box) } });
        act.Should().Throw<SignedDocumentModificationException>();
    }

    [Fact]
    public void Redact_SignedByteRange_WithOptIn_RedactsAndReports()
    {
        using PdfDocument doc = PdfDocument.Open(new MemoryStream(BuildSignedByteRange()));
        using MemoryStream ms = new MemoryStream();
        RedactionReport report = Redactor.ApplyWithReport(ms, doc, new RedactionOptions
        {
            Rectangles = { new RedactionRect(0, Box) },
            AllowSignatureInvalidation = true,
        });
        report.SignaturesInvalidated.Should().BeTrue("the caller opted in to redacting a signed document");
    }

    [Fact]
    public void Redact_PermsOnly_WithoutOptIn_FailsClosed()
    {
        using PdfDocument doc = PdfDocument.Open(new MemoryStream(BuildPermsOnly()));
        using MemoryStream ms = new MemoryStream();
        System.Action act = () => Redactor.Apply(ms, doc, new RedactionOptions { Rectangles = { new RedactionRect(0, Box) } });
        act.Should().Throw<SignedDocumentModificationException>("a catalog /Perms is a signature too (D-528)");
    }

    [Fact]
    public void Save_PermsOnly_WithoutOptIn_FailsClosed()
    {
        using PdfDocument doc = PdfDocument.Open(new MemoryStream(BuildPermsOnly()));
        using MemoryStream ms = new MemoryStream();
        System.Action act = () => doc.Save(ms);
        act.Should().Throw<SignedDocumentModificationException>("Save must detect /Perms, not only /ByteRange (D-528)");
    }

    [Fact]
    public void Linearize_Signed_WithoutOptIn_FailsClosed()
    {
        (List<PdfIndirectObject> objects, PdfDictionary trailer) = BuildSignedObjects();
        using MemoryStream ms = new MemoryStream();
        System.Action act = () => PdfWriter.WriteLinearized(ms, objects, trailer);
        act.Should().Throw<LinearizedWriteNotSupportedException>()
            .Which.Message.Should().Contain("signature");
    }

    [Fact]
    public void Linearize_Signed_WithOptIn_PassesTheSignatureGuard()
    {
        (List<PdfIndirectObject> objects, PdfDictionary trailer) = BuildSignedObjects();
        using MemoryStream ms = new MemoryStream();
        try
        {
            PdfWriter.WriteLinearized(ms, objects, trailer, preserveEncryption: null, allowSignatureInvalidation: true);
        }
        catch (LinearizedWriteNotSupportedException ex)
        {
            // Opting in must get past the signature guard; a layout-related
            // refusal of this minimal fixture is acceptable, a signature one is not.
            ex.Message.Should().NotContain("signature");
        }
    }

    private static byte[] BuildSignedByteRange()
    {
        (List<PdfIndirectObject> objects, PdfDictionary trailer) = BuildSignedObjects();
        using MemoryStream output = new MemoryStream();
        PdfWriter.Write(output, objects, trailer);
        return output.ToArray();
    }

    // Catalog → AcroForm → one /Sig field whose value has a /ByteRange, plus a
    // one-page body with redactable text.
    private static (List<PdfIndirectObject>, PdfDictionary) BuildSignedObjects()
    {
        PdfObjectId catalogId = new PdfObjectId(1, 0);
        PdfObjectId pagesId = new PdfObjectId(2, 0);
        PdfObjectId pageId = new PdfObjectId(3, 0);
        PdfObjectId contentId = new PdfObjectId(4, 0);
        PdfObjectId fieldId = new PdfObjectId(5, 0);
        PdfObjectId sigId = new PdfObjectId(6, 0);

        PdfDictionary sig = new PdfDictionary();
        sig.Set(PdfName.Type, PdfName.Intern("Sig"));
        sig.Set(PdfName.Intern("ByteRange"), new PdfArray(new PdfPrimitive[]
        {
            new PdfInteger(0), new PdfInteger(100), new PdfInteger(200), new PdfInteger(50),
        }));

        PdfDictionary field = new PdfDictionary();
        field.Set(PdfName.Intern("FT"), PdfName.Intern("Sig"));
        field.Set(PdfName.Intern("T"), new PdfString("Signature1"));
        field.Set(PdfName.Intern("V"), new PdfReference(sigId));

        PdfDictionary acroForm = new PdfDictionary();
        acroForm.Set(PdfName.Intern("Fields"), new PdfArray(new PdfPrimitive[] { new PdfReference(fieldId) }));

        PdfDictionary catalog = new PdfDictionary();
        catalog.Set(PdfName.Type, PdfName.Catalog);
        catalog.Set(PdfName.Pages, new PdfReference(pagesId));
        catalog.Set(PdfName.Intern("AcroForm"), acroForm);

        List<PdfIndirectObject> objects = new List<PdfIndirectObject>
        {
            new PdfIndirectObject(catalogId, catalog),
            new PdfIndirectObject(sigId, sig),
            new PdfIndirectObject(fieldId, field),
        };
        AddPageTree(objects, pagesId, pageId, contentId);
        return (objects, Trailer(catalogId));
    }

    // Catalog → /Perms (a non-empty permissions dictionary), plus a one-page body.
    private static byte[] BuildPermsOnly()
    {
        PdfObjectId catalogId = new PdfObjectId(1, 0);
        PdfObjectId pagesId = new PdfObjectId(2, 0);
        PdfObjectId pageId = new PdfObjectId(3, 0);
        PdfObjectId contentId = new PdfObjectId(4, 0);
        PdfObjectId permSigId = new PdfObjectId(5, 0);

        PdfDictionary permSig = new PdfDictionary();
        permSig.Set(PdfName.Type, PdfName.Intern("Sig"));

        PdfDictionary perms = new PdfDictionary();
        perms.Set(PdfName.Intern("DocMDP"), new PdfReference(permSigId));

        PdfDictionary catalog = new PdfDictionary();
        catalog.Set(PdfName.Type, PdfName.Catalog);
        catalog.Set(PdfName.Pages, new PdfReference(pagesId));
        catalog.Set(PdfName.Intern("Perms"), perms);

        List<PdfIndirectObject> objects = new List<PdfIndirectObject>
        {
            new PdfIndirectObject(catalogId, catalog),
            new PdfIndirectObject(permSigId, permSig),
        };
        AddPageTree(objects, pagesId, pageId, contentId);

        using MemoryStream output = new MemoryStream();
        PdfWriter.Write(output, objects, Trailer(catalogId));
        return output.ToArray();
    }

    private static void AddPageTree(
        List<PdfIndirectObject> objects, PdfObjectId pagesId, PdfObjectId pageId, PdfObjectId contentId)
    {
        PdfDictionary font = new PdfDictionary();
        font.Set(PdfName.Type, PdfName.Intern("Font"));
        font.Set(PdfName.Subtype, PdfName.Intern("Type1"));
        font.Set(PdfName.Intern("BaseFont"), PdfName.Intern("Helvetica"));
        PdfDictionary fonts = new PdfDictionary();
        fonts.Set(PdfName.Intern("F1"), font);
        PdfDictionary resources = new PdfDictionary();
        resources.Set(PdfName.Intern("Font"), fonts);

        byte[] content = Encoding.ASCII.GetBytes("BT /F1 12 Tf 40 700 Td (hello) Tj ET");
        PdfDictionary contentDict = new PdfDictionary();
        contentDict.Set(PdfName.Length, content.Length);

        PdfDictionary page = new PdfDictionary();
        page.Set(PdfName.Type, PdfName.Page);
        page.Set(PdfName.Parent, new PdfReference(pagesId));
        page.Set(PdfName.MediaBox, new PdfArray(new PdfPrimitive[]
        {
            new PdfInteger(0), new PdfInteger(0), new PdfInteger(612), new PdfInteger(792),
        }));
        page.Set(PdfName.Contents, new PdfReference(contentId));
        page.Set(PdfName.Resources, resources);

        PdfDictionary pages = new PdfDictionary();
        pages.Set(PdfName.Type, PdfName.Pages);
        pages.Set(PdfName.Kids, new PdfArray(new PdfPrimitive[] { new PdfReference(pageId) }));
        pages.Set(PdfName.Count, 1);

        objects.Add(new PdfIndirectObject(pagesId, pages));
        objects.Add(new PdfIndirectObject(pageId, page));
        objects.Add(new PdfIndirectObject(contentId, new PdfStream(contentDict, content)));
    }

    private static PdfDictionary Trailer(PdfObjectId catalogId)
    {
        PdfDictionary trailer = new PdfDictionary();
        trailer.Set(PdfName.Root, new PdfReference(catalogId));
        return trailer;
    }
}
