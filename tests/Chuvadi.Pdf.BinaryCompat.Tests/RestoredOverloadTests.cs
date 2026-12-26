// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// D-535 (P-1): the 43 public signatures that existed in 3.36.0 were restored as
// binary-compatibility overloads after 3.37.0 added trailing parameters to them.
// These tests pin every restored signature (so a future edit that drops one is
// caught by `dotnet test`, not only by the release-time SDK package validation)
// and functionally invoke a representative set to prove the forwarders work.

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using Chuvadi.Pdf.Annotations;
using Chuvadi.Pdf.Content;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Forms;
using Chuvadi.Pdf.Graphics;
using Chuvadi.Pdf.IO;
using Chuvadi.Pdf.Images;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Operations;
using Chuvadi.Pdf.PdfA;
using Chuvadi.Pdf.Primitives;
using Chuvadi.Pdf.Watermark;
using Chuvadi.Pdf.Xfa.Model;
using Chuvadi.Pdf.Xfa.Scripting;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.BinaryCompat.Tests;

public sealed class RestoredOverloadTests
{
    private const BindingFlags Flags = BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance;

    private static readonly (Type Type, string Name, Type[] Params)[] Restored =
    {
        (typeof(AnnotationWriter), "Add", new[] { typeof(Stream), typeof(PdfDocument), typeof(IEnumerable<PdfAnnotation>) }),
        (typeof(PdfShading), "Parse", new[] { typeof(PdfPrimitive), typeof(PdfObjectStore) }),
        (typeof(OptionalContentWriter), "SetVisibility", new[] { typeof(Stream), typeof(PdfDocument), typeof(IReadOnlyDictionary<string, bool>) }),
        (typeof(PdfDocument), "Save", new[] { typeof(Stream), typeof(EncryptionOptions) }),
        (typeof(PdfWriter), "WriteLinearized", new[] { typeof(Stream), typeof(IEnumerable<PdfIndirectObject>), typeof(PdfDictionary) }),
        (typeof(PdfRepairer), "Repair", new[] { typeof(Stream), typeof(Stream) }),
        (typeof(FormFiller), "Fill", new[] { typeof(Stream), typeof(PdfDocument), typeof(IReadOnlyDictionary<string, IReadOnlyList<string>>), typeof(FormFillOptions) }),
        (typeof(PdfAWriter), "Write", new[] { typeof(Stream), typeof(PdfDocument), typeof(PdfAOptions) }),
        (typeof(PdfWorkScope), "Enter", new[] { typeof(PdfLimits), typeof(CancellationToken) }),
        (typeof(Chuvadi.Pdf.Rendering.DisplayList.DisplayListBuilder), "Build", new[] { typeof(PdfDocument), typeof(int), typeof(OptionalContentVisibility), typeof(AnnotationMode), typeof(bool) }),
        (typeof(Chuvadi.Pdf.Rendering.Raster.DisplayListBuilder), "Build", new[] { typeof(PdfPage), typeof(PdfObjectStore), typeof(OptionalContentVisibility), typeof(AnnotationMode), typeof(double), typeof(bool), typeof(bool) }),
        (typeof(XfaScriptRunner), "RunValidate", new[] { typeof(XfaNode), typeof(XfaScriptHost) }),
        (typeof(XfaScriptRunner), "RunCalculate", new[] { typeof(XfaNode), typeof(XfaScriptHost) }),
        (typeof(XfaScriptRunner), "RunInitialize", new[] { typeof(XfaNode), typeof(XfaScriptHost) }),
        (typeof(AnnotationFlattener), "Flatten", new[] { typeof(Stream), typeof(PdfDocument), typeof(AnnotationFlattenOptions) }),
        (typeof(DocumentInfo), "Apply", new[] { typeof(Stream), typeof(PdfDocument), typeof(string), typeof(string), typeof(string), typeof(string) }),
        (typeof(HeaderFooter), "Apply", new[] { typeof(Stream), typeof(PdfDocument), typeof(HeaderFooterOptions) }),
        (typeof(Imposition), "Booklet", new[] { typeof(Stream), typeof(PdfDocument), typeof(BookletOptions), typeof(EncryptionOptions) }),
        (typeof(Imposition), "NUp", new[] { typeof(Stream), typeof(PdfDocument), typeof(NUpOptions), typeof(EncryptionOptions) }),
        (typeof(OutlineWriter), "Apply", new[] { typeof(Stream), typeof(PdfDocument), typeof(IReadOnlyList<OutlineEntry>) }),
        (typeof(PageComposer), "Write", new[] { typeof(Stream), typeof(EncryptionOptions) }),
        (typeof(PageCropper), "Crop", new[] { typeof(Stream), typeof(PdfDocument), typeof(IReadOnlyList<PageCrop>) }),
        (typeof(PageOperations), "Assemble", new[] { typeof(Stream), typeof(IReadOnlyList<PageSelector>) }),
        (typeof(PageOperations), "DeletePages", new[] { typeof(Stream), typeof(PdfDocument), typeof(IEnumerable<int>) }),
        (typeof(PageOperations), "ExtractPages", new[] { typeof(Stream), typeof(PdfDocument), typeof(int), typeof(int) }),
        (typeof(PageOperations), "Merge", new[] { typeof(Stream), typeof(IReadOnlyList<PdfDocument>), typeof(MergeOptions) }),
        (typeof(PageOperations), "ReorderPages", new[] { typeof(Stream), typeof(PdfDocument), typeof(IReadOnlyList<int>) }),
        (typeof(PageOperations), "RotatePages", new[] { typeof(Stream), typeof(PdfDocument), typeof(int), typeof(IEnumerable<int>) }),
        (typeof(PageOperations), "SplitPages", new[] { typeof(PdfDocument) }),
        (typeof(PageOverlay), "Apply", new[] { typeof(Stream), typeof(PdfDocument), typeof(IEnumerable<int>), typeof(ColorF?), typeof(float) }),
        (typeof(PageStamper), "Place", new[] { typeof(Stream), typeof(PdfDocument), typeof(int), typeof(PdfDocument), typeof(int), typeof(Transform), typeof(StampPlacement) }),
        (typeof(PageStamper), "Place", new[] { typeof(Stream), typeof(PdfDocument), typeof(IReadOnlyList<int>), typeof(PdfDocument), typeof(int), typeof(Transform), typeof(StampPlacement) }),
        (typeof(PageStamper), "PlaceMany", new[] { typeof(Stream), typeof(PdfDocument), typeof(IReadOnlyList<StampRequest>) }),
        (typeof(PageStamper), "PlaceOnAll", new[] { typeof(Stream), typeof(PdfDocument), typeof(PdfDocument), typeof(int), typeof(Transform), typeof(StampPlacement) }),
        (typeof(PageStamper), "RemoveStamp", new[] { typeof(Stream), typeof(PdfDocument), typeof(int), typeof(string) }),
        (typeof(PageStamper), "ReplaceStamp", new[] { typeof(Stream), typeof(PdfDocument), typeof(int), typeof(string), typeof(PdfDocument), typeof(int), typeof(Transform), typeof(StampPlacement) }),
        (typeof(StampPipeline), "Write", new[] { typeof(Stream), typeof(EncryptionOptions) }),
        (typeof(TextStamper), "Apply", new[] { typeof(Stream), typeof(PdfDocument), typeof(IEnumerable<int>), typeof(string), typeof(StampAnchor), typeof(double), typeof(double), typeof(double), typeof(ColorF), typeof(string), typeof(DateTimeOffset?), typeof(byte[]) }),
        (typeof(TextStamper), "Apply", new[] { typeof(Stream), typeof(PdfDocument), typeof(IEnumerable<int>), typeof(string), typeof(StampAnchor), typeof(double), typeof(double), typeof(double), typeof(ColorF), typeof(StampNumbering), typeof(string), typeof(DateTimeOffset?), typeof(byte[]) }),
        (typeof(PdfSanitizer), "Sanitize", new[] { typeof(PdfDocument), typeof(Stream), typeof(SanitizeOptions) }),
        (typeof(StandardFontEmbedder), "Embed", new[] { typeof(PdfDocument), typeof(Stream), typeof(StandardFontEmbedOptions) }),
        (typeof(WatermarkStamper), "ApplyImage", new[] { typeof(Stream), typeof(PdfDocument), typeof(ImageFrame), typeof(ImageWatermarkOptions) }),
        (typeof(WatermarkStamper), "ApplyText", new[] { typeof(Stream), typeof(PdfDocument), typeof(TextWatermarkOptions) }),

        // D-737: the 3.37.0 image work (folded in from the GIF checkpoints) added
        // optional limits/onWarning parameters to the pre-existing public
        // PngDecoder.Decode methods, which changed their compiled signatures; the
        // original one-argument tokens are restored as forwarders.
        (typeof(PngDecoder), "Decode", new[] { typeof(byte[]) }),
        (typeof(PngDecoder), "Decode", new[] { typeof(Stream) }),
    };

    [Fact]
    public void All43RestoredOverloads_ExistAsPublicMethods()
    {
        List<string> missing = new List<string>();
        foreach ((Type type, string name, Type[] ps) in Restored)
        {
            MethodInfo? m = type.GetMethod(name, Flags, binder: null, types: ps, modifiers: null);
            if (m is null || !m.IsPublic)
            {
                missing.Add($"{type.FullName}.{name}({string.Join(", ", Array.ConvertAll(ps, p => p.Name))})");
            }
        }

        Restored.Length.Should().Be(45, "43 D-535 signatures plus the 2 PngDecoder.Decode tokens restored when the image work folded into 3.37.0 (D-737)");
        missing.Should().BeEmpty("every restored 3.36.0 overload must stay present for binary compatibility");
    }

    [Fact]
    public void RepresentativeRestoredOverloads_ForwardAndRun()
    {
        // Genuine invocations of a representative set, proving the forwarders
        // dispatch to the 3.37.0 methods and behave, not just that they exist.
        using PdfDocument doc = OnePagePdf();

        using (PdfWorkScope scope = PdfWorkScope.Enter(null, CancellationToken.None))
        {
            scope.Should().NotBeNull();
        }

        using MemoryStream saved = new MemoryStream();
        doc.Save(saved, null);                       // restored Save(Stream, EncryptionOptions?)
        saved.Length.Should().BeGreaterThan(0);

        using MemoryStream info = new MemoryStream();
        DocumentInfo.Apply(info, doc, null, null, null, null); // restored 6-arg Apply
        info.Length.Should().BeGreaterThan(0);

        List<MemoryStream> parts = PageOperations.SplitPages(doc); // restored SplitPages(PdfDocument)
        parts.Should().NotBeNull();
        parts.Count.Should().BeGreaterThan(0);
        foreach (MemoryStream part in parts)
        {
            part.Dispose();
        }
    }

    private static PdfDocument OnePagePdf()
    {
        string[] bodies =
        {
            "<</Type/Catalog/Pages 2 0 R>>",
            "<</Type/Pages/Kids[3 0 R]/Count 1>>",
            "<</Type/Page/Parent 2 0 R/MediaBox[0 0 200 200]/Contents 4 0 R>>",
            "<</Length 24>>\nstream\n0 0 1 1 re f\n0 0 1 1 re f\nendstream",
        };
        System.Text.StringBuilder sb = new System.Text.StringBuilder("%PDF-1.7\n");
        List<int> offs = new List<int>();
        for (int i = 0; i < bodies.Length; i++)
        {
            offs.Add(sb.Length);
            sb.Append(i + 1).Append(" 0 obj\n").Append(bodies[i]).Append("\nendobj\n");
        }

        int xref = sb.Length;
        sb.Append("xref\n0 ").Append(bodies.Length + 1).Append("\n0000000000 65535 f \n");
        foreach (int off in offs)
        {
            sb.Append(off.ToString("D10", System.Globalization.CultureInfo.InvariantCulture)).Append(" 00000 n \n");
        }

        sb.Append("trailer\n<</Size ").Append(bodies.Length + 1).Append("/Root 1 0 R>>\nstartxref\n").Append(xref).Append("\n%%EOF\n");
        return PdfDocument.Open(new MemoryStream(System.Text.Encoding.Latin1.GetBytes(sb.ToString())));
    }
}
