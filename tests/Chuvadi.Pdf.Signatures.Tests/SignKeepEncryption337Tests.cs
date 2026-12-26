// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §7.6 (encryption), §12.8 (signatures)
// PHASE: 3.37.0 (D-421, Tier 1 / §A) — signing a document while preserving its
//        source encryption is not yet implemented (the signature /Contents must
//        be left exempt), so an explicit preserve request is refused rather than
//        writing a decrypted signed copy.

using System;
using System.Collections.Generic;
using System.IO;
using Chuvadi.Cryptography.Hashing;
using Chuvadi.Cryptography.Signing;
using Chuvadi.Cryptography.X509;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.IO;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;
using Chuvadi.Pdf.Signatures.Signing;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Signatures.Tests;

public sealed class SignKeepEncryption337Tests
{
    private const string Password = "user-password";

    [Fact]
    public void Sign_WithPreserveEncryption_Throws()
    {
        using PdfDocument doc = PdfDocument.Open(new MemoryStream(EncryptedPdf()), Password, leaveOpen: true);
        PdfSigningOptions options = new PdfSigningOptions { PreserveEncryption = doc.CaptureEncryptionLock() };

        Action act = () => PdfSigner.Sign(doc, new ThrowingSigner(), options);

        act.Should().Throw<PdfEncryptionException>(
            "signing cannot yet preserve a source document's encryption");
    }

    // Satisfies the non-null signer check; the preserve-encryption guard runs
    // before any signer member is touched, so these members are never called.
    private sealed class ThrowingSigner : ISigner
    {
        public X509Certificate Certificate => throw new NotSupportedException();

        public HashAlgorithmName HashAlgorithm => throw new NotSupportedException();

        public AlgorithmIdentifier SignatureAlgorithm => throw new NotSupportedException();

        public byte[] Sign(byte[] dataToSign) => throw new NotSupportedException();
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
