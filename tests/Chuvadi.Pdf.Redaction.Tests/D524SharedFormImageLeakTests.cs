// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// D-524: the D-522 per-page copy-on-write for shared forms (P-1) fixed text and
// vector content but broke the image path.
//   L-1 (high): a page's per-page copy was built from CopyDictionary(original),
//        so it kept the ORIGINAL image in its resources. The per-page rewrite
//        ran with a null blanked-image list, so a covered image was removed from
//        the content whole, but its untouched bytes stayed reachable through the
//        copy — a redacted image whose pixels could still be extracted.
//   O-1 (medium): because the per-page rewrite could not pixel-blank (null
//        list), the part of a partly-covered image OUTSIDE the box was removed
//        with the rest, silently.
//
// The fix mirrors the aggregate path inside IsolateSharedFormsPerPage: the
// per-page rewrite is given its own blanked-image list (so a partly-covered
// image is pixel-blanked, keeping the outside), then the copy has its unused
// images pruned (so the original bytes do not survive) and its own blanked
// images installed.
//
// These fixtures are built with Chuvadi's own writer (no external PDF tool). The
// image samples are uncompressed, so a distinctive signature appears verbatim in
// the file and PdfFileOracle.ContainsBytes is an exact whole-file byte oracle.
// Every negative check is paired with a positive control on the input.
//
// Do-nothing proof (verified 2026-12-14): reverting the two IsolateSharedForms-
// PerPage edits (pass null again; drop the PruneUnusedImages + AddBlankedImages
// calls) makes both ContainsBytes(...).Should().BeFalse() assertions fail — the
// original image survives in the per-page copies.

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

public sealed class D524SharedFormImageLeakTests
{
    // L-1: image fully inside the box on both pages. Its whole signature must be
    // gone from the output — nothing of it may survive anywhere.
    private static readonly byte[] FullLeakSignature = Encoding.ASCII.GetBytes("CHUVADI_IMG_LEAK_D524");

    // O-1: a partly-covered image. The in-box region is overwritten; the
    // out-of-box region is kept.
    private static readonly byte[] InsideBoxSignature = Encoding.ASCII.GetBytes("IN_BOX_GONE_D524");
    private static readonly byte[] OutsideBoxSignature = Encoding.ASCII.GetBytes("OUT_SURVIVES_D524");

    [Fact]
    public void SharedFormImage_FullyInsideBox_LeavesNoOriginalImageBytes()
    {
        // 8x8 RGB, uncompressed, filled by repeating the signature so it appears
        // verbatim. The form draws the image at device [40,40]-[100,100] AND a
        // filled rectangle at [140,140]-[180,180]. Both pages cover the image, so
        // nothing legitimately shows it; page 1 ALSO covers the rectangle while
        // page 0 does not, so page 0's own-rectangle result differs from the
        // aggregate and a per-page copy is forced for page 0 — the copy that, in
        // d523, kept the image's original bytes (L-1).
        byte[] samples = FillRepeating(FullLeakSignature, 8 * 8 * 3);
        byte[] fixture = BuildSharedFormImageFixture(
            samples, 8, 8, "60 0 0 60 40 40", " q 140 140 40 40 re f Q");

        PdfFileOracle.Read(fixture).ContainsBytes(FullLeakSignature).Should().BeTrue(
            "positive control: the uncompressed image's signature must be present in the input");

        // Page 0: image only. Page 1: image + rectangle. Both cover the image.
        RectangleF imageOnly = new RectangleF(30, 30, 80, 80);
        RectangleF imageAndRect = new RectangleF(30, 30, 160, 160);
        byte[] redacted = RedactBothPages(fixture, imageOnly, imageAndRect);

        PdfFileOracle.Read(redacted).ContainsBytes(FullLeakSignature).Should().BeFalse(
            "a redacted image that no page draws must not survive anywhere in the output (D-524 L-1); the "
            + "per-page copy kept the original image in its resources");
    }

    [Fact]
    public void SharedFormImage_PartlyCovered_RemovesInsideBox_KeepsOutsideBox()
    {
        // 4 wide x 8 tall RGB, uncompressed. Row 0 is the top. Rows 0-1 carry the
        // "outside" signature, rows 6-7 the "inside" one, the rest is filler.
        // Placed to fill device [60,60]-[140,140] (each row is 10 device units
        // tall); the box covers the bottom half, device y in [60,100] = rows 4-7.
        byte[] samples = new byte[4 * 8 * 3];
        for (int i = 0; i < samples.Length; i++)
        {
            samples[i] = 0x80;
        }

        PlaceAt(samples, OutsideBoxSignature, 0);          // rows 0-1 (top, outside the box)
        PlaceAt(samples, InsideBoxSignature, 6 * 4 * 3);   // rows 6-7 (bottom, inside the box)

        byte[] fixture = BuildSharedFormImageFixture(samples, 4, 8, "80 0 0 80 60 60");

        PdfFileOracle input = PdfFileOracle.Read(fixture);
        input.ContainsBytes(InsideBoxSignature).Should().BeTrue("positive control: in-box bytes present in the input");
        input.ContainsBytes(OutsideBoxSignature).Should().BeTrue("positive control: out-of-box bytes present in the input");

        RectangleF box = new RectangleF(50, 60, 100, 40);
        byte[] redacted = RedactBothPages(fixture, box, box);

        PdfFileOracle output = PdfFileOracle.Read(redacted);
        output.ContainsBytes(InsideBoxSignature).Should().BeFalse(
            "the covered part of the image must be blanked and the original must not survive in the per-page "
            + "copies (D-524 L-1/O-1)");
        output.ContainsBytes(OutsideBoxSignature).Should().BeTrue(
            "the part of the image outside the box must be kept, not dropped with the rest (D-524 O-1)");
    }

    private static byte[] FillRepeating(byte[] seed, int length)
    {
        byte[] buffer = new byte[length];
        for (int i = 0; i < length; i++)
        {
            buffer[i] = seed[i % seed.Length];
        }

        return buffer;
    }

    private static void PlaceAt(byte[] buffer, byte[] value, int offset)
    {
        for (int i = 0; i < value.Length; i++)
        {
            buffer[offset + i] = value[i];
        }
    }

    private static byte[] RedactBothPages(byte[] fixture, RectangleF page0Box, RectangleF page1Box)
    {
        using PdfDocument doc = PdfDocument.Open(new MemoryStream(fixture));
        using MemoryStream ms = new MemoryStream();
        Redactor.Apply(ms, doc, new RedactionOptions
        {
            Rectangles =
            {
                new RedactionRect(0, page0Box),
                new RedactionRect(1, page1Box),
            },
        });
        return ms.ToArray();
    }

    // Two pages, each with its OWN /Resources /XObject /Fm0 pointing at one
    // shared form (object 7). The form draws one uncompressed image (object 8)
    // through the given cm. Both pages drawing the same form is what triggers the
    // per-page copy-on-write.
    private static byte[] BuildSharedFormImageFixture(
        byte[] samples, int width, int height, string imageCm, string extraFormOps = "")
    {
        PdfObjectId catalogId = new PdfObjectId(1, 0);
        PdfObjectId pagesId = new PdfObjectId(2, 0);
        PdfObjectId page0Id = new PdfObjectId(3, 0);
        PdfObjectId page1Id = new PdfObjectId(4, 0);
        PdfObjectId content0Id = new PdfObjectId(5, 0);
        PdfObjectId content1Id = new PdfObjectId(6, 0);
        PdfObjectId formId = new PdfObjectId(7, 0);
        PdfObjectId imageId = new PdfObjectId(8, 0);

        PdfArray mediaBox = new PdfArray(new PdfPrimitive[]
        {
            new PdfInteger(0),
            new PdfInteger(0),
            new PdfInteger(200),
            new PdfInteger(200),
        });

        // Image XObject — uncompressed DeviceRGB, so its samples are verbatim.
        PdfDictionary imageDict = new PdfDictionary();
        imageDict.Set(PdfName.Type, PdfName.Intern("XObject"));
        imageDict.Set(PdfName.Subtype, PdfName.Intern("Image"));
        imageDict.Set(PdfName.Intern("Width"), width);
        imageDict.Set(PdfName.Intern("Height"), height);
        imageDict.Set(PdfName.Intern("ColorSpace"), PdfName.Intern("DeviceRGB"));
        imageDict.Set(PdfName.Intern("BitsPerComponent"), 8);
        imageDict.Set(PdfName.Length, samples.Length);
        PdfStream imageStream = new PdfStream(imageDict, samples);

        // Shared form XObject drawing the image.
        byte[] formContent = Encoding.ASCII.GetBytes("q " + imageCm + " cm /Im0 Do Q" + extraFormOps);
        PdfDictionary formXObjects = new PdfDictionary();
        formXObjects.Set(PdfName.Intern("Im0"), new PdfReference(imageId));
        PdfDictionary formResources = new PdfDictionary();
        formResources.Set(PdfName.XObject, formXObjects);
        PdfDictionary formDict = new PdfDictionary();
        formDict.Set(PdfName.Type, PdfName.Intern("XObject"));
        formDict.Set(PdfName.Subtype, PdfName.Intern("Form"));
        formDict.Set(PdfName.Intern("FormType"), 1);
        formDict.Set(PdfName.Intern("BBox"), mediaBox);
        formDict.Set(PdfName.Resources, formResources);
        formDict.Set(PdfName.Length, formContent.Length);
        PdfStream formStream = new PdfStream(formDict, formContent);

        byte[] pageContent = Encoding.ASCII.GetBytes("q 1 0 0 1 0 0 cm /Fm0 Do Q");

        List<PdfIndirectObject> objects = new List<PdfIndirectObject>
        {
            new PdfIndirectObject(content0Id, new PdfStream(LengthDict(pageContent.Length), pageContent)),
            new PdfIndirectObject(content1Id, new PdfStream(LengthDict(pageContent.Length), pageContent)),
            new PdfIndirectObject(formId, formStream),
            new PdfIndirectObject(imageId, imageStream),
            new PdfIndirectObject(page0Id, BuildPage(pagesId, mediaBox, content0Id, formId)),
            new PdfIndirectObject(page1Id, BuildPage(pagesId, mediaBox, content1Id, formId)),
        };

        PdfDictionary pages = new PdfDictionary();
        pages.Set(PdfName.Type, PdfName.Pages);
        pages.Set(PdfName.Kids, new PdfArray(new PdfPrimitive[]
        {
            new PdfReference(page0Id),
            new PdfReference(page1Id),
        }));
        pages.Set(PdfName.Count, 2);
        objects.Add(new PdfIndirectObject(pagesId, pages));

        PdfDictionary catalog = new PdfDictionary();
        catalog.Set(PdfName.Type, PdfName.Catalog);
        catalog.Set(PdfName.Pages, new PdfReference(pagesId));
        objects.Add(new PdfIndirectObject(catalogId, catalog));

        PdfDictionary trailer = new PdfDictionary();
        trailer.Set(PdfName.Root, new PdfReference(catalogId));

        using MemoryStream ms = new MemoryStream();
        PdfWriter.Write(ms, objects, trailer);
        return ms.ToArray();
    }

    private static PdfDictionary LengthDict(int length)
    {
        PdfDictionary dict = new PdfDictionary();
        dict.Set(PdfName.Length, length);
        return dict;
    }

    // Each page gets its OWN resources dictionary (a distinct instance) so the
    // shared form is reached through the page's own /XObject entry and is
    // isolable by the per-page copy-on-write.
    private static PdfDictionary BuildPage(PdfObjectId pagesId, PdfArray mediaBox, PdfObjectId contentId, PdfObjectId formId)
    {
        PdfDictionary xobjects = new PdfDictionary();
        xobjects.Set(PdfName.Intern("Fm0"), new PdfReference(formId));
        PdfDictionary resources = new PdfDictionary();
        resources.Set(PdfName.XObject, xobjects);

        PdfDictionary page = new PdfDictionary();
        page.Set(PdfName.Type, PdfName.Page);
        page.Set(PdfName.Parent, new PdfReference(pagesId));
        page.Set(PdfName.MediaBox, mediaBox);
        page.Set(PdfName.Contents, new PdfReference(contentId));
        page.Set(PdfName.Resources, resources);
        return page;
    }
}
