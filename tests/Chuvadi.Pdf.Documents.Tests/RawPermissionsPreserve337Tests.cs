// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §7.6.3.2 — User access permissions (/P)
// PHASE: 3.37.0 (D-444) — a keep-encryption copy carries /P verbatim from the
//        source, never round-tripped through the permission enum, so a 'no print'
//        file (incl. the malformed /P = -8: bit 3 clear, bit 12 set) stays
//        'no print' on the copy.

using System.Collections.Generic;
using System.IO;
using Chuvadi.Pdf.IO;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Documents.Tests;

public sealed class RawPermissionsPreserve337Tests
{
    private const string Password = "pw";

    [Theory]
    [InlineData(-8)]      // all except print, with the high-quality-print bit set (the bug case)
    [InlineData(-4)]      // AllPermissionsAllowed
    [InlineData(-3904)]   // the library's default restrictive mask
    [InlineData(-1)]      // every bit set (preservation must be exact regardless)
    [InlineData(-44)]     // print cleared + a mix of other bits
    public void KeepEncryptionCopy_PreservesExactP(int p)
    {
        byte[] source = EncryptedPdf(p);
        using PdfDocument doc = PdfDocument.Open(new MemoryStream(source), Password, leaveOpen: true);
        doc.Encryption!.Permissions.Should().Be(p, "the source is read back with its exact /P");

        using MemoryStream copy = new MemoryStream();
        doc.Save(copy, keepEncryption: true);

        using PdfDocument copied = PdfDocument.Open(new MemoryStream(copy.ToArray()), Password, leaveOpen: true);
        copied.Encryption!.Permissions.Should().Be(p, "the keep-encryption copy carries /P verbatim, not round-tripped");
    }

    [Fact]
    public void KeepEncryptionCopy_NoPrintWithHqBit_StaysNoPrint()
    {
        // /P = -8: print (bit 3) denied, high-quality-print (bit 12) set.
        byte[] source = EncryptedPdf(-8);
        using PdfDocument doc = PdfDocument.Open(new MemoryStream(source), Password, leaveOpen: true);
        doc.Encryption!.AllowPrint.Should().BeFalse("the source denies printing");

        using MemoryStream copy = new MemoryStream();
        doc.Save(copy, keepEncryption: true);

        using PdfDocument copied = PdfDocument.Open(new MemoryStream(copy.ToArray()), Password, leaveOpen: true);
        copied.Encryption!.AllowPrint.Should().BeFalse("the copy must not re-grant printing");
        copied.Encryption.AllowPrintHighQuality.Should().BeTrue("the high-quality-print bit is preserved as-is");
    }

    private static byte[] EncryptedPdf(int permissions)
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

        // AES-256's file key is random (independent of /P), so an exact raw /P —
        // including the malformed -8 — still produces a readable file.
        using MemoryStream ms = new MemoryStream();
        PdfWriter.Write(ms, objects, trailer, EncryptionOptions.Aes256(Password).WithRawPermissions(permissions));
        return ms.ToArray();
    }
}
