// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §7.6 — Encryption
// PHASE: 3.37.0 (D-421, Tier 1 / §A) — AnnotationWriter.Add keeps the source
//        encryption when a captured lock is passed, instead of writing the
//        annotated copy in the clear.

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

namespace Chuvadi.Pdf.Annotations.Tests;

public sealed class AnnotationKeepEncryption337Tests
{
    private const string Password = "user-password";

    private static readonly TextAnnotation Note = new(0, new RectangleF(10, 10, 20, 20), "note");

    [Fact]
    public void Add_WithCapturedLock_KeepsEncryption()
    {
        using PdfDocument doc = PdfDocument.Open(new MemoryStream(EncryptedPdf()), Password, leaveOpen: true);

        using MemoryStream output = new MemoryStream();
        AnnotationWriter.Add(output, doc, new[] { Note }, doc.CaptureEncryptionLock());

        using PdfDocument kept = PdfDocument.Open(new MemoryStream(output.ToArray()), Password, leaveOpen: true);
        kept.Encryption.Should().NotBeNull("the captured lock kept the encryption");
        AnnotationReader.GetAnnotations(kept, 0).Should().ContainSingle();

        Action openWithout = () => PdfDocument.Open(new MemoryStream(output.ToArray()), leaveOpen: false).Dispose();
        openWithout.Should().Throw<Exception>("the annotated copy is still encrypted");
    }

    [Fact]
    public void Add_WithoutLock_WritesCleartext()
    {
        using PdfDocument doc = PdfDocument.Open(new MemoryStream(EncryptedPdf()), Password, leaveOpen: true);

        using MemoryStream output = new MemoryStream();
        AnnotationWriter.Add(output, doc, new[] { Note });

        using PdfDocument clear = PdfDocument.Open(new MemoryStream(output.ToArray()), leaveOpen: true);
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
