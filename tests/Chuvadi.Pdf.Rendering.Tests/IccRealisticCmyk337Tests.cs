// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ICC.1:2022; PDF 32000-1 §8.6.5.5 (ICCBased)
// PHASE: 3.37.0 — TEST-ONLY realistic CMYK check. Renders before/after PNGs with a
//        real CMYK ICC profile (e.g. ECI "ISO Coated v2") supplied out-of-band.
//        The profile is NEVER committed or bundled. The test skips cleanly when the
//        CHUVADI_ICC_CMYK environment variable is unset or the file is missing
//        (same rule as the HarfBuzz / JPX corpus, D-443). Source and licence are
//        recorded in IccRealisticCmyk-README.md.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Graphics;
using Chuvadi.Pdf.IO;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Rendering.Tests;

public sealed class IccRealisticCmyk337Tests
{
    // CMYK swatches (C, M, Y, K) where a real press profile departs from the naive
    // subtractive formula: paper, pure K, rich black, pure inks, a mixed tone.
    private static readonly double[][] Swatches =
    {
        new[] { 0.0, 0.0, 0.0, 0.0 },
        new[] { 0.0, 0.0, 0.0, 1.0 },
        new[] { 0.75, 0.68, 0.67, 0.90 },
        new[] { 1.0, 0.0, 0.0, 0.0 },
        new[] { 0.0, 1.0, 0.0, 0.0 },
        new[] { 0.10, 0.80, 0.90, 0.0 },
    };

    [Fact]
    public void IsoCoatedV2_BeforeAfter_WhenProvided()
    {
        string? profilePath = Environment.GetEnvironmentVariable("CHUVADI_ICC_CMYK");
        if (string.IsNullOrEmpty(profilePath) || !File.Exists(profilePath))
        {
            return;  // TEST-ONLY corpus absent — skip cleanly (see README).
        }

        byte[] profile = File.ReadAllBytes(profilePath);
        profile.Length.Should().BeGreaterThan(128, "a real ICC profile is supplied");
        Encoding.ASCII.GetString(profile, 16, 4).Should().Be("CMYK", "the profile must be a CMYK device profile");

        byte[] afterPdf = BuildSwatchPdf(profile);
        byte[] beforePdf = BuildSwatchPdf(BareCmykHeader());

        PixelBuffer after = Render(afterPdf, out byte[] afterPng);
        PixelBuffer before = Render(beforePdf, out byte[] beforePng);

        string outDir = Environment.GetEnvironmentVariable("CHUVADI_ICC_OUT")
            ?? System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(profilePath))!;
        Directory.CreateDirectory(outDir);
        File.WriteAllBytes(System.IO.Path.Combine(outDir, "icc-realistic-cmyk-after.png"), afterPng);
        File.WriteAllBytes(System.IO.Path.Combine(outDir, "icc-realistic-cmyk-before.png"), beforePng);

        // The real profile must change the rendered colour versus the math path on
        // at least one swatch, and every ICC pixel must be in range.
        int maxDelta = 0;
        for (int i = 0; i < Swatches.Length; i++)
        {
            int px = 40 + (i * 85) + 20;
            const int py = 140;
            (byte bb, byte bg, byte br, byte _) = before.GetPixelBgra(px, py);
            (byte ab, byte ag, byte ar, byte _) = after.GetPixelBgra(px, py);
            int delta = Math.Abs(ar - br) + Math.Abs(ag - bg) + Math.Abs(ab - bb);
            maxDelta = Math.Max(maxDelta, delta);
        }

        maxDelta.Should().BeGreaterThan(24, "a real CMYK profile shifts colour away from the subtractive math");
    }

    private static PixelBuffer Render(byte[] pdf, out byte[] png)
    {
        using PdfDocument document = PdfDocument.Open(new MemoryStream(pdf), leaveOpen: false);
        PageRasterizer rasterizer = new PageRasterizer(document.Objects, null);
        png = rasterizer.RasterizeToPng(document.Pages[0]);
        return rasterizer.Rasterize(document.Pages[0]);
    }

    private static byte[] BuildSwatchPdf(byte[] iccProfile)
    {
        StringBuilder body = new StringBuilder();
        double x = 40;
        foreach (double[] cmyk in Swatches)
        {
            body.Append("/CS0 cs ")
                .Append(F(cmyk[0])).Append(' ').Append(F(cmyk[1])).Append(' ')
                .Append(F(cmyk[2])).Append(' ').Append(F(cmyk[3])).Append(" scn ")
                .Append(F(x)).Append(" 600 80 140 re f\n");
            x += 85;
        }

        PdfObjectId catalogId = new PdfObjectId(1, 0);
        PdfObjectId pagesId = new PdfObjectId(2, 0);
        PdfObjectId pageId = new PdfObjectId(3, 0);
        PdfObjectId contentId = new PdfObjectId(4, 0);
        PdfObjectId iccId = new PdfObjectId(5, 0);

        PdfDictionary catalog = new PdfDictionary();
        catalog.Set(PdfName.Type, PdfName.Catalog);
        catalog.Set(PdfName.Pages, new PdfReference(pagesId));

        PdfDictionary pages = new PdfDictionary();
        pages.Set(PdfName.Type, PdfName.Pages);
        pages.Set(PdfName.Kids, new PdfArray(new PdfPrimitive[] { new PdfReference(pageId) }));
        pages.Set(PdfName.Count, 1);
        pages.Set(PdfName.MediaBox, new PdfArray(new PdfPrimitive[]
        {
            new PdfInteger(0), new PdfInteger(0), new PdfInteger(612), new PdfInteger(792),
        }));

        PdfDictionary iccDict = new PdfDictionary();
        iccDict.Set(PdfName.Intern("N"), 4);
        iccDict.Set(PdfName.Length, iccProfile.Length);
        PdfStream iccStream = new PdfStream(iccDict, iccProfile);

        PdfArray iccBased = new PdfArray(new PdfPrimitive[]
        {
            PdfName.Intern("ICCBased"), new PdfReference(iccId),
        });
        PdfDictionary colorSpaces = new PdfDictionary();
        colorSpaces.Set(PdfName.Intern("CS0"), iccBased);
        PdfDictionary resources = new PdfDictionary();
        resources.Set(PdfName.Intern("ColorSpace"), colorSpaces);

        PdfDictionary page = new PdfDictionary();
        page.Set(PdfName.Type, PdfName.Page);
        page.Set(PdfName.Parent, new PdfReference(pagesId));
        page.Set(PdfName.Contents, new PdfReference(contentId));
        page.Set(PdfName.Intern("Resources"), resources);

        byte[] content = Encoding.ASCII.GetBytes(body.ToString());
        PdfDictionary contentDict = new PdfDictionary();
        contentDict.Set(PdfName.Length, content.Length);

        List<PdfIndirectObject> objects = new List<PdfIndirectObject>
        {
            new PdfIndirectObject(catalogId, catalog),
            new PdfIndirectObject(pagesId, pages),
            new PdfIndirectObject(pageId, page),
            new PdfIndirectObject(contentId, new PdfStream(contentDict, content)),
            new PdfIndirectObject(iccId, iccStream),
        };

        PdfDictionary trailer = new PdfDictionary();
        trailer.Set(PdfName.Root, new PdfReference(catalogId));

        using MemoryStream ms = new MemoryStream();
        PdfWriter.Write(ms, objects, trailer);
        return ms.ToArray();
    }

    // A bare CMYK ICC header with no transform tags: forces the math fallback, so
    // the "before" render matches pre-ICC behaviour.
    private static byte[] BareCmykHeader()
    {
        byte[] d = new byte[132];
        d[16] = (byte)'C';
        d[17] = (byte)'M';
        d[18] = (byte)'Y';
        d[19] = (byte)'K';
        d[36] = (byte)'a';
        d[37] = (byte)'c';
        d[38] = (byte)'s';
        d[39] = (byte)'p';
        return d;
    }

    private static string F(double v) => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
}
