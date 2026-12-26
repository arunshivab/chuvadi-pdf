// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §8.10 — form XObjects
// PHASE: 3.37.0 (D-434, Tier 0 / 0.11, RED-07) + D-516 N-2 (copy-on-write) — a
//        form XObject shared across pages used to be rewritten in place, blanking
//        it under every placement. N-2 restores the original for each un-redacted
//        page that draws the form through its OWN /XObject entry: the redacted
//        page's region is clean, the un-redacted page keeps its content, and the
//        over-redaction is no longer reported for that page. A placement that
//        cannot be isolated (inherited or nested) still falls back to the in-place
//        blank and is reported through SharedFormsRedactedAcrossPages.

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

public sealed class Tier0SharedForm337Tests
{
    private static readonly RectangleF FormTextRect = new RectangleF(90, 690, 220, 30);

    [Fact]
    public void Apply_SharedFormRedactedOnOnePage_PreservesOtherPageAndStaysSafe()
    {
        using MemoryStream source = BuildTwoPagesSharingAForm();
        using PdfDocument doc = PdfDocument.Open(source, leaveOpen: true);
        using MemoryStream output = new MemoryStream();

        // The rect covers the form's text (device 100,700) on page 0 only.
        RedactionOptions opts = new RedactionOptions
        {
            Rectangles = new List<RedactionRect> { new RedactionRect(0, FormTextRect) },
        };
        RedactionReport report = Redactor.ApplyWithReport(output, doc, opts);

        using PdfDocument outDoc = PdfDocument.Open(new MemoryStream(output.ToArray()));

        // Page 0 (redacted): the region is clean.
        RedactionVerifier.Verify(outDoc, new[] { new RedactionRect(0, FormTextRect) }).IsClean.Should().BeTrue(
            "the redacted page's region must carry no surviving text");

        // Page 1 (NOT redacted): copy-on-write keeps the shared form's content,
        // so the secret still appears in the output — on page 1's own copy.
        Encoding.Latin1.GetString(output.ToArray()).Should().Contain("SHARED_SECRET",
            "a form shared with an un-redacted page keeps its content there (D-516 N-2)");

        // Both pages reference the form through their own /XObject entry, so page
        // 1 is cleanly isolated and the over-redaction is NOT reported.
        report.SharedFormsRedactedAcrossPages.Should().BeEmpty(
            "page 1's placement was isolated by copy-on-write, so nothing was over-redacted there");
    }

    [Fact]
    public void Apply_FormOnOnePage_IsNotReported()
    {
        using MemoryStream source = BuildTwoPagesSharingAForm(secondPageUsesForm: false);
        using PdfDocument doc = PdfDocument.Open(source, leaveOpen: true);
        using MemoryStream output = new MemoryStream();

        RedactionOptions opts = new RedactionOptions
        {
            Rectangles = new List<RedactionRect>
            {
                new RedactionRect(0, new RectangleF(90, 690, 220, 30)),
            },
        };
        RedactionReport report = Redactor.ApplyWithReport(output, doc, opts);

        Encoding.Latin1.GetString(output.ToArray()).Should().NotContain("SHARED_SECRET");
        report.SharedFormsRedactedAcrossPages.Should().BeEmpty("the form is drawn on only one page");
    }

    // Two pages. Page 0 always invokes form object 7; page 1 invokes it too
    // unless secondPageUsesForm is false (then it draws nothing and the form is
    // single-page).
    private static MemoryStream BuildTwoPagesSharingAForm(bool secondPageUsesForm = true)
    {
        PdfObjectId catalogId = new(1, 0);
        PdfObjectId pagesId = new(2, 0);
        PdfObjectId page0Id = new(3, 0);
        PdfObjectId page1Id = new(4, 0);
        PdfObjectId contents0Id = new(5, 0);
        PdfObjectId contents1Id = new(6, 0);
        PdfObjectId formId = new(7, 0);

        PdfArray box = new PdfArray(new PdfPrimitive[]
        {
            new PdfInteger(0), new PdfInteger(0), new PdfInteger(612), new PdfInteger(792),
        });

        PdfStream Contents(PdfObjectId _, string content)
        {
            byte[] bytes = Encoding.Latin1.GetBytes(content);
            PdfDictionary dict = new();
            dict.Set(PdfName.Intern("Length"), bytes.Length);
            return new PdfStream(dict, bytes);
        }

        PdfStream contents0 = Contents(contents0Id, "q /Fm0 Do Q");
        PdfStream contents1 = Contents(contents1Id, secondPageUsesForm ? "q /Fm0 Do Q" : "q Q");

        byte[] formBytes = Encoding.Latin1.GetBytes("BT /F1 12 Tf 100 700 Td (SHARED_SECRET) Tj ET");
        PdfDictionary formResources = new();
        formResources.Set(PdfName.Intern("Font"), new PdfDictionary());
        PdfDictionary formDict = new();
        formDict.Set(PdfName.Type, PdfName.Intern("XObject"));
        formDict.Set(PdfName.Intern("Subtype"), PdfName.Intern("Form"));
        formDict.Set(PdfName.Intern("BBox"), box);
        formDict.Set(PdfName.Intern("Resources"), formResources);
        formDict.Set(PdfName.Intern("Length"), formBytes.Length);
        PdfStream form = new(formDict, formBytes);

        PdfDictionary Resources()
        {
            PdfDictionary xobjects = new();
            xobjects.Set(PdfName.Intern("Fm0"), new PdfReference(formId));
            PdfDictionary resources = new();
            resources.Set(PdfName.Intern("XObject"), xobjects);
            return resources;
        }

        PdfDictionary Page(PdfObjectId contents)
        {
            PdfDictionary page = new();
            page.Set(PdfName.Type, PdfName.Page);
            page.Set(PdfName.Parent, new PdfReference(pagesId));
            page.Set(PdfName.MediaBox, box);
            page.Set(PdfName.Intern("Resources"), Resources());
            page.Set(PdfName.Intern("Contents"), new PdfReference(contents));
            return page;
        }

        PdfDictionary pagesDict = new();
        pagesDict.Set(PdfName.Type, PdfName.Pages);
        pagesDict.Set(PdfName.Kids, new PdfArray(new PdfPrimitive[] { new PdfReference(page0Id), new PdfReference(page1Id) }));
        pagesDict.Set(PdfName.Count, 2);

        PdfDictionary catalogDict = new();
        catalogDict.Set(PdfName.Type, PdfName.Catalog);
        catalogDict.Set(PdfName.Pages, new PdfReference(pagesId));

        List<PdfIndirectObject> objects = new List<PdfIndirectObject>
        {
            new PdfIndirectObject(catalogId, catalogDict),
            new PdfIndirectObject(pagesId, pagesDict),
            new PdfIndirectObject(page0Id, Page(contents0Id)),
            new PdfIndirectObject(page1Id, Page(contents1Id)),
            new PdfIndirectObject(contents0Id, contents0),
            new PdfIndirectObject(contents1Id, contents1),
            new PdfIndirectObject(formId, form),
        };

        PdfDictionary trailer = new();
        trailer.Set(PdfName.Root, new PdfReference(catalogId));

        MemoryStream ms = new MemoryStream();
        PdfWriter.Write(ms, objects, trailer);
        ms.Seek(0, SeekOrigin.Begin);
        return ms;
    }
}
