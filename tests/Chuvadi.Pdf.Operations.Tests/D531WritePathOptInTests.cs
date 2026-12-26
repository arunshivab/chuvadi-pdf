// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// D-531: every write path that goes through PdfWriteGuard now accepts an
// allowSignatureInvalidation opt-in — the same shape as PdfDocument.Save and
// redaction. By default a signed document is refused
// (SignedDocumentModificationException); with the opt-in the write proceeds and
// the voided signature is reported through OnWarning. On d530 these paths took
// no opt-in parameter, so the "with opt-in writes and warns" assertions below
// do not compile/fail there.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.IO;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Operations.Tests;

public sealed class D531WritePathOptInTests
{
    // Each case: the path refuses a signed document by default, and with the
    // opt-in writes bytes and reports SignaturesInvalidated through OnWarning.

    [Fact]
    public void Merge_Signed_RefusesByDefault_OptInWritesAndWarns()
    {
        Run(
            refuse: (signed, other, output) => PageOperations.Merge(output, new[] { signed, other }, new MergeOptions()),
            optIn: (signed, other, output, warn) =>
                PageOperations.Merge(output, new[] { signed, other }, new MergeOptions(), allowSignatureInvalidation: true));
    }

    [Fact]
    public void Sanitize_Signed_RefusesByDefault_OptInWritesAndWarns()
    {
        Run1((doc, output) => PdfSanitizer.Sanitize(doc, output),
             (doc, output) => PdfSanitizer.Sanitize(doc, output, options: null, allowSignatureInvalidation: true));
    }

    [Fact]
    public void RotatePages_Signed_RefusesByDefault_OptInWritesAndWarns()
    {
        Run1((doc, output) => PageOperations.RotatePages(output, doc, 90),
             (doc, output) => PageOperations.RotatePages(output, doc, 90, allowSignatureInvalidation: true));
    }

    [Fact]
    public void Crop_Signed_RefusesByDefault_OptInWritesAndWarns()
    {
        PageCrop[] crops = [new PageCrop(0, new Chuvadi.Pdf.Graphics.RectangleF(0, 0, 200, 200))];
        Run1((doc, output) => PageCropper.Crop(output, doc, crops),
             (doc, output) => PageCropper.Crop(output, doc, crops, allowSignatureInvalidation: true));
    }

    [Fact]
    public void Flatten_Signed_RefusesByDefault_OptInWritesAndWarns()
    {
        Run1((doc, output) => AnnotationFlattener.Flatten(output, doc, AnnotationFlattenOptions.Default),
             (doc, output) => AnnotationFlattener.Flatten(output, doc, AnnotationFlattenOptions.Default, allowSignatureInvalidation: true));
    }

    [Fact]
    public void DocumentInfo_Signed_RefusesByDefault_OptInWritesAndWarns()
    {
        Run1((doc, output) => DocumentInfo.Apply(output, doc, title: "t"),
             (doc, output) => DocumentInfo.Apply(output, doc, title: "t", allowSignatureInvalidation: true));
    }

    [Fact]
    public void FormFiller_Signed_RefusesByDefault_OptInWrites()
    {
        // FormFiller.Fill's full overload carries the opt-in.
        Dictionary<string, IReadOnlyList<string>> values = new Dictionary<string, IReadOnlyList<string>>();
        Run1((doc, output) => Chuvadi.Pdf.Forms.FormFiller.Fill(output, doc, values, new Chuvadi.Pdf.Forms.FormFillOptions()),
             (doc, output) => Chuvadi.Pdf.Forms.FormFiller.Fill(output, doc, values, new Chuvadi.Pdf.Forms.FormFillOptions(), allowSignatureInvalidation: true),
             expectWarn: false); // FormFiller has no OnWarning plumbing of its own; the guard still refuses/permits.
    }

    // ── harness ─────────────────────────────────────────────────────────────

    private static void Run1(Action<PdfDocument, Stream> refuse, Action<PdfDocument, Stream> optIn, bool expectWarn = true)
    {
        using (PdfDocument doc = Open(BuildSignedPdf(), null))
        using (MemoryStream output = new MemoryStream())
        {
            Action act = () => refuse(doc, output);
            act.Should().Throw<SignedDocumentModificationException>("a signed document is refused by default");
            output.Length.Should().Be(0);
        }

        List<PdfWarning> warnings = new List<PdfWarning>();
        using (PdfDocument doc = Open(BuildSignedPdf(), warnings.Add))
        using (MemoryStream output = new MemoryStream())
        {
            optIn(doc, output);
            output.Length.Should().BeGreaterThan(0, "the opt-in allows the write");
            if (expectWarn)
            {
                warnings.Should().Contain(w => w.Kind == PdfWarningKind.SignaturesInvalidated);
            }
        }
    }

    private static void Run(
        Action<PdfDocument, PdfDocument, Stream> refuse,
        Action<PdfDocument, PdfDocument, Stream, Action<PdfWarning>> optIn)
    {
        using (PdfDocument signed = Open(BuildSignedPdf(), null))
        using (PdfDocument other = Open(BuildPlainPdf(), null))
        using (MemoryStream output = new MemoryStream())
        {
            Action act = () => refuse(signed, other, output);
            act.Should().Throw<SignedDocumentModificationException>();
        }

        List<PdfWarning> warnings = new List<PdfWarning>();
        using (PdfDocument signed = Open(BuildSignedPdf(), warnings.Add))
        using (PdfDocument other = Open(BuildPlainPdf(), null))
        using (MemoryStream output = new MemoryStream())
        {
            optIn(signed, other, output, warnings.Add);
            output.Length.Should().BeGreaterThan(0);
            warnings.Should().Contain(w => w.Kind == PdfWarningKind.SignaturesInvalidated);
        }
    }

    private static PdfDocument Open(byte[] bytes, Action<PdfWarning>? onWarning) =>
        onWarning is null
            ? PdfDocument.Open(new MemoryStream(bytes))
            : PdfDocument.Open(new MemoryStream(bytes), new PdfOpenOptions { OnWarning = onWarning });

    private static byte[] BuildSignedPdf() => PdfCompressorGuardTests.BuildSignedPdf();

    private static byte[] BuildPlainPdf()
    {
        PdfObjectId catalogId = new PdfObjectId(1, 0);
        PdfObjectId pagesId = new PdfObjectId(2, 0);
        PdfObjectId pageId = new PdfObjectId(3, 0);
        PdfObjectId contentId = new PdfObjectId(4, 0);

        byte[] content = Encoding.ASCII.GetBytes("BT /F1 12 Tf 40 700 Td (hi) Tj ET");
        PdfDictionary contentDict = new PdfDictionary();
        contentDict.Set(PdfName.Length, content.Length);

        PdfDictionary page = new PdfDictionary();
        page.Set(PdfName.Type, PdfName.Page);
        page.Set(PdfName.Parent, new PdfReference(pagesId));
        page.Set(PdfName.MediaBox, new PdfArray([
            new PdfInteger(0), new PdfInteger(0), new PdfInteger(612), new PdfInteger(792),
        ]));
        page.Set(PdfName.Contents, new PdfReference(contentId));

        PdfDictionary pages = new PdfDictionary();
        pages.Set(PdfName.Type, PdfName.Pages);
        pages.Set(PdfName.Kids, new PdfArray([new PdfReference(pageId)]));
        pages.Set(PdfName.Count, 1);

        PdfDictionary catalog = new PdfDictionary();
        catalog.Set(PdfName.Type, PdfName.Catalog);
        catalog.Set(PdfName.Pages, new PdfReference(pagesId));

        List<PdfIndirectObject> objects = new List<PdfIndirectObject>
        {
            new PdfIndirectObject(catalogId, catalog),
            new PdfIndirectObject(pagesId, pages),
            new PdfIndirectObject(pageId, page),
            new PdfIndirectObject(contentId, new PdfStream(contentDict, content)),
        };
        PdfDictionary trailer = new PdfDictionary();
        trailer.Set(PdfName.Root, new PdfReference(catalogId));
        using MemoryStream ms = new MemoryStream();
        PdfWriter.Write(ms, objects, trailer);
        return ms.ToArray();
    }
}
