// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// D-632: closes the test gaps the Checker flagged in d531.
//   F-1: every PageStamper overload is covered — the single-page Place and
//        PlaceOnAll forwarded the opt-in nowhere, so a signed target could not be
//        stamped even with allowSignatureInvalidation: true. Each overload now
//        refuses a signed TARGET by default and writes + warns on opt-in.
//   F-2: PdfRepairer on a signed file refuses by default (no output, a report
//        flag) and rewrites only on opt-in.
//   N-1: a signed stamp SOURCE (read only) is allowed and warns, rather than
//        refusing.

using System;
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

namespace Chuvadi.Pdf.Operations.Tests;

public sealed class D532StamperOptInTests
{
    private static readonly int[] PageZero = { 0 };

    // ── F-1: every stamp overload refuses a signed target, opt-in writes+warns ──

    [Fact]
    public void Place_SinglePage_Signed_RefusesByDefault_OptInWritesAndWarns()
    {
        RunStamper(
            (target, source, output) => PageStamper.Place(output, target, 0, source, 0, Transform.Identity),
            (target, source, output) => PageStamper.Place(output, target, 0, source, 0, Transform.Identity, allowSignatureInvalidation: true));
    }

    [Fact]
    public void PlaceOnAll_Signed_RefusesByDefault_OptInWritesAndWarns()
    {
        RunStamper(
            (target, source, output) => PageStamper.PlaceOnAll(output, target, source, 0, Transform.Identity),
            (target, source, output) => PageStamper.PlaceOnAll(output, target, source, 0, Transform.Identity, allowSignatureInvalidation: true));
    }

    [Fact]
    public void Place_PageList_Signed_RefusesByDefault_OptInWritesAndWarns()
    {
        RunStamper(
            (target, source, output) => PageStamper.Place(output, target, PageZero, source, 0, Transform.Identity),
            (target, source, output) => PageStamper.Place(output, target, PageZero, source, 0, Transform.Identity, allowSignatureInvalidation: true));
    }

    [Fact]
    public void PlaceMany_Signed_RefusesByDefault_OptInWritesAndWarns()
    {
        RunStamper(
            (target, source, output) => PageStamper.PlaceMany(output, target, OneStamp(source)),
            (target, source, output) => PageStamper.PlaceMany(output, target, OneStamp(source), allowSignatureInvalidation: true));
    }

    [Fact]
    public void ReplaceStamp_Signed_RefusesByDefault_OptInWritesAndWarns()
    {
        RunStamper(
            (target, source, output) => PageStamper.ReplaceStamp(output, target, 0, "CvStamp0", source, 0, Transform.Identity),
            (target, source, output) => PageStamper.ReplaceStamp(output, target, 0, "CvStamp0", source, 0, Transform.Identity, allowSignatureInvalidation: true));
    }

    [Fact]
    public void RemoveStamp_Signed_RefusesByDefault_OptInWritesAndWarns()
    {
        RunStamper(
            (target, source, output) => PageStamper.RemoveStamp(output, target, 0, "CvStamp0"),
            (target, source, output) => PageStamper.RemoveStamp(output, target, 0, "CvStamp0", allowSignatureInvalidation: true));
    }

    // ── N-1: a signed stamp SOURCE is allowed by default, with a warning ────────

    [Fact]
    public void Stamp_SignedSource_PlainTarget_AllowedByDefault_WarnsSourceNotCarried()
    {
        List<PdfWarning> warnings = new List<PdfWarning>();
        using PdfDocument target = Open(BuildPlainPdf(), warnings.Add);
        using PdfDocument source = Open(BuildSignedPdf(), null);
        using MemoryStream output = new MemoryStream();

        // No opt-in: the target is unsigned, so the write proceeds; the signed
        // source only warns that its signature is not carried into the output.
        PageStamper.Place(output, target, 0, source, 0, Transform.Identity);

        output.Length.Should().BeGreaterThan(0, "a signed source does not refuse the write");
        warnings.Should().Contain(w => w.Kind == PdfWarningKind.StampSourceSignatureNotCarried);
        warnings.Should().NotContain(w => w.Kind == PdfWarningKind.SignaturesInvalidated, "the target is unsigned");
    }

    // ── F-2: repair of a signed file refuses by default, opt-in rewrites ────────

    [Fact]
    public void Repair_SignedInput_RefusesByDefault_OptInRewrites()
    {
        byte[] signed = BuildSignedPdf();

        using (MemoryStream output = new MemoryStream())
        {
            RepairReport report = PdfRepairer.Repair(new MemoryStream(signed), output);
            report.SignatureRefused.Should().BeTrue("repair refuses a signed file by default");
            output.Length.Should().Be(0, "nothing is written when the signature would be invalidated");
            report.Warnings.Should().Contain(w => w.Contains("signature", StringComparison.OrdinalIgnoreCase));
        }

        using (MemoryStream output = new MemoryStream())
        {
            RepairReport report = PdfRepairer.Repair(new MemoryStream(signed), output, allowSignatureInvalidation: true);
            report.SignatureRefused.Should().BeFalse("the opt-in allows the rewrite");
            output.Length.Should().BeGreaterThan(0);
            report.Warnings.Should().Contain(w => w.Contains("invalidated", StringComparison.OrdinalIgnoreCase));
        }
    }

    // ── harness ─────────────────────────────────────────────────────────────

    private static void RunStamper(
        Action<PdfDocument, PdfDocument, Stream> refuse,
        Action<PdfDocument, PdfDocument, Stream> optIn)
    {
        using (PdfDocument target = Open(BuildSignedPdf(), null))
        using (PdfDocument source = Open(BuildPlainPdf(), null))
        using (MemoryStream output = new MemoryStream())
        {
            Action act = () => refuse(target, source, output);
            act.Should().Throw<SignedDocumentModificationException>("a signed target is refused by default");
            output.Length.Should().Be(0);
        }

        List<PdfWarning> warnings = new List<PdfWarning>();
        using (PdfDocument target = Open(BuildSignedPdf(), warnings.Add))
        using (PdfDocument source = Open(BuildPlainPdf(), null))
        using (MemoryStream output = new MemoryStream())
        {
            optIn(target, source, output);
            output.Length.Should().BeGreaterThan(0, "the opt-in allows the write");
            warnings.Should().Contain(w => w.Kind == PdfWarningKind.SignaturesInvalidated);
        }
    }

    private static IReadOnlyList<StampRequest> OneStamp(PdfDocument source) =>
        new StampRequest[] { new StampRequest(0, source, 0, Transform.Identity) };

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
