// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// D-525 N-10 (high, pre-existing in final): the redactor looked resource names
// up in /Resources using the content stream's RAW token bytes, without decoding
// the #xx escapes PDF names may carry (ISO 32000-1 §7.3.5). So a resource
// referenced as "/Im#20A" (key "Im A") or "/T#20A" (font "T A") was not found:
//   - an image was not recognised under the box, so it was not pixel-blanked —
//     the covered part leaked, or the whole image was dropped, losing the part
//     outside the box;
//   - a font was not resolved, so its real /Widths were replaced by an estimate,
//     the glyph positions were mis-computed, and glyphs inside the box survived.
// The fix decodes names (DecodeNameText) in every resource lookup. Names are
// still WRITTEN through the shared writer's EncodeName (the escapes are
// preserved), and the redactor only emits its own generated, escape-free names.
//
// Fixtures are built with Chuvadi's own writer (no external PDF tool); the
// image samples are uncompressed so a signature appears verbatim and
// PdfFileOracle.ContainsBytes is an exact whole-file byte oracle.
//
// Do-nothing proof (verified 2026-12-14): reverting the DecodeNameText lookups
// fails both tests — the escaped image keeps its in-box bytes (or loses the
// out-of-box part), and the escaped-font glyphs survive inside the box.

using System.Collections.Generic;
using System.IO;
using System.Text;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Graphics;
using Chuvadi.Pdf.IO;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;
using Chuvadi.Pdf.TestSupport;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Redaction.Tests;

public sealed class D525EscapedNameLeakTests
{
    private static readonly byte[] InsideBoxSignature = Encoding.ASCII.GetBytes("ESC_IN_BOX_D525");
    private static readonly byte[] OutsideBoxSignature = Encoding.ASCII.GetBytes("ESC_OUT_BOX_D525");

    [Fact]
    public void EscapedImageName_PartlyCovered_RedactsInsideBox_KeepsOutsideBox()
    {
        // 4 wide x 8 tall RGB, uncompressed. Rows 0-1 (top) carry the "outside"
        // signature, rows 6-7 (bottom) the "inside" one. The image fills device
        // [60,60]-[140,140]; the box covers the bottom half (device y 60-100 =
        // rows 4-7). The image is referenced as "/Im#20A" with resource key
        // "Im A" — only a decoded lookup finds it.
        byte[] samples = new byte[4 * 8 * 3];
        for (int i = 0; i < samples.Length; i++)
        {
            samples[i] = 0x80;
        }

        PlaceAt(samples, OutsideBoxSignature, 0);
        PlaceAt(samples, InsideBoxSignature, 6 * 4 * 3);

        byte[] fixture = BuildEscapedImagePage(samples, 4, 8, "80 0 0 80 60 60");

        PdfFileOracle input = PdfFileOracle.Read(fixture);
        input.ContainsBytes(InsideBoxSignature).Should().BeTrue("positive control: in-box bytes present in the input");
        input.ContainsBytes(OutsideBoxSignature).Should().BeTrue("positive control: out-of-box bytes present in the input");

        using PdfDocument doc = PdfDocument.Open(new MemoryStream(fixture));
        using MemoryStream ms = new MemoryStream();
        Redactor.Apply(ms, doc, new RedactionOptions { Rectangles = { new RedactionRect(0, new RectangleF(50, 60, 100, 40)) } });
        byte[] redacted = ms.ToArray();

        PdfFileOracle output = PdfFileOracle.Read(redacted);
        output.ContainsBytes(InsideBoxSignature).Should().BeFalse(
            "the escaped-named image must be found and the covered part blanked (D-525 N-10); undecoded, it was "
            + "not recognised, so the covered pixels leaked");
        output.ContainsBytes(OutsideBoxSignature).Should().BeTrue(
            "the part of the escaped-named image outside the box must be kept, not dropped with the rest (D-525 N-10)");
    }

    [Fact]
    public void EscapedFontName_TextInsideBox_IsRemoved()
    {
        // Font "T A" (referenced "/T#20A") with real /Widths of 1000 (one full em
        // per glyph), drawing "ABCDEFGHIJ" at size 10 from x=10: glyph k spans
        // device x [10+10k, 20+10k]. The box x 45-95 covers D..H. Only a decoded
        // font lookup gives the redactor the real widths; with the fallback
        // estimate the glyphs are compressed and D/E are judged left of the box
        // and survive inside it.
        byte[] fixture = BuildEscapedFontPage();

        using PdfDocument doc = PdfDocument.Open(new MemoryStream(fixture));
        using MemoryStream ms = new MemoryStream();
        Redactor.Apply(ms, doc, new RedactionOptions { Rectangles = { new RedactionRect(0, new RectangleF(45, 60, 50, 20)) } });
        using PdfDocument outDoc = PdfDocument.Open(new MemoryStream(ms.ToArray()));

        // Nothing drawn by the escaped-named font may survive inside the box.
        RedactionVerifier.Verify(outDoc, new[] { new RedactionRect(0, new RectangleF(45, 60, 50, 20)) }).IsClean
            .Should().BeTrue("the escaped-named font must be resolved so the glyphs inside the box are removed (D-525 N-10)");
    }

    private static void PlaceAt(byte[] buffer, byte[] value, int offset)
    {
        for (int i = 0; i < value.Length; i++)
        {
            buffer[offset + i] = value[i];
        }
    }

    private static byte[] BuildEscapedImagePage(byte[] samples, int width, int height, string imageCm)
    {
        PdfObjectId catalogId = new PdfObjectId(1, 0);
        PdfObjectId pagesId = new PdfObjectId(2, 0);
        PdfObjectId pageId = new PdfObjectId(3, 0);
        PdfObjectId contentId = new PdfObjectId(4, 0);
        PdfObjectId imageId = new PdfObjectId(5, 0);

        PdfArray mediaBox = MediaBox();

        PdfDictionary imageDict = new PdfDictionary();
        imageDict.Set(PdfName.Type, PdfName.Intern("XObject"));
        imageDict.Set(PdfName.Subtype, PdfName.Intern("Image"));
        imageDict.Set(PdfName.Intern("Width"), width);
        imageDict.Set(PdfName.Intern("Height"), height);
        imageDict.Set(PdfName.Intern("ColorSpace"), PdfName.Intern("DeviceRGB"));
        imageDict.Set(PdfName.Intern("BitsPerComponent"), 8);
        imageDict.Set(PdfName.Length, samples.Length);
        PdfStream imageStream = new PdfStream(imageDict, samples);

        // Resource key is the DECODED name "Im A"; the content references the
        // ESCAPED form "/Im#20A". The writer escapes the key to "/Im#20A" too.
        PdfDictionary xobjects = new PdfDictionary();
        xobjects.Set(PdfName.Intern("Im A"), new PdfReference(imageId));
        PdfDictionary resources = new PdfDictionary();
        resources.Set(PdfName.XObject, xobjects);

        byte[] content = Encoding.ASCII.GetBytes("q " + imageCm + " cm /Im#20A Do Q");
        PdfDictionary contentDict = new PdfDictionary();
        contentDict.Set(PdfName.Length, content.Length);

        PdfDictionary page = new PdfDictionary();
        page.Set(PdfName.Type, PdfName.Page);
        page.Set(PdfName.Parent, new PdfReference(pagesId));
        page.Set(PdfName.MediaBox, mediaBox);
        page.Set(PdfName.Contents, new PdfReference(contentId));
        page.Set(PdfName.Resources, resources);

        return Assemble(catalogId, pagesId, pageId, new List<PdfIndirectObject>
        {
            new PdfIndirectObject(contentId, new PdfStream(contentDict, content)),
            new PdfIndirectObject(imageId, imageStream),
            new PdfIndirectObject(pageId, page),
        });
    }

    private static byte[] BuildEscapedFontPage()
    {
        PdfObjectId catalogId = new PdfObjectId(1, 0);
        PdfObjectId pagesId = new PdfObjectId(2, 0);
        PdfObjectId pageId = new PdfObjectId(3, 0);
        PdfObjectId contentId = new PdfObjectId(4, 0);
        PdfObjectId fontId = new PdfObjectId(5, 0);

        PdfArray mediaBox = MediaBox();

        // Helvetica with explicit wide /Widths (1000 per glyph) for A..J.
        PdfPrimitive[] widths = new PdfPrimitive[10];
        for (int i = 0; i < widths.Length; i++)
        {
            widths[i] = new PdfInteger(1000);
        }

        PdfDictionary font = new PdfDictionary();
        font.Set(PdfName.Type, PdfName.Intern("Font"));
        font.Set(PdfName.Subtype, PdfName.Intern("Type1"));
        font.Set(PdfName.Intern("BaseFont"), PdfName.Intern("Helvetica"));
        font.Set(PdfName.Intern("FirstChar"), 65);   // 'A'
        font.Set(PdfName.Intern("LastChar"), 74);    // 'J'
        font.Set(PdfName.Intern("Widths"), new PdfArray(widths));

        PdfDictionary fonts = new PdfDictionary();
        fonts.Set(PdfName.Intern("T A"), new PdfReference(fontId));   // decoded key
        PdfDictionary resources = new PdfDictionary();
        resources.Set(PdfName.Intern("Font"), fonts);

        // Draw "ABCDEFGHIJ" at size 10 from x=10, y=65, with the ESCAPED font
        // name "/T#20A".
        byte[] content = Encoding.ASCII.GetBytes("BT /T#20A 10 Tf 10 65 Td (ABCDEFGHIJ) Tj ET");
        PdfDictionary contentDict = new PdfDictionary();
        contentDict.Set(PdfName.Length, content.Length);

        PdfDictionary page = new PdfDictionary();
        page.Set(PdfName.Type, PdfName.Page);
        page.Set(PdfName.Parent, new PdfReference(pagesId));
        page.Set(PdfName.MediaBox, mediaBox);
        page.Set(PdfName.Contents, new PdfReference(contentId));
        page.Set(PdfName.Resources, resources);

        return Assemble(catalogId, pagesId, pageId, new List<PdfIndirectObject>
        {
            new PdfIndirectObject(contentId, new PdfStream(contentDict, content)),
            new PdfIndirectObject(fontId, font),
            new PdfIndirectObject(pageId, page),
        });
    }

    private static PdfArray MediaBox() => new PdfArray(new PdfPrimitive[]
    {
        new PdfInteger(0),
        new PdfInteger(0),
        new PdfInteger(200),
        new PdfInteger(200),
    });

    private static byte[] Assemble(
        PdfObjectId catalogId, PdfObjectId pagesId, PdfObjectId pageId, List<PdfIndirectObject> objects)
    {
        PdfDictionary pages = new PdfDictionary();
        pages.Set(PdfName.Type, PdfName.Pages);
        pages.Set(PdfName.Kids, new PdfArray(new PdfPrimitive[] { new PdfReference(pageId) }));
        pages.Set(PdfName.Count, 1);
        objects.Add(new PdfIndirectObject(pagesId, pages));

        PdfDictionary catalog = new PdfDictionary();
        catalog.Set(PdfName.Type, PdfName.Catalog);
        catalog.Set(PdfName.Pages, new PdfReference(pagesId));
        objects.Add(new PdfIndirectObject(catalogId, catalog));

        PdfDictionary trailer = new PdfDictionary();
        trailer.Set(PdfName.Root, new PdfReference(catalogId));

        using MemoryStream output = new MemoryStream();
        PdfWriter.Write(output, objects, trailer);
        return output.ToArray();
    }
}
