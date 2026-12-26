// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §14.7 — Logical structure (tags)
// PHASE: 3.37.0 (D-421, IO-04 / 0.10c) — a rewrite warns when it cannot carry the
//        source's tag tree (/StructTreeRoot) into the output.

using System.Collections.Generic;
using System.IO;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.IO;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Operations.Tests;

public sealed class WarnOnTags337Tests
{
    [Fact]
    public void RotatePages_TaggedSource_WarnsStructureTreeDropped()
    {
        List<PdfWarning> warnings = new List<PdfWarning>();
        using PdfDocument doc = Open(TaggedPdf(tagged: true), warnings);

        using MemoryStream output = new MemoryStream();
        PageOperations.RotatePages(output, doc, 90);

        warnings.Should().Contain(w => w.Kind == PdfWarningKind.StructureTreeDropped,
            "rotating a tagged document drops its tag tree");
    }

    [Fact]
    public void RotatePages_UntaggedSource_NoWarning()
    {
        List<PdfWarning> warnings = new List<PdfWarning>();
        using PdfDocument doc = Open(TaggedPdf(tagged: false), warnings);

        using MemoryStream output = new MemoryStream();
        PageOperations.RotatePages(output, doc, 90);

        warnings.Should().NotContain(w => w.Kind == PdfWarningKind.StructureTreeDropped,
            "an untagged document has no tag tree to drop");
    }

    [Fact]
    public void Merge_TaggedSource_WarnsStructureTreeDropped()
    {
        List<PdfWarning> warnings = new List<PdfWarning>();
        using PdfDocument a = Open(TaggedPdf(tagged: true), warnings);
        using PdfDocument b = Open(TaggedPdf(tagged: false), warnings);

        using MemoryStream output = new MemoryStream();
        PageOperations.Merge(output, new List<PdfDocument> { a, b }, new MergeOptions());

        warnings.Should().Contain(w => w.Kind == PdfWarningKind.StructureTreeDropped,
            "the tagged input's tag tree is not carried into the merge");
    }

    private static PdfDocument Open(byte[] bytes, List<PdfWarning> sink)
    {
        return PdfDocument.Open(new MemoryStream(bytes), new PdfOpenOptions
        {
            LeaveOpen = true,
            OnWarning = sink.Add,
        });
    }

    private static byte[] TaggedPdf(bool tagged)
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

        if (tagged)
        {
            PdfObjectId structId = new(4, 0);
            PdfDictionary structRoot = new();
            structRoot.Set(PdfName.Type, PdfName.Intern("StructTreeRoot"));
            catalogDict.Set(PdfName.Intern("StructTreeRoot"), new PdfReference(structId));
            objects.Add(new PdfIndirectObject(structId, structRoot));
        }

        PdfDictionary trailer = new();
        trailer.Set(PdfName.Root, new PdfReference(catalogId));

        using MemoryStream ms = new MemoryStream();
        PdfWriter.Write(ms, objects, trailer);
        return ms.ToArray();
    }
}
