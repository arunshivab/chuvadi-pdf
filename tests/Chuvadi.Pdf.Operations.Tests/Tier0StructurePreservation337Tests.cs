// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.37.0 (D-434, Tier 0 / OPS-03/04) — RotatePages and ReorderPages
//        preserve bookmarks (and form fields), remapping each bookmark's
//        destination to the page's new position instead of dropping the outline.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Forms;
using Chuvadi.Pdf.IO;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Operations.Tests;

public sealed class Tier0StructurePreservation337Tests
{
    [Fact]
    public void RotatePages_KeepsBookmarks_OnTheSamePages()
    {
        using PdfDocument source = PdfDocument.Open(new MemoryStream(ThreePagesWithBookmarks()));
        using MemoryStream output = new MemoryStream();
        PageOperations.RotatePages(output, source, 90);

        using PdfDocument result = PdfDocument.Open(output, leaveOpen: true);
        Dictionary<string, int> dest = OutlineReader.GetOutlines(result).ToDictionary(i => i.Title, i => i.DestinationPageIndex);

        dest.Should().HaveCount(3);
        dest["B0"].Should().Be(0);
        dest["B1"].Should().Be(1);
        dest["B2"].Should().Be(2);
    }

    [Fact]
    public void ReorderPages_RemapsBookmarks_ToTheNewPositions()
    {
        using PdfDocument source = PdfDocument.Open(new MemoryStream(ThreePagesWithBookmarks()));
        using MemoryStream output = new MemoryStream();

        // New order [2,0,1]: source page 0 -> position 1, 1 -> 2, 2 -> 0.
        PageOperations.ReorderPages(output, source, new[] { 2, 0, 1 });

        using PdfDocument result = PdfDocument.Open(output, leaveOpen: true);
        Dictionary<string, int> dest = OutlineReader.GetOutlines(result).ToDictionary(i => i.Title, i => i.DestinationPageIndex);

        dest.Should().HaveCount(3);
        dest["B0"].Should().Be(1, "source page 0 moved to position 1");
        dest["B1"].Should().Be(2, "source page 1 moved to position 2");
        dest["B2"].Should().Be(0, "source page 2 moved to position 0");
    }

    private static byte[] ThreePagesWithBookmarks()
    {
        List<PdfIndirectObject> objects = new List<PdfIndirectObject>();
        PdfObjectId Id(int n) => new PdfObjectId(n, 0);
        PdfReference Ref(int n) => new PdfReference(Id(n));
        PdfDictionary Dict(params (string Key, PdfPrimitive Value)[] entries)
        {
            PdfDictionary d = new PdfDictionary();
            foreach ((string key, PdfPrimitive value) in entries)
            {
                d.Set(PdfName.Intern(key), value);
            }

            return d;
        }

        PdfArray Arr(params PdfPrimitive[] items) => new PdfArray(items);
        PdfString Str(string s) => new PdfString(System.Text.Encoding.ASCII.GetBytes(s));
        PdfArray Box() => Arr(new PdfInteger(0), new PdfInteger(0), new PdfInteger(612), new PdfInteger(792));
        PdfArray Dest(int pageObj) => Arr(Ref(pageObj), PdfName.Intern("Fit"));

        objects.Add(new PdfIndirectObject(Id(1), Dict(("Type", PdfName.Catalog), ("Pages", Ref(2)), ("Outlines", Ref(6)))));
        objects.Add(new PdfIndirectObject(Id(2), Dict(("Type", PdfName.Pages), ("Kids", Arr(Ref(3), Ref(4), Ref(5))), ("Count", new PdfInteger(3)))));
        objects.Add(new PdfIndirectObject(Id(3), Dict(("Type", PdfName.Page), ("Parent", Ref(2)), ("MediaBox", Box()))));
        objects.Add(new PdfIndirectObject(Id(4), Dict(("Type", PdfName.Page), ("Parent", Ref(2)), ("MediaBox", Box()))));
        objects.Add(new PdfIndirectObject(Id(5), Dict(("Type", PdfName.Page), ("Parent", Ref(2)), ("MediaBox", Box()))));

        objects.Add(new PdfIndirectObject(Id(6), Dict(("Type", PdfName.Outlines), ("First", Ref(7)), ("Last", Ref(9)), ("Count", new PdfInteger(3)))));
        objects.Add(new PdfIndirectObject(Id(7), Dict(("Title", Str("B0")), ("Parent", Ref(6)), ("Next", Ref(8)), ("Dest", Dest(3)))));
        objects.Add(new PdfIndirectObject(Id(8), Dict(("Title", Str("B1")), ("Parent", Ref(6)), ("Prev", Ref(7)), ("Next", Ref(9)), ("Dest", Dest(4)))));
        objects.Add(new PdfIndirectObject(Id(9), Dict(("Title", Str("B2")), ("Parent", Ref(6)), ("Prev", Ref(8)), ("Dest", Dest(5)))));

        PdfDictionary trailer = Dict(("Root", Ref(1)), ("Size", new PdfInteger(10)));
        using MemoryStream stream = new MemoryStream();
        PdfWriter.Write(stream, objects, trailer, null);
        return stream.ToArray();
    }
}
