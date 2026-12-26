// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §12.3.3 — Document outline (bookmarks)
// PHASE: 3.37.0 (backlog #77 / DOC-01) — bookmarks nested deeper than the 256-
//        level read bound now warn instead of being dropped silently.

using System.Collections.Generic;
using System.IO;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.IO;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Forms.Tests;

public sealed class OutlineDepthWarn337Tests
{
    [Fact]
    public void GetOutlines_DeeperThan256Levels_WarnsOnce()
    {
        List<PdfWarning> warnings = new List<PdfWarning>();
        using PdfDocument doc = Open(NestedOutlinePdf(260), warnings);

        OutlineReader.GetOutlines(doc);

        warnings.Should().ContainSingle(w => w.Kind == PdfWarningKind.OutlineDepthTruncated,
            "the chain is deeper than the 256-level read bound");
    }

    [Fact]
    public void GetOutlines_WithinDepth_NoWarning()
    {
        List<PdfWarning> warnings = new List<PdfWarning>();
        using PdfDocument doc = Open(NestedOutlinePdf(10), warnings);

        OutlineReader.GetOutlines(doc);

        warnings.Should().NotContain(w => w.Kind == PdfWarningKind.OutlineDepthTruncated,
            "a shallow outline is fully read");
    }

    private static PdfDocument Open(byte[] bytes, List<PdfWarning> sink)
    {
        return PdfDocument.Open(new MemoryStream(bytes), new PdfOpenOptions
        {
            LeaveOpen = true,
            OnWarning = sink.Add,
        });
    }

    // A document whose outline is a single chain nested `levels` deep: each item
    // has one child (/First) and no sibling (/Next).
    private static byte[] NestedOutlinePdf(int levels)
    {
        PdfObjectId catalogId = new(1, 0);
        PdfObjectId pagesId = new(2, 0);
        PdfObjectId pageId = new(3, 0);
        PdfObjectId outlineRootId = new(4, 0);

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
        catalogDict.Set(PdfName.Outlines, new PdfReference(outlineRootId));

        List<PdfIndirectObject> objects = [
            new PdfIndirectObject(catalogId, catalogDict),
            new PdfIndirectObject(pagesId, pagesDict),
            new PdfIndirectObject(pageId, pageDict),
        ];

        PdfObjectId FirstItemId() => new(5, 0);

        PdfDictionary outlineRoot = new();
        outlineRoot.Set(PdfName.Type, PdfName.Intern("Outlines"));
        outlineRoot.Set(PdfName.Intern("First"), new PdfReference(FirstItemId()));
        objects.Add(new PdfIndirectObject(outlineRootId, outlineRoot));

        for (int i = 0; i < levels; i++)
        {
            PdfObjectId itemId = new(5 + i, 0);
            PdfDictionary item = new();
            item.Set(PdfName.Intern("Title"), new PdfString("L" + i.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            item.Set(PdfName.Intern("Parent"), new PdfReference(i == 0 ? outlineRootId : new PdfObjectId(5 + i - 1, 0)));
            if (i < levels - 1)
            {
                item.Set(PdfName.Intern("First"), new PdfReference(new PdfObjectId(5 + i + 1, 0)));
            }

            objects.Add(new PdfIndirectObject(itemId, item));
        }

        PdfDictionary trailer = new();
        trailer.Set(PdfName.Root, new PdfReference(catalogId));

        using MemoryStream ms = new MemoryStream();
        PdfWriter.Write(ms, objects, trailer);
        return ms.ToArray();
    }
}
