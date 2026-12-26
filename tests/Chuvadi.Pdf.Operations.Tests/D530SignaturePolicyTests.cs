// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// D-530: the signature fail-closed policy is extended to every write path
// (through PdfWriteGuard), the detector is made thorough and fail-closed (it no
// longer gives up at depth 50 answering "not signed", and it finds a signature
// reachable only from a page's /Annots), the compressor uses that same detector
// instead of the AcroForm /SigFlags bit, and an opted-in linearize reports the
// voided signature through a warning sink.
//
// Each test below fails on d529: there, a generic write path (Sanitize) did not
// refuse a signed document; the detector missed the deep and annotation-only
// shapes; the compressor used /SigFlags; and WriteLinearized had no warning
// channel.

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

public sealed class D530SignaturePolicyTests
{
    private static readonly int[] ByteRange = [0, 100, 200, 50];

    // ── S-1: every write path refuses a signed document ─────────────────────

    [Fact]
    public void Sanitize_SignedDocument_FailsClosed()
    {
        using PdfDocument doc = PdfDocument.Open(new MemoryStream(BuildByteRangeSignedPdf()));
        using MemoryStream output = new MemoryStream();
        System.Action act = () => PdfSanitizer.Sanitize(doc, output);
        act.Should().Throw<SignedDocumentModificationException>(
            "D-530 routes the signature guard through PdfWriteGuard, so Sanitize fails closed too");
        output.Length.Should().Be(0, "a refused write produces no bytes");
    }

    [Fact]
    public void Merge_SignedDocument_FailsClosed()
    {
        using PdfDocument signed = PdfDocument.Open(new MemoryStream(BuildByteRangeSignedPdf()));
        using PdfDocument plain = PdfDocument.Open(new MemoryStream(BuildPlainPdf()));
        using MemoryStream output = new MemoryStream();
        System.Action act = () => PageOperations.Merge(output, signed, plain);
        act.Should().Throw<SignedDocumentModificationException>(
            "merging a signed source renumbers it and invalidates the signature");
    }

    [Fact]
    public void Sanitize_UnsignedDocument_StillWrites()
    {
        using PdfDocument doc = PdfDocument.Open(new MemoryStream(BuildPlainPdf()));
        using MemoryStream output = new MemoryStream();
        PdfSanitizer.Sanitize(doc, output);
        output.Length.Should().BeGreaterThan(0, "an unsigned document is untouched by the guard");
    }

    // ── S-2: the detector is thorough and fail-closed ───────────────────────

    [Fact]
    public void IsSigned_SignatureReachableOnlyFromPageAnnots_IsDetected()
    {
        // A signature widget on the page's /Annots, with no /AcroForm /Fields
        // entry at all. d529 walked only /AcroForm /Fields, so it answered false.
        using PdfDocument doc = PdfDocument.Open(new MemoryStream(BuildAnnotOnlySignedPdf()));
        doc.IsSigned.Should().BeTrue("a /ByteRange signature in a page's /Annots is still a signature");
    }

    [Fact]
    public void IsSigned_FieldTreeDeeperThanFifty_IsDetected()
    {
        // A signature field 60 levels down the /Kids tree. d529 returned false at
        // depth > 50.
        using PdfDocument doc = PdfDocument.Open(new MemoryStream(BuildDeepFieldSignedPdf(60)));
        doc.IsSigned.Should().BeTrue("the walk has no depth cut-off that answers \"not signed\"");
    }

    [Fact]
    public void IsSigned_PlainForm_IsNotSigned()
    {
        // A form with an ordinary (non-signature) field value must not be a false
        // positive.
        using PdfDocument doc = PdfDocument.Open(new MemoryStream(BuildPlainFormPdf()));
        doc.IsSigned.Should().BeFalse("a text field value is not a /ByteRange signature");
    }

    // ── S-3: the compressor uses the shared detector ────────────────────────

    [Fact]
    public void Compress_PermsOnlySignedDocument_SkipsByDefault()
    {
        // /Perms with no AcroForm /SigFlags. d529's compressor checked /SigFlags
        // only, so it compressed this silently.
        using PdfDocument doc = PdfDocument.Open(new MemoryStream(BuildPermsOnlyPdf()));
        using MemoryStream output = new MemoryStream();
        CompressionResult result = PdfCompressor.Compress(doc, output);
        result.SkipReason.Should().Be(CompressionSkipReason.Signed,
            "D-530's compressor uses PdfDocument.IsSigned, which detects /Perms");
        output.Length.Should().Be(0);
    }

    [Fact]
    public void Compress_PermsOnly_WithOptIn_RewritesAndWarns()
    {
        List<PdfWarning> warnings = new List<PdfWarning>();
        using PdfDocument doc = PdfDocument.Open(
            new MemoryStream(BuildPermsOnlyPdf()),
            new PdfOpenOptions { OnWarning = warnings.Add });
        using MemoryStream output = new MemoryStream();
        CompressionResult result = PdfCompressor.Compress(
            doc, output, new CompressionOptions { AllowSignedRewrite = true });
        result.SkipReason.Should().Be(CompressionSkipReason.None);
        warnings.Should().Contain(w => w.Kind == PdfWarningKind.SignaturesInvalidated,
            "an opted-in rewrite of a signed document reports the voided signature");
    }

    // ── S-4: an opted-in linearize reports the voided signature ─────────────

    [Fact]
    public void Linearize_Signed_WithOptIn_RaisesWarning()
    {
        (List<PdfIndirectObject> objects, PdfDictionary trailer) = BuildByteRangeSignedObjects();
        List<PdfWarning> warnings = new List<PdfWarning>();
        using MemoryStream ms = new MemoryStream();
        try
        {
            PdfWriter.WriteLinearized(ms, objects, trailer,
                preserveEncryption: null, allowSignatureInvalidation: true, onWarning: warnings.Add);
        }
        catch (LinearizedWriteNotSupportedException ex)
        {
            ex.Message.Should().NotContain("signature", "the opt-in gets past the signature guard");
        }

        warnings.Should().Contain(w => w.Kind == PdfWarningKind.SignaturesInvalidated,
            "D-530 gives WriteLinearized a warning sink so the opt-in is not silent");
    }

    [Fact]
    public void Linearize_SignatureOnlyInAnnots_FailsClosed()
    {
        // A /ByteRange signature object that no /AcroForm /Fields walk reaches.
        // d529's object-tree walk missed it; d530 scans every object.
        (List<PdfIndirectObject> objects, PdfDictionary trailer) = BuildAnnotOnlySignedObjects();
        using MemoryStream ms = new MemoryStream();
        System.Action act = () => PdfWriter.WriteLinearized(ms, objects, trailer);
        act.Should().Throw<LinearizedWriteNotSupportedException>()
            .Which.Message.Should().Contain("signature");
    }

    // ── fixtures ────────────────────────────────────────────────────────────

    private static byte[] BuildByteRangeSignedPdf() => Write(BuildByteRangeSignedObjects());

    private static (List<PdfIndirectObject>, PdfDictionary) BuildByteRangeSignedObjects()
    {
        PdfObjectId catalogId = new PdfObjectId(1, 0);
        PdfObjectId sigId = new PdfObjectId(5, 0);
        PdfObjectId fieldId = new PdfObjectId(6, 0);

        PdfDictionary sig = SignatureDictionary();
        PdfDictionary field = new PdfDictionary();
        field.Set(PdfName.Intern("FT"), PdfName.Intern("Sig"));
        field.Set(PdfName.Intern("T"), new PdfString("Signature1"));
        field.Set(PdfName.Intern("V"), new PdfReference(sigId));

        PdfDictionary acroForm = new PdfDictionary();
        acroForm.Set(PdfName.Intern("Fields"), new PdfArray([new PdfReference(fieldId)]));

        List<PdfIndirectObject> objects = NewBody(catalogId, out PdfDictionary catalog, out _);
        catalog.Set(PdfName.Intern("AcroForm"), acroForm);
        objects.Add(new PdfIndirectObject(sigId, sig));
        objects.Add(new PdfIndirectObject(fieldId, field));
        return (objects, Trailer(catalogId));
    }

    private static byte[] BuildAnnotOnlySignedPdf() => Write(BuildAnnotOnlySignedObjects());

    private static (List<PdfIndirectObject>, PdfDictionary) BuildAnnotOnlySignedObjects()
    {
        PdfObjectId catalogId = new PdfObjectId(1, 0);
        PdfObjectId sigId = new PdfObjectId(5, 0);
        PdfObjectId widgetId = new PdfObjectId(6, 0);

        PdfDictionary sig = SignatureDictionary();

        // A signature widget annotation referenced only from the page's /Annots.
        PdfDictionary widget = new PdfDictionary();
        widget.Set(PdfName.Subtype, PdfName.Intern("Widget"));
        widget.Set(PdfName.Intern("FT"), PdfName.Intern("Sig"));
        widget.Set(PdfName.Intern("V"), new PdfReference(sigId));

        List<PdfIndirectObject> objects = NewBody(catalogId, out _, out PdfDictionary page);
        page.Set(PdfName.Intern("Annots"), new PdfArray([new PdfReference(widgetId)]));
        objects.Add(new PdfIndirectObject(sigId, sig));
        objects.Add(new PdfIndirectObject(widgetId, widget));
        return (objects, Trailer(catalogId));
    }

    private static byte[] BuildDeepFieldSignedPdf(int depth)
    {
        PdfObjectId catalogId = new PdfObjectId(1, 0);
        List<PdfIndirectObject> objects = NewBody(catalogId, out PdfDictionary catalog, out _);

        // Build a /Kids chain `depth` deep; the leaf carries the signature.
        PdfObjectId sigId = new PdfObjectId(5, 0);
        objects.Add(new PdfIndirectObject(sigId, SignatureDictionary()));

        PdfDictionary leaf = new PdfDictionary();
        leaf.Set(PdfName.Intern("FT"), PdfName.Intern("Sig"));
        leaf.Set(PdfName.Intern("V"), new PdfReference(sigId));
        PdfObjectId leafId = new PdfObjectId(6, 0);
        objects.Add(new PdfIndirectObject(leafId, leaf));

        PdfReference childRef = new PdfReference(leafId);
        int nextNumber = 7;
        for (int level = 0; level < depth; level++)
        {
            PdfDictionary node = new PdfDictionary();
            node.Set(PdfName.Intern("Kids"), new PdfArray([childRef]));
            PdfObjectId nodeId = new PdfObjectId(nextNumber++, 0);
            objects.Add(new PdfIndirectObject(nodeId, node));
            childRef = new PdfReference(nodeId);
        }

        PdfDictionary acroForm = new PdfDictionary();
        acroForm.Set(PdfName.Intern("Fields"), new PdfArray([childRef]));
        catalog.Set(PdfName.Intern("AcroForm"), acroForm);
        return Write((objects, Trailer(catalogId)));
    }

    private static byte[] BuildPlainFormPdf()
    {
        PdfObjectId catalogId = new PdfObjectId(1, 0);
        PdfObjectId fieldId = new PdfObjectId(5, 0);
        List<PdfIndirectObject> objects = NewBody(catalogId, out PdfDictionary catalog, out _);

        PdfDictionary field = new PdfDictionary();
        field.Set(PdfName.Intern("FT"), PdfName.Intern("Tx"));
        field.Set(PdfName.Intern("T"), new PdfString("name"));
        field.Set(PdfName.Intern("V"), new PdfString("Arun"));
        objects.Add(new PdfIndirectObject(fieldId, field));

        PdfDictionary acroForm = new PdfDictionary();
        acroForm.Set(PdfName.Intern("Fields"), new PdfArray([new PdfReference(fieldId)]));
        catalog.Set(PdfName.Intern("AcroForm"), acroForm);
        return Write((objects, Trailer(catalogId)));
    }

    private static byte[] BuildPermsOnlyPdf()
    {
        PdfObjectId catalogId = new PdfObjectId(1, 0);
        PdfObjectId permSigId = new PdfObjectId(5, 0);
        List<PdfIndirectObject> objects = NewBody(catalogId, out PdfDictionary catalog, out _);

        objects.Add(new PdfIndirectObject(permSigId, SignatureDictionary()));
        PdfDictionary perms = new PdfDictionary();
        perms.Set(PdfName.Intern("DocMDP"), new PdfReference(permSigId));
        catalog.Set(PdfName.Intern("Perms"), perms);
        return Write((objects, Trailer(catalogId)));
    }

    private static byte[] BuildPlainPdf()
    {
        PdfObjectId catalogId = new PdfObjectId(1, 0);
        return Write((NewBody(catalogId, out _, out _), Trailer(catalogId)));
    }

    private static PdfDictionary SignatureDictionary()
    {
        PdfDictionary sig = new PdfDictionary();
        sig.Set(PdfName.Type, PdfName.Intern("Sig"));
        PdfPrimitive[] range = new PdfPrimitive[ByteRange.Length];
        for (int i = 0; i < ByteRange.Length; i++)
        {
            range[i] = new PdfInteger(ByteRange[i]);
        }

        sig.Set(PdfName.Intern("ByteRange"), new PdfArray(range));
        return sig;
    }

    // A one-page body numbered 1 (catalog), 2 (pages), 3 (page), 4 (content).
    private static List<PdfIndirectObject> NewBody(
        PdfObjectId catalogId, out PdfDictionary catalog, out PdfDictionary page)
    {
        PdfObjectId pagesId = new PdfObjectId(2, 0);
        PdfObjectId pageId = new PdfObjectId(3, 0);
        PdfObjectId contentId = new PdfObjectId(4, 0);

        byte[] content = Encoding.ASCII.GetBytes("BT /F1 12 Tf 40 700 Td (hello) Tj ET");
        PdfDictionary contentDict = new PdfDictionary();
        contentDict.Set(PdfName.Length, content.Length);

        page = new PdfDictionary();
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

        catalog = new PdfDictionary();
        catalog.Set(PdfName.Type, PdfName.Catalog);
        catalog.Set(PdfName.Pages, new PdfReference(pagesId));

        return new List<PdfIndirectObject>
        {
            new PdfIndirectObject(catalogId, catalog),
            new PdfIndirectObject(pagesId, pages),
            new PdfIndirectObject(pageId, page),
            new PdfIndirectObject(contentId, new PdfStream(contentDict, content)),
        };
    }

    private static PdfDictionary Trailer(PdfObjectId catalogId)
    {
        PdfDictionary trailer = new PdfDictionary();
        trailer.Set(PdfName.Root, new PdfReference(catalogId));
        return trailer;
    }

    private static byte[] Write((List<PdfIndirectObject> Objects, PdfDictionary Trailer) doc)
    {
        using MemoryStream ms = new MemoryStream();
        PdfWriter.Write(ms, doc.Objects, doc.Trailer);
        return ms.ToArray();
    }
}
