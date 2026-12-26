// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §7.6 (encryption), Annex F (linearization)
// PHASE: 3.37.0 (D-421, Tier 1 / §A) — linearized output cannot yet carry
//        encryption, so passing a captured lock is refused rather than writing
//        a decrypted linearized copy.

using System;
using System.Collections.Generic;
using System.IO;
using Chuvadi.Pdf.IO;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Documents.Tests;

public sealed class LinearizedKeepEncryption337Tests
{
    private const string Password = "user-password";

    // The lock-capture path still refuses first (encryption cannot be preserved
    // under linearization). Order matters: the encryption refusal is checked
    // before the D-507 fail-closed, so this assertion is unchanged.
    [Fact]
    public void WriteLinearized_WithCapturedLock_Throws()
    {
        using PdfDocument doc = PdfDocument.Open(new MemoryStream(EncryptedPdf()), Password, leaveOpen: true);

        PdfDictionary trailer = new();
        trailer.Set(PdfName.Root, new PdfReference(new PdfObjectId(1, 0)));
        List<PdfIndirectObject> objects = new() { Catalog() };

        using MemoryStream output = new MemoryStream();
        Action act = () => PdfWriter.WriteLinearized(output, objects, trailer, doc.CaptureEncryptionLock());

        act.Should().Throw<PdfEncryptionException>(
            "linearized output cannot yet preserve source encryption");
        output.Length.Should().Be(0);
    }

    // D-508 item 6: the linearized writer now emits valid output for a real
    // document (see LinearizationTests). It still FAILS CLOSED for input it
    // cannot lay out per Annex F — here a catalog with no reachable /Pages: a
    // document with no pages has no page tree to linearize, so the writer throws
    // and leaves nothing behind rather than emitting a hint stream describing no
    // pages.
    [Fact]
    public void WriteLinearized_NoPages_FailsClosed_AndWritesNothing()
    {
        PdfDictionary trailer = new();
        trailer.Set(PdfName.Root, new PdfReference(new PdfObjectId(1, 0)));
        List<PdfIndirectObject> objects = new() { Catalog() };

        using MemoryStream output = new MemoryStream();
        Action act = () => PdfWriter.WriteLinearized(output, objects, trailer);

        act.Should().Throw<LinearizedWriteNotSupportedException>(
            "a document with no pages cannot be linearized, so the writer must refuse");
        output.Length.Should().Be(0, "no partial, invalid file may be left behind");
    }

    private static PdfIndirectObject Catalog()
    {
        PdfDictionary catalogDict = new();
        catalogDict.Set(PdfName.Type, PdfName.Catalog);
        return new PdfIndirectObject(new PdfObjectId(1, 0), catalogDict);
    }

    private static byte[] EncryptedPdf()
    {
        return BuildPdf(EncryptionOptions.Aes256(Password));
    }

    private static byte[] BuildPdf(EncryptionOptions? encryption)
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
        PdfWriter.Write(ms, objects, trailer, encryption);
        return ms.ToArray();
    }
}
