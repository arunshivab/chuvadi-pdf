// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §7.6 — Encryption
// PHASE: 3.37.0 (D-421, Tier 1 / §A) — the page-operation writers keep the
//        source encryption when a captured lock is passed. Covers the two
//        writers in this assembly whose write goes through an internal worker
//        (AnnotationFlattener, PageCropper); the others share the same
//        PdfWriter.Write preserveEncryption mechanism.

using System;
using System.Collections.Generic;
using System.IO;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Graphics;
using Chuvadi.Pdf.IO;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Operations.Tests;

public sealed class Tier1KeepEncryption337Tests
{
    private const string Password = "user-password";

    [Fact]
    public void AnnotationFlattener_WithCapturedLock_KeepsEncryption()
    {
        using PdfDocument doc = PdfDocument.Open(new MemoryStream(EncryptedPdf()), Password, leaveOpen: true);

        using MemoryStream kept = new MemoryStream();
        AnnotationFlattener.Flatten(kept, doc, AnnotationFlattenOptions.Default, doc.CaptureEncryptionLock());
        AssertEncrypted(kept.ToArray());

        using MemoryStream clear = new MemoryStream();
        AnnotationFlattener.Flatten(clear, doc, AnnotationFlattenOptions.Default);
        AssertCleartext(clear.ToArray());
    }

    [Fact]
    public void PageCropper_WithCapturedLock_KeepsEncryption()
    {
        using PdfDocument doc = PdfDocument.Open(new MemoryStream(EncryptedPdf()), Password, leaveOpen: true);
        List<PageCrop> crops = new List<PageCrop> { new PageCrop(0, new RectangleF(0, 0, 300, 300)) };

        using MemoryStream kept = new MemoryStream();
        PageCropper.Crop(kept, doc, crops, doc.CaptureEncryptionLock());
        AssertEncrypted(kept.ToArray());

        using MemoryStream clear = new MemoryStream();
        PageCropper.Crop(clear, doc, crops);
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

        PdfDictionary trailer = new();
        trailer.Set(PdfName.Root, new PdfReference(catalogId));

        using MemoryStream ms = new MemoryStream();
        PdfWriter.Write(ms, objects, trailer, EncryptionOptions.Aes256(Password));
        return ms.ToArray();
    }
}
