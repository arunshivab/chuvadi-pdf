// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §14.11.5 (output intents); §8.6.5.5 (ICCBased).
// PHASE: 3.37.0 — #61 cp3. SVG parity: a DeviceCMYK vector fill converts through the
//        document's CMYK output intent (as the raster path does, cp49), not the
//        naive (1-C)(1-K) math. The synthetic profile maps K=0 -> Lab(50,0,0) grey,
//        so a CMYK (0,0,0,0) fill is grey with an output intent and naive white
//        without one. ICCBased /N 4 fills already converted through their profile.

using System;
using System.Collections.Generic;
using System.IO;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.IO;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Svg.Tests;

public sealed class VectorCmykSvg61Tests
{
    [Fact]
    public void DeviceCmykFill_WithOutputIntent_ConvertsThroughProfileInSvg()
    {
        using PdfDocument withIntent = PdfDocument.Open(BuildPdf(outputIntent: true), leaveOpen: true);
        using PdfDocument noIntent = PdfDocument.Open(BuildPdf(outputIntent: false), leaveOpen: true);

        string svgIntent = new SvgRenderer().RenderPage(withIntent, 0);
        string svgNaive = new SvgRenderer().RenderPage(noIntent, 0);

        // The SVG path fill uses rgb(r,g,b). Naive DeviceCMYK (0,0,0,0) is white;
        // the output-intent profile maps K=0 to Lab(50,0,0) mid-grey, so the same
        // fill is no longer white. (The page background is a separate #FFFFFF rect.)
        svgNaive.Should().Contain("fill=\"rgb(255,255,255)\"", "DeviceCMYK white with no output intent stays naive white");
        svgIntent.Should().NotContain("fill=\"rgb(255,255,255)\"", "the output intent shifts CMYK white to grey");
        svgIntent.Should().NotBe(svgNaive);
    }

    private static MemoryStream BuildPdf(bool outputIntent)
    {
        byte[] content = System.Text.Encoding.ASCII.GetBytes("0 0 0 0 k 10 10 80 80 re f\n");

        PdfDictionary cat = new PdfDictionary();
        cat.Set(PdfName.Type, PdfName.Catalog);
        cat.Set(PdfName.Pages, new PdfReference(new PdfObjectId(2, 0)));

        PdfDictionary pages = new PdfDictionary();
        pages.Set(PdfName.Type, PdfName.Pages);
        pages.Set(PdfName.Kids, new PdfArray(new PdfPrimitive[] { new PdfReference(new PdfObjectId(3, 0)) }));
        pages.Set(PdfName.Count, 1);

        PdfDictionary page = new PdfDictionary();
        page.Set(PdfName.Type, PdfName.Page);
        page.Set(PdfName.Parent, new PdfReference(new PdfObjectId(2, 0)));
        page.Set(PdfName.Intern("MediaBox"), new PdfArray(new PdfPrimitive[]
        {
            new PdfInteger(0), new PdfInteger(0), new PdfInteger(100), new PdfInteger(100),
        }));
        page.Set(PdfName.Resources, new PdfDictionary());
        page.Set(PdfName.Contents, new PdfReference(new PdfObjectId(4, 0)));

        PdfDictionary contentDict = new PdfDictionary();
        contentDict.Set(PdfName.Length, content.Length);

        List<PdfIndirectObject> objects = new List<PdfIndirectObject>
        {
            new PdfIndirectObject(new PdfObjectId(1, 0), cat),
            new PdfIndirectObject(new PdfObjectId(2, 0), pages),
            new PdfIndirectObject(new PdfObjectId(3, 0), page),
            new PdfIndirectObject(new PdfObjectId(4, 0), new PdfStream(contentDict, content)),
        };

        if (outputIntent)
        {
            byte[] profile = BuildCmykLutProfile();
            PdfDictionary iccDict = new PdfDictionary();
            iccDict.Set(PdfName.Intern("N"), 4);
            iccDict.Set(PdfName.Length, profile.Length);
            objects.Add(new PdfIndirectObject(new PdfObjectId(6, 0), new PdfStream(iccDict, profile)));

            PdfDictionary intent = new PdfDictionary();
            intent.Set(PdfName.Type, PdfName.Intern("OutputIntent"));
            intent.Set(PdfName.Intern("S"), PdfName.Intern("GTS_PDFA1"));
            intent.Set(PdfName.Intern("DestOutputProfile"), new PdfReference(new PdfObjectId(6, 0)));
            cat.Set(PdfName.Intern("OutputIntents"), new PdfArray(new PdfPrimitive[] { intent }));
        }

        PdfDictionary trailer = new PdfDictionary();
        trailer.Set(PdfName.Root, new PdfReference(new PdfObjectId(1, 0)));

        MemoryStream ms = new MemoryStream();
        PdfWriter.Write(ms, objects, trailer);
        ms.Position = 0;
        return ms;
    }

    // A minimal CMYK->Lab profile (mft2 A2B0): the node depends only on the K bit —
    // K=0 -> Lab(50,0,0) grey, K=1 -> Lab(0,0,0) black. Identity tables and matrix.
    private static byte[] BuildCmykLutProfile()
    {
        const int header = 128;
        const int tagCount = 1;
        int bodyStart = header + 4 + (tagCount * 12);
        bodyStart = (bodyStart + 3) & ~3;

        const int inputChannels = 4;
        const int outputChannels = 3;
        const int grid = 2;
        const int entries = 2;
        int nodes = 1 << inputChannels;

        int matrixOff = bodyStart + 12;
        int inTableOff = bodyStart + 52;
        int inTableBytes = inputChannels * entries * 2;
        int clutOff = inTableOff + inTableBytes;
        int clutBytes = nodes * outputChannels * 2;
        int outTableOff = clutOff + clutBytes;
        int outTableBytes = outputChannels * entries * 2;
        int bodyEnd = outTableOff + outTableBytes;

        byte[] d = new byte[bodyEnd];

        WriteAscii(d, 16, "CMYK");
        WriteAscii(d, 20, "Lab ");
        WriteAscii(d, 36, "acsp");

        WriteU32(d, header, tagCount);
        WriteAscii(d, header + 4, "A2B0");
        WriteU32(d, header + 8, bodyStart);
        WriteU32(d, header + 12, bodyEnd - bodyStart);

        WriteAscii(d, bodyStart, "mft2");
        d[bodyStart + 8] = inputChannels;
        d[bodyStart + 9] = outputChannels;
        d[bodyStart + 10] = grid;

        for (int k = 0; k < 9; k++)
        {
            WriteU32(d, matrixOff + (k * 4), k % 4 == 0 ? 0x00010000 : 0);
        }

        WriteU16(d, bodyStart + 48, entries);
        WriteU16(d, bodyStart + 50, entries);

        for (int c = 0; c < inputChannels; c++)
        {
            int baseOff = inTableOff + (c * entries * 2);
            WriteU16(d, baseOff, 0);
            WriteU16(d, baseOff + 2, 65535);
        }

        (int L, int A, int B) black = LegacyLab(0.0, 0.0, 0.0);
        (int L, int A, int B) greyLab = LegacyLab(50.0, 0.0, 0.0);
        for (int node = 0; node < nodes; node++)
        {
            bool kOn = (node & 1) == 1;
            (int L, int A, int B) lab = kOn ? black : greyLab;
            int off = clutOff + (node * outputChannels * 2);
            WriteU16(d, off, lab.L);
            WriteU16(d, off + 2, lab.A);
            WriteU16(d, off + 4, lab.B);
        }

        for (int c = 0; c < outputChannels; c++)
        {
            int baseOff = outTableOff + (c * entries * 2);
            WriteU16(d, baseOff, 0);
            WriteU16(d, baseOff + 2, 65535);
        }

        return d;
    }

    private static (int L, int A, int B) LegacyLab(double l, double a, double b)
    {
        int el = Math.Clamp((int)Math.Round(l * 65280.0 / 100.0), 0, 65535);
        int ea = Math.Clamp((int)Math.Round((a + 128.0) * 256.0), 0, 65535);
        int eb = Math.Clamp((int)Math.Round((b + 128.0) * 256.0), 0, 65535);
        return (el, ea, eb);
    }

    private static void WriteAscii(byte[] d, int off, string s)
    {
        for (int i = 0; i < s.Length; i++)
        {
            d[off + i] = (byte)s[i];
        }
    }

    private static void WriteU32(byte[] d, int off, long v)
    {
        d[off] = (byte)(v >> 24);
        d[off + 1] = (byte)(v >> 16);
        d[off + 2] = (byte)(v >> 8);
        d[off + 3] = (byte)v;
    }

    private static void WriteU16(byte[] d, int off, int v)
    {
        d[off] = (byte)(v >> 8);
        d[off + 1] = (byte)v;
    }
}
