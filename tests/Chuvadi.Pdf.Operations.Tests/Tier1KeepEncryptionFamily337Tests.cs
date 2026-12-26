// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §7.6 — Encryption
// PHASE: 3.37.0 (D-421, Tier 1 / §A) — the stamp / header-footer / document-info
//        writers keep the source encryption when a captured lock is passed.
//        Covers the three internal writers in this family: StampWriter
//        (TextStamper, HeaderFooter overlay), PageContentEditor (HeaderFooter
//        reserve-and-scale) and DocumentRewriter (DocumentInfo).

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

public sealed class Tier1KeepEncryptionFamily337Tests
{
    private const string Password = "user-password";

    [Fact]
    public void TextStamper_WithCapturedLock_KeepsEncryption()
    {
        using PdfDocument doc = PdfDocument.Open(new MemoryStream(EncryptedPdf()), Password, leaveOpen: true);

        using MemoryStream kept = new MemoryStream();
        TextStamper.Apply(
            kept, doc, null, "Page {number}", StampAnchor.TopCenter, 36, 36, 9, ColorF.Black,
            preserveEncryption: doc.CaptureEncryptionLock());
        AssertEncrypted(kept.ToArray());

        using MemoryStream clear = new MemoryStream();
        TextStamper.Apply(
            clear, doc, null, "Page {number}", StampAnchor.TopCenter, 36, 36, 9, ColorF.Black);
        AssertCleartext(clear.ToArray());
    }

    [Fact]
    public void HeaderFooter_Overlay_WithCapturedLock_KeepsEncryption()
    {
        using PdfDocument doc = PdfDocument.Open(new MemoryStream(EncryptedPdf()), Password, leaveOpen: true);

        using MemoryStream kept = new MemoryStream();
        HeaderFooter.Apply(kept, doc, new HeaderFooterOptions
        {
            Footer = new BandText(center: "F {page}"),
            Fit = PageContentFit.Overlay,
            PreserveEncryption = doc.CaptureEncryptionLock(),
        });
        AssertEncrypted(kept.ToArray());

        using MemoryStream clear = new MemoryStream();
        HeaderFooter.Apply(clear, doc, new HeaderFooterOptions
        {
            Footer = new BandText(center: "F {page}"),
            Fit = PageContentFit.Overlay,
        });
        AssertCleartext(clear.ToArray());
    }

    [Fact]
    public void HeaderFooter_ReserveAndScale_WithCapturedLock_KeepsEncryption()
    {
        using PdfDocument doc = PdfDocument.Open(new MemoryStream(EncryptedPdf()), Password, leaveOpen: true);

        using MemoryStream kept = new MemoryStream();
        HeaderFooter.Apply(kept, doc, new HeaderFooterOptions
        {
            Header = new BandText(center: "H"),
            Fit = PageContentFit.ReserveAndScale,
            PreserveEncryption = doc.CaptureEncryptionLock(),
        });
        AssertEncrypted(kept.ToArray());
    }

    [Fact]
    public void DocumentInfo_WithCapturedLock_KeepsEncryption()
    {
        using PdfDocument doc = PdfDocument.Open(new MemoryStream(EncryptedPdf()), Password, leaveOpen: true);

        using MemoryStream kept = new MemoryStream();
        DocumentInfo.Apply(kept, doc, title: "Kept", preserveEncryption: doc.CaptureEncryptionLock());
        AssertEncrypted(kept.ToArray());

        using MemoryStream clear = new MemoryStream();
        DocumentInfo.Apply(clear, doc, title: "Clear");
        AssertCleartext(clear.ToArray());
    }

    private static void AssertEncrypted(byte[] output)
    {
        using (PdfDocument kept = PdfDocument.Open(new MemoryStream(output), Password, leaveOpen: true))
        {
            kept.Encryption.Should().NotBeNull("the captured lock kept the encryption");
        }

        Action openWithout = () => PdfDocument.Open(new MemoryStream(output), leaveOpen: false).Dispose();
        openWithout.Should().Throw<Exception>("the copy is still encrypted");
    }

    private static void AssertCleartext(byte[] output)
    {
        using PdfDocument clear = PdfDocument.Open(new MemoryStream(output), leaveOpen: true);
        clear.Encryption.Should().BeNull("without a lock the output is unencrypted, as before");
    }

    private static byte[] EncryptedPdf()
    {
        PdfObjectId catalogId = new(1, 0);
        PdfObjectId pagesId = new(2, 0);
        PdfObjectId pageId = new(3, 0);
        PdfObjectId contentId = new(4, 0);

        byte[] content = Encoding.ASCII.GetBytes("BT (hello) Tj ET");
        PdfDictionary contentDict = new();
        contentDict.Set(PdfName.Length, content.Length);

        PdfDictionary pageDict = new();
        pageDict.Set(PdfName.Type, PdfName.Page);
        pageDict.Set(PdfName.Parent, new PdfReference(pagesId));
        pageDict.Set(PdfName.Contents, new PdfReference(contentId));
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
            new PdfIndirectObject(contentId, new PdfStream(contentDict, content)),
        ];

        PdfDictionary trailer = new();
        trailer.Set(PdfName.Root, new PdfReference(catalogId));

        using MemoryStream ms = new MemoryStream();
        PdfWriter.Write(ms, objects, trailer, EncryptionOptions.Aes256(Password));
        return ms.ToArray();
    }
}
