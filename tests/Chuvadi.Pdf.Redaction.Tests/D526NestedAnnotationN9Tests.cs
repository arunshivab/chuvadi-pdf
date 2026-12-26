// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// D-526:
//   P-2/P-3 — a shared form reached through a NESTED form or through an
//     ANNOTATION's appearance was rewritten in place for every placement, so
//     redacting it on one page removed its content from the others too, with no
//     report. The per-page copy-on-write (D-522/D-524) only covered forms a page
//     drew through its OWN /XObject entry. It now also counts and isolates
//     nested and annotation placements, so a page that did not redact the form
//     keeps it; anything still not isolable (inherited resources) is reported.
//   N-9 — a page whose dictionary omits the required /Type /Page was not
//     redacted at all (its content leaked, unreported), because page objects
//     were found by scanning for /Type /Page. Pages are now taken from the same
//     page-tree walk the renderer uses, so such a page is redacted; a requested
//     page that still cannot be mapped is reported in PagesNotRedacted.
//
// Fixtures are built with Chuvadi's own writer (uncompressed), mirroring the
// Checker's N2e/N2j/N2k probes: form F draws SECRETWORD at (52,95), redacted on
// page 0 under a box that covers it; F is also drawn on page 1 (not redacted).
// After redaction page 0 is clean and SECRETWORD must still survive for page 1.
// On d525 it was removed everywhere, so each ContainsBytes(SECRETWORD) assertion
// fails there (verified by reverting the fix).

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

public sealed class D526NestedAnnotationN9Tests
{
    private static readonly byte[] Secret = Encoding.ASCII.GetBytes("SECRETWORD");

    // Covers SECRETWORD at (52,95), size 12: x 52..~122, baseline 95.
    private static readonly RectangleF Box = new RectangleF(40, 85, 220, 30);

    private static readonly byte[] N9ImageSignature = Encoding.ASCII.GetBytes("N9_LEAK_D526");

    [Fact]
    public void NestedSharedForm_RedactingOnePage_KeepsItOnTheOther()
    {
        byte[] fixture = BuildNested();
        PdfFileOracle.Read(fixture).ContainsBytes(Secret).Should().BeTrue("positive control: SECRETWORD in the input");

        byte[] redacted = RedactPage0(fixture);
        using PdfDocument outDoc = PdfDocument.Open(new MemoryStream(redacted));

        RedactionVerifier.Verify(outDoc, new[] { new RedactionRect(0, Box) }).IsClean.Should().BeTrue(
            "the redacted page's region must carry no surviving text");
        PdfFileOracle.Read(redacted).ContainsBytes(Secret).Should().BeTrue(
            "page 2 draws the form through a nesting form and did not redact it, so its content must survive (D-526 P-2)");
    }

    [Fact]
    public void AnnotationOnlySharedForm_RedactingOnePage_KeepsItInTheAnnotation()
    {
        byte[] fixture = BuildAnnotationOnly();
        PdfFileOracle.Read(fixture).ContainsBytes(Secret).Should().BeTrue("positive control: SECRETWORD in the input");

        byte[] redacted = RedactPage0(fixture);
        using PdfDocument outDoc = PdfDocument.Open(new MemoryStream(redacted));

        RedactionVerifier.Verify(outDoc, new[] { new RedactionRect(0, Box) }).IsClean.Should().BeTrue(
            "the redacted page's region must carry no surviving text");
        PdfFileOracle.Read(redacted).ContainsBytes(Secret).Should().BeTrue(
            "page 2 draws the form only through an annotation appearance it did not redact, so it must survive (D-526 P-2)");
    }

    [Fact]
    public void DirectAndAnnotationSharedForm_RedactingOnePage_KeepsBothOnTheOther()
    {
        byte[] fixture = BuildDirectAndAnnotation();
        PdfFileOracle.Read(fixture).ContainsBytes(Secret).Should().BeTrue("positive control: SECRETWORD in the input");

        byte[] redacted = RedactPage0(fixture);
        using PdfDocument outDoc = PdfDocument.Open(new MemoryStream(redacted));

        RedactionVerifier.Verify(outDoc, new[] { new RedactionRect(0, Box) }).IsClean.Should().BeTrue(
            "the redacted page's region must carry no surviving text");

        // Page 1's direct draw was already isolated by D-522; the P-3 defect is
        // that its ANNOTATION's appearance kept the in-place blank. Follow page
        // 1's annotation to the form it ends at and check THAT object's bytes, so
        // the direct draw cannot mask the annotation (whole-file ContainsBytes
        // passes on d525 because the direct copy keeps SECRETWORD).
        int annotFormObject = AnnotationTerminalFormObject(outDoc, 1);
        annotFormObject.Should().BeGreaterThan(0, "page 1's annotation must still reach a form");
        OracleObjectContains(redacted, annotFormObject, Secret).Should().BeTrue(
            "page 2's annotation draws the un-redacted form, so its appearance must keep SECRETWORD (D-526 P-3)");
    }

    // Follows a page's first annotation /AP /N (a form) to the form its /Resources
    // /XObject names, returning that object's number (the form whose content the
    // annotation ultimately shows), or -1.
    private static int AnnotationTerminalFormObject(PdfDocument doc, int pageIndex)
    {
        PdfObjectStore store = doc.Objects;
        if (doc.Pages[pageIndex].Dictionary.TryGetValue(PdfName.Intern("Annots"), out PdfPrimitive? av)
            && store.Resolve(av) is PdfArray annots && annots.Count > 0
            && store.Resolve(annots[0]) is PdfDictionary annot
            && annot.TryGetValue(PdfName.Intern("AP"), out PdfPrimitive? apv)
            && store.Resolve(apv) is PdfDictionary ap
            && ap.TryGetValue(PdfName.Intern("N"), out PdfPrimitive? nv)
            && store.Resolve(nv) is PdfStream apForm
            && apForm.Dictionary.TryGetValue(PdfName.Resources, out PdfPrimitive? rv)
            && store.Resolve(rv) is PdfDictionary apRes
            && apRes.TryGetValue(PdfName.XObject, out PdfPrimitive? xv)
            && store.Resolve(xv) is PdfDictionary xo
            && xo.TryGetValue(PdfName.Intern("Fm"), out PdfPrimitive? fmv)
            && fmv is PdfReference fmRef)
        {
            return fmRef.ObjectId.ObjectNumber;
        }

        return -1;
    }

    private static bool OracleObjectContains(byte[] pdf, int objectNumber, byte[] needle)
    {
        foreach (OracleObject obj in PdfFileOracle.Read(pdf).Objects)
        {
            if (obj.Number == objectNumber && obj.DecodedStream is byte[] bytes && IndexOf(bytes, needle) >= 0)
            {
                return true;
            }
        }

        return false;
    }

    private static int IndexOf(byte[] haystack, byte[] needle)
    {
        for (int i = 0; i + needle.Length <= haystack.Length; i++)
        {
            int j = 0;
            while (j < needle.Length && haystack[i + j] == needle[j])
            {
                j++;
            }

            if (j == needle.Length)
            {
                return i;
            }
        }

        return -1;
    }

    [Fact]
    public void PageWithoutTypePage_IsRedacted()
    {
        byte[] fixture = BuildNoTypeImagePage();
        PdfFileOracle.Read(fixture).ContainsBytes(N9ImageSignature).Should().BeTrue("positive control: image present in the input");

        using PdfDocument doc = PdfDocument.Open(new MemoryStream(fixture));
        using MemoryStream ms = new MemoryStream();
        RedactionReport report = Redactor.ApplyWithReport(ms, doc, new RedactionOptions
        {
            Rectangles = { new RedactionRect(0, new RectangleF(30, 30, 160, 160)) },
        });
        byte[] redacted = ms.ToArray();

        PdfFileOracle.Read(redacted).ContainsBytes(N9ImageSignature).Should().BeFalse(
            "a page the document shows must be redacted even without /Type /Page (D-526 N-9); its image leaked before");
        report.PagesNotRedacted.Should().BeEmpty("the page was found and redacted, not skipped");
    }

    private static byte[] RedactPage0(byte[] fixture)
    {
        using PdfDocument doc = PdfDocument.Open(new MemoryStream(fixture));
        using MemoryStream ms = new MemoryStream();
        Redactor.Apply(ms, doc, new RedactionOptions { Rectangles = { new RedactionRect(0, Box) } });
        return ms.ToArray();
    }

    private static PdfArray PageBox() => new PdfArray(new PdfPrimitive[]
    {
        new PdfInteger(0), new PdfInteger(0), new PdfInteger(612), new PdfInteger(792),
    });

    private static PdfDictionary HelveticaFontResources()
    {
        PdfDictionary font = new PdfDictionary();
        font.Set(PdfName.Type, PdfName.Intern("Font"));
        font.Set(PdfName.Subtype, PdfName.Intern("Type1"));
        font.Set(PdfName.Intern("BaseFont"), PdfName.Intern("Helvetica"));
        PdfDictionary fonts = new PdfDictionary();
        fonts.Set(PdfName.Intern("F1"), font);
        PdfDictionary resources = new PdfDictionary();
        resources.Set(PdfName.Intern("Font"), fonts);
        return resources;
    }

    private static PdfStream FormStream(PdfDictionary resources, string content)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(content);
        PdfDictionary dict = new PdfDictionary();
        dict.Set(PdfName.Type, PdfName.Intern("XObject"));
        dict.Set(PdfName.Subtype, PdfName.Intern("Form"));
        dict.Set(PdfName.Intern("FormType"), 1);
        dict.Set(PdfName.Intern("BBox"), PageBox());
        dict.Set(PdfName.Resources, resources);
        dict.Set(PdfName.Length, bytes.Length);
        return new PdfStream(dict, bytes);
    }

    private static PdfStream ContentStream(string content)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(content);
        PdfDictionary dict = new PdfDictionary();
        dict.Set(PdfName.Length, bytes.Length);
        return new PdfStream(dict, bytes);
    }

    private static PdfDictionary Page(PdfObjectId pagesId, PdfObjectId contentId, PdfDictionary resources)
    {
        PdfDictionary page = new PdfDictionary();
        page.Set(PdfName.Type, PdfName.Page);
        page.Set(PdfName.Parent, new PdfReference(pagesId));
        page.Set(PdfName.MediaBox, PageBox());
        page.Set(PdfName.Contents, new PdfReference(contentId));
        page.Set(PdfName.Resources, resources);
        return page;
    }

    private static PdfDictionary XObjectResources(string name, PdfObjectId formId)
    {
        PdfDictionary xobjects = new PdfDictionary();
        xobjects.Set(PdfName.Intern(name), new PdfReference(formId));
        PdfDictionary resources = new PdfDictionary();
        resources.Set(PdfName.XObject, xobjects);
        return resources;
    }

    private const string SecretForm = "BT /F1 12 Tf 52 95 Td (SECRETWORD) Tj ET";

    // e: outer O (own entry on both pages) draws inner F (the secret).
    private static byte[] BuildNested()
    {
        PdfObjectId catalogId = new PdfObjectId(1, 0);
        PdfObjectId pagesId = new PdfObjectId(2, 0);
        PdfObjectId p0 = new PdfObjectId(3, 0);
        PdfObjectId p1 = new PdfObjectId(4, 0);
        PdfObjectId c0 = new PdfObjectId(5, 0);
        PdfObjectId c1 = new PdfObjectId(6, 0);
        PdfObjectId outer = new PdfObjectId(7, 0);
        PdfObjectId inner = new PdfObjectId(8, 0);

        List<PdfIndirectObject> objects = new List<PdfIndirectObject>
        {
            new PdfIndirectObject(inner, FormStream(HelveticaFontResources(), SecretForm)),
            new PdfIndirectObject(outer, FormStream(XObjectResources("Fi", inner), "/Fi Do")),
            new PdfIndirectObject(c0, ContentStream("/Fo Do")),
            new PdfIndirectObject(c1, ContentStream("/Fo Do")),
            new PdfIndirectObject(p0, Page(pagesId, c0, XObjectResources("Fo", outer))),
            new PdfIndirectObject(p1, Page(pagesId, c1, XObjectResources("Fo", outer))),
        };
        return Assemble(objects, catalogId, pagesId, new[] { p0, p1 });
    }

    // k: page 0 draws F directly (redacted); page 1 draws it ONLY through an
    // annotation appearance.
    private static byte[] BuildAnnotationOnly()
    {
        PdfObjectId catalogId = new PdfObjectId(1, 0);
        PdfObjectId pagesId = new PdfObjectId(2, 0);
        PdfObjectId p0 = new PdfObjectId(3, 0);
        PdfObjectId p1 = new PdfObjectId(4, 0);
        PdfObjectId c0 = new PdfObjectId(5, 0);
        PdfObjectId c1 = new PdfObjectId(6, 0);
        PdfObjectId f = new PdfObjectId(7, 0);
        PdfObjectId ap = new PdfObjectId(8, 0);
        PdfObjectId annot = new PdfObjectId(9, 0);

        PdfDictionary page1 = Page(pagesId, c1, new PdfDictionary());
        page1.Set(PdfName.Intern("Annots"), new PdfArray(new PdfPrimitive[] { new PdfReference(annot) }));

        PdfDictionary apDict = new PdfDictionary();
        apDict.Set(PdfName.Intern("AP"), AppearanceWithN(ap));

        List<PdfIndirectObject> objects = new List<PdfIndirectObject>
        {
            new PdfIndirectObject(f, FormStream(HelveticaFontResources(), SecretForm)),
            new PdfIndirectObject(ap, FormStream(XObjectResources("Fm", f), "/Fm Do")),
            new PdfIndirectObject(annot, SquareAnnot(ap)),
            new PdfIndirectObject(c0, ContentStream("/Fm Do")),
            new PdfIndirectObject(c1, ContentStream(" ")),
            new PdfIndirectObject(p0, Page(pagesId, c0, XObjectResources("Fm", f))),
            new PdfIndirectObject(p1, page1),
        };
        return Assemble(objects, catalogId, pagesId, new[] { p0, p1 });
    }

    // j: page 1 draws F both directly and through an annotation.
    private static byte[] BuildDirectAndAnnotation()
    {
        PdfObjectId catalogId = new PdfObjectId(1, 0);
        PdfObjectId pagesId = new PdfObjectId(2, 0);
        PdfObjectId p0 = new PdfObjectId(3, 0);
        PdfObjectId p1 = new PdfObjectId(4, 0);
        PdfObjectId c0 = new PdfObjectId(5, 0);
        PdfObjectId c1 = new PdfObjectId(6, 0);
        PdfObjectId f = new PdfObjectId(7, 0);
        PdfObjectId ap = new PdfObjectId(8, 0);
        PdfObjectId annot = new PdfObjectId(9, 0);

        PdfDictionary page1 = Page(pagesId, c1, XObjectResources("Fm", f));
        page1.Set(PdfName.Intern("Annots"), new PdfArray(new PdfPrimitive[] { new PdfReference(annot) }));

        List<PdfIndirectObject> objects = new List<PdfIndirectObject>
        {
            new PdfIndirectObject(f, FormStream(HelveticaFontResources(), SecretForm)),
            new PdfIndirectObject(ap, FormStream(XObjectResources("Fm", f), "/Fm Do")),
            new PdfIndirectObject(annot, SquareAnnot(ap)),
            new PdfIndirectObject(c0, ContentStream("/Fm Do")),
            new PdfIndirectObject(c1, ContentStream("/Fm Do")),
            new PdfIndirectObject(p0, Page(pagesId, c0, XObjectResources("Fm", f))),
            new PdfIndirectObject(p1, page1),
        };
        return Assemble(objects, catalogId, pagesId, new[] { p0, p1 });
    }

    private static PdfDictionary AppearanceWithN(PdfObjectId apForm)
    {
        PdfDictionary appearance = new PdfDictionary();
        appearance.Set(PdfName.Intern("N"), new PdfReference(apForm));
        return appearance;
    }

    private static PdfDictionary SquareAnnot(PdfObjectId apForm)
    {
        PdfDictionary annot = new PdfDictionary();
        annot.Set(PdfName.Type, PdfName.Intern("Annot"));
        annot.Set(PdfName.Subtype, PdfName.Intern("Square"));
        annot.Set(PdfName.Intern("Rect"), PageBox());
        annot.Set(PdfName.Intern("F"), 4);
        annot.Set(PdfName.Intern("AP"), AppearanceWithN(apForm));
        return annot;
    }

    // N-9: a page dictionary with NO /Type, drawing an uncompressed image.
    private static byte[] BuildNoTypeImagePage()
    {
        PdfObjectId catalogId = new PdfObjectId(1, 0);
        PdfObjectId pagesId = new PdfObjectId(2, 0);
        PdfObjectId pageId = new PdfObjectId(3, 0);
        PdfObjectId contentId = new PdfObjectId(4, 0);
        PdfObjectId imageId = new PdfObjectId(5, 0);

        byte[] samples = new byte[8 * 8 * 3];
        for (int i = 0; i < samples.Length; i++)
        {
            samples[i] = N9ImageSignature[i % N9ImageSignature.Length];
        }

        PdfDictionary imageDict = new PdfDictionary();
        imageDict.Set(PdfName.Type, PdfName.Intern("XObject"));
        imageDict.Set(PdfName.Subtype, PdfName.Intern("Image"));
        imageDict.Set(PdfName.Intern("Width"), 8);
        imageDict.Set(PdfName.Intern("Height"), 8);
        imageDict.Set(PdfName.Intern("ColorSpace"), PdfName.Intern("DeviceRGB"));
        imageDict.Set(PdfName.Intern("BitsPerComponent"), 8);
        imageDict.Set(PdfName.Length, samples.Length);

        byte[] content = Encoding.ASCII.GetBytes("q 120 0 0 120 40 40 cm /Im Do Q");
        PdfDictionary contentDict = new PdfDictionary();
        contentDict.Set(PdfName.Length, content.Length);

        // Page dictionary WITHOUT /Type.
        PdfDictionary page = new PdfDictionary();
        page.Set(PdfName.Parent, new PdfReference(pagesId));
        page.Set(PdfName.MediaBox, PageBox());
        page.Set(PdfName.Contents, new PdfReference(contentId));
        page.Set(PdfName.Resources, XObjectResources("Im", imageId));

        List<PdfIndirectObject> objects = new List<PdfIndirectObject>
        {
            new PdfIndirectObject(imageId, new PdfStream(imageDict, samples)),
            new PdfIndirectObject(contentId, new PdfStream(contentDict, content)),
            new PdfIndirectObject(pageId, page),
        };
        return Assemble(objects, catalogId, pagesId, new[] { pageId });
    }

    private static byte[] Assemble(
        List<PdfIndirectObject> objects, PdfObjectId catalogId, PdfObjectId pagesId, PdfObjectId[] pageIds)
    {
        PdfPrimitive[] kids = new PdfPrimitive[pageIds.Length];
        for (int i = 0; i < pageIds.Length; i++)
        {
            kids[i] = new PdfReference(pageIds[i]);
        }

        PdfDictionary pages = new PdfDictionary();
        pages.Set(PdfName.Type, PdfName.Pages);
        pages.Set(PdfName.Kids, new PdfArray(kids));
        pages.Set(PdfName.Count, pageIds.Length);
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
