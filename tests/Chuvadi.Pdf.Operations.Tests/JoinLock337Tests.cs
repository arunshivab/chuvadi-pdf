// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §7.6 — Encryption
// PHASE: 3.37.0 (D-421, Tier 1 / §B) — the join lock rule: a merge/assemble whose
//        sources carry different encryption is refused unless the caller names a
//        source lock to preserve; same-lock and single-source joins are allowed.

using System;
using System.Collections.Generic;
using System.IO;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.IO;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Operations.Tests;

public sealed class JoinLock337Tests
{
    private const string Password = "pw";

    [Fact]
    public void HasSameProtectionAs_SameFile_True_DifferentFile_False()
    {
        byte[] bytes = EncryptedPdf(Password);
        using PdfDocument a = PdfDocument.Open(new MemoryStream(bytes), Password, leaveOpen: true);
        using PdfDocument b = PdfDocument.Open(new MemoryStream(bytes), Password, leaveOpen: true);
        using PdfDocument other = PdfDocument.Open(new MemoryStream(EncryptedPdf("other")), "other", leaveOpen: true);

        a.CaptureEncryptionLock()!.HasSameProtectionAs(b.CaptureEncryptionLock()!)
            .Should().BeTrue("both were opened from the same encrypted file");
        a.CaptureEncryptionLock()!.HasSameProtectionAs(other.CaptureEncryptionLock()!)
            .Should().BeFalse("the other document was encrypted separately");
    }

    [Fact]
    public void Merge_DifferentLocks_NoPreserve_Throws()
    {
        using PdfDocument a = PdfDocument.Open(new MemoryStream(EncryptedPdf(Password)), Password, leaveOpen: true);
        using PdfDocument b = PdfDocument.Open(new MemoryStream(EncryptedPdf("other")), "other", leaveOpen: true);

        using MemoryStream output = new MemoryStream();
        Action act = () => PageOperations.Merge(output, new List<PdfDocument> { a, b }, new MergeOptions());

        act.Should().Throw<EncryptionLockMismatchException>(
            "the two inputs carry different source encryption");
    }

    [Fact]
    public void Merge_DifferentLocks_WithNamedOverride_KeepsThatProtection()
    {
        using PdfDocument a = PdfDocument.Open(new MemoryStream(EncryptedPdf(Password)), Password, leaveOpen: true);
        using PdfDocument b = PdfDocument.Open(new MemoryStream(EncryptedPdf("other")), "other", leaveOpen: true);

        using MemoryStream output = new MemoryStream();
        PageOperations.Merge(output, new List<PdfDocument> { a, b }, new MergeOptions
        {
            PreserveEncryption = a.CaptureEncryptionLock(),
        });

        AssertNeedsPassword(output.ToArray(), Password);
    }

    [Fact]
    public void Merge_SameLock_NoPreserve_WritesCleartext()
    {
        byte[] bytes = EncryptedPdf(Password);
        using PdfDocument a = PdfDocument.Open(new MemoryStream(bytes), Password, leaveOpen: true);
        using PdfDocument b = PdfDocument.Open(new MemoryStream(bytes), Password, leaveOpen: true);

        using MemoryStream output = new MemoryStream();
        PageOperations.Merge(output, new List<PdfDocument> { a, b }, new MergeOptions());

        using PdfDocument merged = PdfDocument.Open(new MemoryStream(output.ToArray()), leaveOpen: true);
        merged.Encryption.Should().BeNull("same-lock joins keep the historical cleartext default");
    }

    [Fact]
    public void Merge_BothEncryptionAndPreserve_Throws()
    {
        using PdfDocument a = PdfDocument.Open(new MemoryStream(EncryptedPdf(Password)), Password, leaveOpen: true);

        using MemoryStream output = new MemoryStream();
        Action act = () => PageOperations.Merge(output, new List<PdfDocument> { a }, new MergeOptions
        {
            Encryption = EncryptionOptions.Aes256("new"),
            PreserveEncryption = a.CaptureEncryptionLock(),
        });

        act.Should().Throw<OperationsException>("a join cannot both apply new encryption and preserve a lock");
    }

    [Fact]
    public void ExtractPages_WithCapturedLock_KeepsEncryption()
    {
        using PdfDocument doc = PdfDocument.Open(new MemoryStream(EncryptedPdf(Password)), Password, leaveOpen: true);

        using MemoryStream kept = new MemoryStream();
        PageOperations.ExtractPages(kept, doc, 0, 1, doc.CaptureEncryptionLock());
        AssertNeedsPassword(kept.ToArray(), Password);

        using MemoryStream clear = new MemoryStream();
        PageOperations.ExtractPages(clear, doc, 0, 1);
        using PdfDocument clearDoc = PdfDocument.Open(new MemoryStream(clear.ToArray()), leaveOpen: true);
        clearDoc.Encryption.Should().BeNull("without a lock the output is unencrypted, as before");
    }

    private static void AssertNeedsPassword(byte[] output, string password)
    {
        using (PdfDocument ok = PdfDocument.Open(new MemoryStream(output), password, leaveOpen: true))
        {
            ok.Encryption.Should().NotBeNull("the preserved lock kept the encryption");
        }

        Action openWithout = () => PdfDocument.Open(new MemoryStream(output), leaveOpen: false).Dispose();
        openWithout.Should().Throw<Exception>("the output is still encrypted");
    }

    private static byte[] EncryptedPdf(string password)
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
        PdfWriter.Write(ms, objects, trailer, EncryptionOptions.Aes256(password));
        return ms.ToArray();
    }
}
