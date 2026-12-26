// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// D-490 compressor regression.
//   H-12: image recompression decodes samples without applying a /Decode array,
//         so an image carrying /Decode must be left alone rather than recoded
//         into one that drops /Decode and inverts the picture.

using System.Collections.Generic;
using System.IO;
using IoPath = System.IO.Path;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Primitives;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Operations.Tests;

public sealed class D490CompressorDecodeTests
{
    private static readonly string FixtureDir = IoPath.Combine(System.AppContext.BaseDirectory, "fixtures");

    [Fact]
    public void ImageWithDecodeArray_KeepsItsDecodeAfterRecompression()
    {
        // big_decode_rgb8 carries /Decode [1 0 1 0 1 0] (an inversion) and is LARGE
        // enough to exceed the recompression threshold — so the D-490 build DID
        // recompress it, decoding the samples without /Decode and dropping the
        // array (inverting the picture). The small 16x16 fixture was never
        // recompressed, so it kept /Decode on the old build too and did not guard
        // the finding. The H-12 guard now leaves any /Decode image alone.
        byte[] source = File.ReadAllBytes(IoPath.Combine(FixtureDir, "big_decode_rgb8.pdf"));

        using MemoryStream output = new MemoryStream();
        using (PdfDocument document = PdfDocument.Open(new MemoryStream(source), leaveOpen: true))
        {
            PdfCompressor.Compress(document, output, new CompressionOptions { RecompressImages = true });
        }

        PdfStream image = FirstImage(output.ToArray());
        image.Dictionary.TryGetValue(PdfName.Intern("Decode"), out PdfPrimitive? decode).Should().BeTrue(
            "an image carrying /Decode must keep it through recompression (H-12)");
        ((PdfArray)decode!).Count.Should().Be(6, "the /Decode array is preserved unchanged (H-12)");
    }

    private static PdfStream FirstImage(byte[] pdf)
    {
        using PdfDocument document = PdfDocument.Open(new MemoryStream(pdf), leaveOpen: true);
        PdfDictionary? resources = document.Pages[0].Resources;
        resources.Should().NotBeNull();
        resources!.TryGetValue(PdfName.Intern("XObject"), out PdfPrimitive? xv).Should().BeTrue();
        PdfDictionary xobjects = (PdfDictionary)document.Objects.Resolve(xv!);
        foreach (KeyValuePair<PdfName, PdfPrimitive> entry in xobjects)
        {
            if (document.Objects.Resolve(entry.Value) is PdfStream stream
                && stream.Dictionary.GetName(PdfName.Intern("Subtype"))?.Value == "Image")
            {
                return stream;
            }
        }

        throw new Xunit.Sdk.XunitException("no image XObject found");
    }
}
