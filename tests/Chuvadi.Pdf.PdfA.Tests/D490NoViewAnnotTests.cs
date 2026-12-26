// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// D-490 PDF/A regression.
//   H-13: an annotation shown nowhere (NoView without Print) must be removed on
//         PDF/A conversion, not given the Print flag and thereby made visible.

using System.Collections.Generic;
using System.IO;
using System.Text;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.IO;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.PdfA.Tests;

public sealed class D490NoViewAnnotTests
{
    private const int FlagPrint = 0x4;
    private const int FlagNoView = 0x20;

    [Fact]
    public void NoViewWithoutPrintAnnotation_IsRemovedNotMadeVisible()
    {
        // The page carries two annotations: one NoView-and-not-printed (shown
        // nowhere) and one ordinary printable one. Before H-13 the NoView one was
        // given the Print flag and had NoView cleared, so a hidden overlay became
        // visible and printable. It must instead be dropped.
        byte[] input = BuildPdfWithTwoAnnots();
        using PdfDocument document = PdfDocument.Open(new MemoryStream(input));
        PdfAOptions options = new PdfAOptions
        {
            Conformance = PdfAConformance.PdfA1B,
            Title = "NoView Test",
            Author = "Chuvadi",
        };

        using MemoryStream output = new MemoryStream();
        PdfAWriter.Write(output, document, options);
        byte[] bytes = output.ToArray();

        using PdfDocument result = PdfDocument.Open(new MemoryStream(bytes));
        PdfDictionary page = result.Pages[0].Dictionary;
        page.TryGetValue(PdfName.Intern("Annots"), out PdfPrimitive? annotsPrim).Should().BeTrue();
        PdfArray annots = (PdfArray)result.Objects.Resolve(annotsPrim!);

        annots.Count.Should().Be(1, "the show-nowhere annotation must be removed (H-13)");

        // The survivor is the ordinary annotation, and it is shown somewhere:
        // NoView is clear and Print is set (the writer forces Print on).
        PdfDictionary survivor = (PdfDictionary)result.Objects.Resolve(annots[0]);
        int survivorFlags = survivor.GetInteger(PdfName.Intern("F"), 0);
        (survivorFlags & FlagNoView).Should().Be(0, "the kept annotation is not NoView (H-13)");
        (survivorFlags & FlagPrint).Should().Be(FlagPrint, "the kept annotation is shown in print (H-13)");

        // The removed annotation's content must not linger anywhere in the file.
        Encoding.Latin1.GetString(bytes).Should().NotContain(
            "NOVIEWSECRET", "the removed annotation's content must be gone (H-13)");
    }

    private static byte[] BuildPdfWithTwoAnnots()
    {
        int number = 1;
        List<PdfIndirectObject> objects = new List<PdfIndirectObject>();
        PdfObjectId Allocate() => new PdfObjectId(number++, 0);

        PdfObjectId fontId = Allocate();
        PdfDictionary font = new PdfDictionary();
        font.Set(PdfName.Type, PdfName.Intern("Font"));
        font.Set(PdfName.Intern("Subtype"), PdfName.Intern("Type1"));
        font.Set(PdfName.Intern("BaseFont"), PdfName.Intern("Helvetica"));
        font.Set(PdfName.Intern("Encoding"), PdfName.Intern("WinAnsiEncoding"));
        objects.Add(new PdfIndirectObject(fontId, font));

        PdfObjectId contentId = Allocate();
        byte[] content = Encoding.ASCII.GetBytes("BT /F1 24 Tf 72 700 Td (NoView annotation test) Tj ET");
        objects.Add(new PdfIndirectObject(contentId, new PdfStream(new PdfDictionary(), content)));

        PdfDictionary fontResources = new PdfDictionary();
        fontResources.Set(PdfName.Intern("F1"), new PdfReference(fontId));
        PdfDictionary resources = new PdfDictionary();
        resources.Set(PdfName.Intern("Font"), fontResources);

        PdfObjectId pagesId = Allocate();
        PdfObjectId pageId = Allocate();

        PdfObjectId hiddenAnnotId = Allocate();
        objects.Add(new PdfIndirectObject(hiddenAnnotId, Annot(pageId, FlagNoView, "NOVIEWSECRET")));
        PdfObjectId visibleAnnotId = Allocate();
        objects.Add(new PdfIndirectObject(visibleAnnotId, Annot(pageId, FlagPrint, "VISIBLEANNOT")));

        PdfDictionary page = new PdfDictionary();
        page.Set(PdfName.Type, PdfName.Intern("Page"));
        page.Set(PdfName.Intern("Parent"), new PdfReference(pagesId));
        page.Set(PdfName.Intern("MediaBox"), new PdfArray(new PdfPrimitive[]
        {
            new PdfInteger(0),
            new PdfInteger(0),
            new PdfInteger(612),
            new PdfInteger(792),
        }));
        page.Set(PdfName.Intern("Resources"), resources);
        page.Set(PdfName.Intern("Contents"), new PdfReference(contentId));
        page.Set(PdfName.Intern("Annots"), new PdfArray(new PdfPrimitive[]
        {
            new PdfReference(hiddenAnnotId),
            new PdfReference(visibleAnnotId),
        }));
        objects.Add(new PdfIndirectObject(pageId, page));

        PdfDictionary pages = new PdfDictionary();
        pages.Set(PdfName.Type, PdfName.Intern("Pages"));
        pages.Set(PdfName.Intern("Kids"), new PdfArray(new PdfPrimitive[] { new PdfReference(pageId) }));
        pages.Set(PdfName.Intern("Count"), 1);
        objects.Add(new PdfIndirectObject(pagesId, pages));

        PdfObjectId catalogId = Allocate();
        PdfDictionary catalog = new PdfDictionary();
        catalog.Set(PdfName.Type, PdfName.Intern("Catalog"));
        catalog.Set(PdfName.Intern("Pages"), new PdfReference(pagesId));
        objects.Add(new PdfIndirectObject(catalogId, catalog));

        PdfDictionary trailer = new PdfDictionary();
        trailer.Set(PdfName.Root, new PdfReference(catalogId));
        trailer.Set(PdfName.Intern("Size"), number);

        using MemoryStream stream = new MemoryStream();
        PdfWriter.Write(stream, objects, trailer, null);
        return stream.ToArray();
    }

    private static PdfDictionary Annot(PdfObjectId pageId, int flags, string contents)
    {
        PdfDictionary annot = new PdfDictionary();
        annot.Set(PdfName.Type, PdfName.Intern("Annot"));
        annot.Set(PdfName.Intern("Subtype"), PdfName.Intern("Square"));
        annot.Set(PdfName.Intern("Rect"), new PdfArray(new PdfPrimitive[]
        {
            new PdfInteger(72),
            new PdfInteger(72),
            new PdfInteger(172),
            new PdfInteger(172),
        }));
        annot.Set(PdfName.Intern("F"), flags);
        annot.Set(PdfName.Intern("Contents"), new PdfString(Encoding.ASCII.GetBytes(contents)));
        annot.Set(PdfName.Intern("P"), new PdfReference(pageId));
        return annot;
    }
}
