// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §7.6 — Encryption
// PHASE: 3.37.0 (D-421, Tier 1 / §A) — PdfDocument.Save(keepEncryption: true)
//        keeps the source encryption instead of writing the copy in the clear.
//        The default (keepEncryption: false) is unchanged — a cleartext save.

using System;
using System.Collections.Generic;
using System.IO;
using Chuvadi.Pdf.IO;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Documents.Tests;

public sealed class KeepEncryption337Tests
{
    private const string Password = "user-password";

    [Fact]
    public void Save_WithKeepEncryption_KeepsTheSourceEncryption()
    {
        byte[] encrypted = EncryptedPdf();

        using MemoryStream output = new MemoryStream();
        using (PdfDocument doc = PdfDocument.Open(new MemoryStream(encrypted), Password, leaveOpen: true))
        {
            doc.Encryption.Should().NotBeNull("the source is encrypted");
            doc.Save(output, keepEncryption: true);
        }

        // The saved copy still needs the password ...
        using (PdfDocument kept = PdfDocument.Open(new MemoryStream(output.ToArray()), Password, leaveOpen: true))
        {
            kept.Encryption.Should().NotBeNull("the save kept the encryption");
        }

        // ... and cannot be opened without it.
        Action openWithout = () => PdfDocument.Open(new MemoryStream(output.ToArray()), leaveOpen: false).Dispose();
        openWithout.Should().Throw<Exception>("the kept copy is still encrypted");
    }

    [Fact]
    public void Save_WithoutKeepEncryption_WritesCleartext()
    {
        byte[] encrypted = EncryptedPdf();

        using MemoryStream output = new MemoryStream();
        using (PdfDocument doc = PdfDocument.Open(new MemoryStream(encrypted), Password, leaveOpen: true))
        {
            doc.Save(output); // default keepEncryption: false
        }

        // The default save decrypts: the copy opens with no password.
        using PdfDocument cleartext = PdfDocument.Open(new MemoryStream(output.ToArray()), leaveOpen: true);
        cleartext.Encryption.Should().BeNull("the default save writes cleartext");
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
