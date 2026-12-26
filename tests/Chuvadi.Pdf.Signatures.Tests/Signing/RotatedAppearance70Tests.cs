// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.37.0 — D-453 / #70 R-A. A visible signature on a /Rotate page is
//        counter-rotated through the appearance form /Matrix so its text reads
//        upright, with the content box swapped for 90/270. /Rotate 0 keeps the
//        historical appearance (no /Matrix), so unrotated pages are unaffected.

using System.Collections.Generic;
using System.IO;
using System.Text;
using Chuvadi.Cryptography.PathValidation;
using Chuvadi.Cryptography.Signing;
using Chuvadi.Cryptography.X509;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;
using Chuvadi.Pdf.Signatures.Signing;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Signatures.Tests.Signing;

public sealed class RotatedAppearance70Tests
{
    // Rect 72..320 × 600..680 → 248 wide, 80 tall.
    private static readonly double[] Rect = { 72.0, 600.0, 320.0, 680.0 };
    private const double RectW = 248.0;
    private const double RectH = 80.0;

    [Fact]
    public void Unrotated_HasNoMatrix_AndRectSizedBox()
    {
        PdfStream n = SignRotated(0);

        n.Dictionary.ContainsKey(PdfName.Intern("Matrix")).Should().BeFalse();
        BBox(n).Should().Equal(0.0, 0.0, RectW, RectH);
    }

    [Theory]
    [InlineData(180, -1.0, 0.0, 0.0, -1.0, RectW, RectH, RectW, RectH)]
    [InlineData(90, 0.0, 1.0, -1.0, 0.0, RectW, 0.0, RectH, RectW)]
    [InlineData(270, 0.0, -1.0, 1.0, 0.0, 0.0, RectH, RectH, RectW)]
    public void Rotated_CounterRotatesAppearance(
        int rotate, double a, double b, double c, double d, double e, double f, double bw, double bh)
    {
        PdfStream n = SignRotated(rotate);

        double[] matrix = Matrix(n);
        matrix.Should().Equal(a, b, c, d, e, f);
        BBox(n).Should().Equal(0.0, 0.0, bw, bh);
    }

    private static PdfStream SignRotated(int rotate)
    {
        (ISigner signer, X509Certificate _, TrustStore _) = Phase126OperationsTests.MakeFixture();
        SignatureAppearance ap = new SignatureAppearance
        {
            PageIndex = 0,
            Rectangle = Rect,
            Text = "Digitally signed by Dr. Arun Shiva",
        };
        byte[] signed = PdfSigner.Sign(
            PdfDocument.Open(new MemoryStream(BuildRotatedPage(rotate)), leaveOpen: false),
            signer,
            new PdfSigningOptions { Appearance = ap });

        PdfDocument doc = PdfDocument.Open(new MemoryStream(signed), leaveOpen: false);
        PdfObjectStore store = doc.Objects;
        PdfArray annots = store.ResolveAs<PdfArray>(doc.Pages[0].Dictionary[PdfName.Intern("Annots")])!;
        PdfDictionary widget = store.ResolveAs<PdfDictionary>(annots[0])!;
        PdfDictionary apDict = store.ResolveAs<PdfDictionary>(widget[PdfName.Intern("AP")])!;
        return (PdfStream)store.Resolve(apDict[PdfName.Intern("N")]);
    }

    private static double[] BBox(PdfStream n) => Reals((PdfArray)n.Dictionary[PdfName.Intern("BBox")]);

    private static double[] Matrix(PdfStream n) => Reals((PdfArray)n.Dictionary[PdfName.Intern("Matrix")]);

    private static double[] Reals(PdfArray a)
    {
        double[] values = new double[a.Count];
        for (int i = 0; i < a.Count; i++)
        {
            values[i] = ((PdfReal)a[i]).Value;
        }

        return values;
    }

    private static byte[] BuildRotatedPage(int rotate)
    {
        byte[] content = Encoding.ASCII.GetBytes("BT /F1 18 Tf 72 740 Td (Body) Tj ET\n");
        PdfDictionary cat = new PdfDictionary();
        cat.Set(PdfName.Type, PdfName.Catalog);
        cat.Set(PdfName.Pages, new PdfReference(new PdfObjectId(2, 0)));

        PdfDictionary pages = new PdfDictionary();
        pages.Set(PdfName.Type, PdfName.Intern("Pages"));
        pages.Set(PdfName.Kids, new PdfArray(new PdfPrimitive[] { new PdfReference(new PdfObjectId(3, 0)) }));
        pages.Set(PdfName.Count, 1);

        PdfDictionary fonts = new PdfDictionary();
        fonts.Set(PdfName.Intern("F1"), new PdfReference(new PdfObjectId(5, 0)));
        PdfDictionary res = new PdfDictionary();
        res.Set(PdfName.Intern("Font"), fonts);

        PdfDictionary page = new PdfDictionary();
        page.Set(PdfName.Type, PdfName.Page);
        page.Set(PdfName.Parent, new PdfReference(new PdfObjectId(2, 0)));
        page.Set(PdfName.Intern("MediaBox"), new PdfArray(new PdfPrimitive[]
        {
            new PdfInteger(0), new PdfInteger(0), new PdfInteger(612), new PdfInteger(792),
        }));
        page.Set(PdfName.Intern("Rotate"), rotate);
        page.Set(PdfName.Intern("Resources"), res);
        page.Set(PdfName.Contents, new PdfReference(new PdfObjectId(4, 0)));

        PdfDictionary contentDict = new PdfDictionary();
        contentDict.Set(PdfName.Length, content.Length);

        PdfDictionary font = new PdfDictionary();
        font.Set(PdfName.Type, PdfName.Intern("Font"));
        font.Set(PdfName.Intern("Subtype"), PdfName.Intern("Type1"));
        font.Set(PdfName.Intern("BaseFont"), PdfName.Intern("Helvetica"));

        List<PdfIndirectObject> objects = new List<PdfIndirectObject>
        {
            new PdfIndirectObject(new PdfObjectId(1, 0), cat),
            new PdfIndirectObject(new PdfObjectId(2, 0), pages),
            new PdfIndirectObject(new PdfObjectId(3, 0), page),
            new PdfIndirectObject(new PdfObjectId(4, 0), new PdfStream(contentDict, content)),
            new PdfIndirectObject(new PdfObjectId(5, 0), font),
        };

        PdfDictionary trailer = new PdfDictionary();
        trailer.Set(PdfName.Root, new PdfReference(new PdfObjectId(1, 0)));

        using MemoryStream ms = new MemoryStream();
        Chuvadi.Pdf.IO.PdfWriter.Write(ms, objects, trailer);
        return ms.ToArray();
    }
}
