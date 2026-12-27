// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ISO 32000-1:2008 Annex F — Linearized PDF
// PHASE: 3.37.0 (D-520) — clean-room linearized writer
//
// In-process checks of the Annex F layout the linearized writer produces:
// the parameter dictionary, the two cross-reference sections, page object
// numbering against the page offset hint table, the shared objects section
// and its hint table, the outline hint table, fail-closed refusals, and that
// no value or stream byte is changed.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.IO.Tests;

public sealed class LinearizedWriterAnnexFTests
{
    // ── Layout ────────────────────────────────────────────────────────────

    [Fact]
    public void ParameterDictionary_IsFirstObject_AndMatchesTheFile()
    {
        LinFile f = LinFile.Write(LinDocs.SharedFont(4));

        f.FirstObjectOffset.Should().Be(15, "the parameter dictionary follows the 15-byte header (F.3.3)");
        f.Param("L").Should().Be(f.Bytes.Length, "/L is the file length");
        f.Param("N").Should().Be(4, "/N is the page count");
        f.ObjectBody((int)f.Param("O")).Should().Contain("/Type /Page", "/O is the first page's page object");
        f.Param("E").Should().Be(f.HintOffset, "the first page section ends where the hint stream starts");
        f.ObjectBody(f.HintNumber).Should().Contain("/S ", "the primary hint stream carries /S");
    }

    [Fact]
    public void CrossReferenceSections_FollowAnnexF()
    {
        LinFile f = LinFile.Write(LinDocs.SharedFont(3));

        // First-page xref: one subsection starting at the parameter dictionary.
        string first = f.Text.Substring((int)f.FirstXrefOffset, 40);
        first.Should().StartWith("xref\n" + f.LinNumber.ToString(CultureInfo.InvariantCulture) + " ");

        // The final startxref points at the first-page xref.
        f.Text.Should().EndWith("startxref\n" + f.FirstXrefOffset.ToString(CultureInfo.InvariantCulture) + "\n%%EOF\n");

        // The first-page trailer's /Prev points at the main xref, which starts at 0.
        long prev = long.Parse(Regex.Match(f.Text, @"/Prev (\d+)").Groups[1].Value, CultureInfo.InvariantCulture);
        f.Text.Substring((int)prev).Should().StartWith("xref\n0 ");

        // /T is the end-of-line just before entry 0 of the main table.
        long t = f.Param("T");
        f.Bytes[t].Should().Be((byte)'\n');
        f.Text.Substring((int)t + 1, 18).Should().EndWith(" 65535 f");
    }

    [Fact]
    public void PageObjects_AreNumberedConsecutively_AsThePageHintsSay()
    {
        LinFile f = LinFile.Write(LinDocs.SharedSection());
        List<PageHintEntry> hints = PageHintTable.Decode(f.HintBody, (int)f.Param("N"), out PageOffsetHintHeader? header);
        header.Should().NotBeNull();

        // Page 1 starts at /O; later pages start at object 1 and follow on.
        int next = (int)f.Param("O");
        long location = header!.FirstPageObjectLocation;
        for (int k = 0; k < hints.Count; k++)
        {
            if (k == 1)
            {
                next = 1;
                location = f.ObjectOffsets[1] - f.HintLength;
            }

            f.ObjectBody(next).Should().Contain("/Type /Page", $"page {k + 1} begins with its page object");
            long expected = f.ObjectOffsets[next] > f.HintOffset ? f.ObjectOffsets[next] - f.HintLength : f.ObjectOffsets[next];
            location.Should().Be(expected, $"page {k + 1} starts where the hints place it");
            location += hints[k].LengthInBytes;
            next += hints[k].ObjectCount;
        }
    }

    [Fact]
    public void ObjectSharedByLaterPagesOnly_GoesToTheSharedSection()
    {
        LinFile f = LinFile.Write(LinDocs.SharedSection());
        List<SharedObjectGroupEntry> groups = PageHintTable.DecodeShared(f.HintBody, f.HintS, out SharedObjectHintHeader? sh);
        sh.Should().NotBeNull();

        int firstShared = (int)sh!.FirstSharedObjectNumber;
        firstShared.Should().BeGreaterThan(0, "the font used only by pages 2-5 is a shared-section object");
        f.ObjectBody(firstShared).Should().Contain("/Type /Font");
        groups.Count.Should().BeGreaterThan((int)sh.FirstPageEntryCount);

        List<PageHintEntry> pages = PageHintTable.Decode(f.HintBody, (int)f.Param("N"));
        pages[0].SharedObjectIdentifiers.Should().BeEmpty();
        for (int k = 1; k < pages.Count; k++)
        {
            pages[k].SharedObjectIdentifiers.Should().Contain((int)sh.FirstPageEntryCount,
                $"page {k + 1} uses the first shared-section object");
        }
    }

    [Fact]
    public void InheritedAttributes_AreMadeExplicit_AndTheCallersObjectsAreUntouched()
    {
        (List<PdfIndirectObject> objects, PdfDictionary trailer) = LinDocs.NestedInherited();
        string before = Describe(objects);

        LinFile f = LinFile.Write((objects, trailer));

        Describe(objects).Should().Be(before, "the writer works on copies");
        f.Param("N").Should().Be(4);
        foreach (KeyValuePair<int, long> kvp in f.ObjectOffsets)
        {
            string body = f.ObjectBody(kvp.Key);
            if (body.Contains("/Type /Page", StringComparison.Ordinal) && !body.Contains("/Type /Pages", StringComparison.Ordinal))
            {
                body.Should().Contain("/Resources").And.Contain("/MediaBox");
            }

            if (body.Contains("/Type /Pages", StringComparison.Ordinal))
            {
                body.Should().NotContain("/Resources").And.NotContain("/MediaBox");
            }
        }
    }

    [Fact]
    public void ReferenceToAMissingObject_IsKeptAsAFreeEntry()
    {
        LinFile f = LinFile.Write(LinDocs.Dangling());

        Match m = Regex.Match(f.Text, @"/ExtGState (\d+) 0 R");
        m.Success.Should().BeTrue("the reference is kept, renumbered");
        int n = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        f.ObjectOffsets.Should().NotContainKey(n, "no object is invented for it");

        long prev = long.Parse(Regex.Match(f.Text, @"/Prev (\d+)").Groups[1].Value, CultureInfo.InvariantCulture);
        int entryStart = (int)prev + f.Text.Substring((int)prev).IndexOf('\n', 5) + 1 + (20 * n);
        f.Text.Substring(entryStart, 18).Should().EndWith(" f", "its xref entry is free, so it still resolves to null");
    }

    [Fact]
    public void StreamBytesAndValues_AreWrittenUnchanged()
    {
        (List<PdfIndirectObject> objects, PdfDictionary trailer) = LinDocs.SharedFont(5);
        LinFile f = LinFile.Write((objects, trailer));

        foreach (PdfIndirectObject o in objects)
        {
            if (o.Value is PdfStream s)
            {
                f.Text.Should().Contain("stream\n" + Encoding.Latin1.GetString(s.RawBytes) + "\nendstream");
            }
        }

        using MemoryStream ms = new MemoryStream(f.Bytes);
        using PdfDocument doc = PdfDocument.Open(ms, leaveOpen: true);
        doc.PageCount.Should().Be(5);
        doc.IsLinearized.Should().BeTrue();
    }

    [Fact]
    public void OutlinesShownAtOpen_AreInTheFirstPageSection_WithAnOutlineHintTable()
    {
        LinFile f = LinFile.Write(LinDocs.Outlines(useOutlines: true));

        Match o = Regex.Match(f.ObjectBody(f.HintNumber), @"/O (\d+)");
        o.Success.Should().BeTrue("the hint stream names its outline hint table");
        (uint first, uint location, uint count, uint length)? table =
            PageHintTable.DecodeGeneric(f.HintBody, int.Parse(o.Groups[1].Value, CultureInfo.InvariantCulture));
        table.Should().NotBeNull();
        f.ObjectBody((int)table!.Value.first).Should().Contain("/Type /Outlines");
        table.Value.location.Should().BeLessThan((uint)f.Param("E"), "with /UseOutlines the outlines come with the first page");
        table.Value.count.Should().Be(2u);
    }

    [Fact]
    public void FirstPageReachingTheCatalog_KeepsCatalogAndPageTreeOutOfTheFirstPage_ButOwnsThePieceInfo()
    {
        // D-919 / D-957: a page tree node is never a first-page object, even when
        // page 1 reaches it through a catalog back-reference (ISO 32000-1 F.3.7:
        // a page's section holds what it refers to "except page tree nodes or
        // other page objects"; F.3.10 lists the page tree among the document's
        // Other Objects). This writer places it before /O; the spec only requires
        // that it lie outside the first page section, not specifically where. What
        // page 1 reaches that is NOT a page tree node — here the catalog's
        // /PieceInfo — is page 1's and sits in the first page section.
        LinFile f = LinFile.Write(LinDocs.CatalogLink(page: 0));
        int catalog = int.Parse(Regex.Match(f.Text, @"/Root (\d+) 0 R").Groups[1].Value, CultureInfo.InvariantCulture);
        long pageOne = f.ObjectOffsets[(int)f.Param("O")];
        long firstPageEnd = f.Param("E");

        f.ObjectOffsets[catalog].Should().BeLessThan(pageOne, "the catalog is a document-level object, outside the first page section");
        foreach (KeyValuePair<int, long> kvp in f.ObjectOffsets)
        {
            string body = f.ObjectBody(kvp.Key);
            if (body.Contains("/Type /Pages", StringComparison.Ordinal))
            {
                kvp.Value.Should().BeLessThan(pageOne,
                    "a page tree node is not a first-page object (F.3.7)");
            }

            if (body.Contains("/X 1", StringComparison.Ordinal))
            {
                kvp.Value.Should().BeInRange(pageOne, firstPageEnd - 1,
                    "the catalog's /PieceInfo, which only page 1 reaches, is in the first page section");
            }
        }
    }

    [Fact]
    public void CatalogBackReference_PerPageObjectCount_ExcludesPageTree_IncludesSinglePageCatalogReach()
    {
        // D-919, qpdf-version-independent: the page offset hint table's per-page
        // object count (ISO 32000-1 Table F.4, item 1) excludes the page tree
        // node a catalog back-reference reaches (F.3.7 excludes page tree nodes
        // from a page's section; F.3.10 lists the page tree among Other Objects)
        // and includes the catalog's /PieceInfo for whichever single page reaches
        // it.
        LinFile first = LinFile.Write(LinDocs.CatalogLink(page: 0));
        List<PageHintEntry> firstPages = PageHintTable.Decode(first.HintBody, (int)first.Param("N"));
        firstPages[0].ObjectCount.Should().Be(5,
            "page 1 owns its page object, content, font, annotation and the /PieceInfo it reaches — never the page tree node");

        LinFile third = LinFile.Write(LinDocs.CatalogLink(page: 2));
        List<PageHintEntry> thirdPages = PageHintTable.Decode(third.HintBody, (int)third.Param("N"));
        thirdPages[2].ObjectCount.Should().Be(4,
            "page 3 owns its page object, content, annotation and the /PieceInfo it reaches through the catalog");
    }

    [Fact]
    public void CatalogReachedOutlines_BelongToTheReachingPage_WithNoOutlineHintTable()
    {
        // D-957, qpdf-version-independent: an outline hierarchy a page reaches
        // through the catalog is that page's objects (F.3.7/F.3.8), for any page,
        // and carries no separate outline hint table (optional, F.4.4) — the hint
        // stream's /O entry is absent.
        LinFile c4 = LinFile.Write(LinDocs.CatalogLinkWithOutlines(useOutlines: false, 2));
        List<PageHintEntry> c4p = PageHintTable.Decode(c4.HintBody, (int)c4.Param("N"));
        c4p[2].ObjectCount.Should().Be(5,
            "page 3 owns its page object, content, annotation and the two outline objects it reaches");
        Regex.Match(c4.ObjectBody(c4.HintNumber), "/O ").Success.Should().BeFalse(
            "outlines a page reaches get no separate outline hint table");

        LinFile c6 = LinFile.Write(LinDocs.CatalogLinkWithOutlines(useOutlines: true, 0));
        List<PageHintEntry> c6p = PageHintTable.Decode(c6.HintBody, (int)c6.Param("N"));
        c6p[0].ObjectCount.Should().Be(6,
            "page 1 owns its page object, content, shared font, annotation and the two outline objects");
        Regex.Match(c6.ObjectBody(c6.HintNumber), "/O ").Success.Should().BeFalse(
            "even with /UseOutlines, outlines a page reaches get no outline hint table");
    }

    [Fact]
    public void LinearizingTwice_GivesTheSameBytes()
    {
        (List<PdfIndirectObject> objects, PdfDictionary trailer) = LinDocs.SharedFont(3);
        byte[] a = LinearizedWriter.Build(objects, trailer);
        byte[] b = LinearizedWriter.Build(objects, trailer);
        b.Should().Equal(a, "the layout is deterministic");
    }

    // ── Fail closed ───────────────────────────────────────────────────────

    [Fact]
    public void EncryptEntry_FailsClosed_AndWritesNothing()
    {
        (List<PdfIndirectObject> objects, PdfDictionary trailer) = LinDocs.SharedFont(2);
        trailer.Set(PdfName.Intern("Encrypt"), new PdfReference(900, 0));
        AssertFailsClosed(objects, trailer);
    }

    [Fact]
    public void PageListedTwice_FailsClosed()
    {
        (List<PdfIndirectObject> objects, PdfDictionary trailer) = LinDocs.SharedFont(2);
        PdfDictionary pages = (PdfDictionary)Find(objects, 2).Value;
        PdfArray kids = pages.GetArray(PdfName.Kids)!;
        kids.Add(kids[0]);
        AssertFailsClosed(objects, trailer);
    }

    [Fact]
    public void KidThatIsNotAReference_FailsClosed()
    {
        (List<PdfIndirectObject> objects, PdfDictionary trailer) = LinDocs.SharedFont(2);
        ((PdfDictionary)Find(objects, 2).Value).GetArray(PdfName.Kids)!.Add(new PdfInteger(7));
        AssertFailsClosed(objects, trailer);
    }

    [Fact]
    public void MissingCatalog_FailsClosed()
    {
        (List<PdfIndirectObject> objects, PdfDictionary trailer) = LinDocs.SharedFont(2);
        trailer.Set(PdfName.Root, new PdfReference(777, 0));
        AssertFailsClosed(objects, trailer);
    }

    [Fact]
    public void DuplicateObject_FailsClosed()
    {
        (List<PdfIndirectObject> objects, PdfDictionary trailer) = LinDocs.SharedFont(2);
        objects.Add(new PdfIndirectObject(objects[^1].Id, new PdfInteger(1)));
        AssertFailsClosed(objects, trailer);
    }

    // ── Hint table encoding ───────────────────────────────────────────────

    [Fact]
    public void PageHints_RoundTrip_WithSharedReferences()
    {
        List<PageHintEntry> input = new List<PageHintEntry>
        {
            new PageHintEntry { ObjectCount = 6, LengthInBytes = 900, ContentStreamOffset = 40, ContentStreamLength = 300 },
            new PageHintEntry { ObjectCount = 2, LengthInBytes = 250, ContentStreamOffset = 60, ContentStreamLength = 120, SharedObjectIdentifiers = { 0, 7 } },
            new PageHintEntry { ObjectCount = 3, LengthInBytes = 410, ContentStreamOffset = 60, ContentStreamLength = 200, SharedObjectIdentifiers = { 7 } },
        };

        byte[] encoded = PageHintTable.Encode(input, firstPageObjectOffset: 321);
        List<PageHintEntry> decoded = PageHintTable.Decode(encoded, 3, out PageOffsetHintHeader? header);

        header!.FirstPageObjectLocation.Should().Be(321u);
        for (int i = 0; i < 3; i++)
        {
            decoded[i].ObjectCount.Should().Be(input[i].ObjectCount);
            decoded[i].LengthInBytes.Should().Be(input[i].LengthInBytes);
            decoded[i].ContentStreamOffset.Should().Be(input[i].ContentStreamOffset);
            decoded[i].ContentStreamLength.Should().Be(input[i].ContentStreamLength);
            decoded[i].SharedObjectIdentifiers.Should().Equal(input[i].SharedObjectIdentifiers);
        }
    }

    [Fact]
    public void PageHints_StoreEachItemForAllPages_WithEachRunStartingOnAByte()
    {
        // Two pages with object counts 1 and 2 (1 bit each) and lengths 10 and
        // 13 (2 bits each): item 1's run "0 1" fills one byte, item 2's run
        // "00 11" the next, rather than sharing a byte.
        List<PageHintEntry> input = new List<PageHintEntry>
        {
            new PageHintEntry { ObjectCount = 1, LengthInBytes = 10 },
            new PageHintEntry { ObjectCount = 2, LengthInBytes = 13 },
        };

        byte[] encoded = PageHintTable.Encode(input, 0);

        encoded.Length.Should().Be(PageHintTable.PageOffsetHeaderLength + 2);
        encoded[PageHintTable.PageOffsetHeaderLength].Should().Be(0b0100_0000);
        encoded[PageHintTable.PageOffsetHeaderLength + 1].Should().Be(0b0011_0000);
    }

    [Fact]
    public void SharedAndGenericTables_RoundTrip()
    {
        List<SharedObjectGroupEntry> groups = new List<SharedObjectGroupEntry>
        {
            new SharedObjectGroupEntry { LengthInBytes = 120 },
            new SharedObjectGroupEntry { LengthInBytes = 64 },
            new SharedObjectGroupEntry { LengthInBytes = 300, ObjectCount = 2 },
        };

        byte[] shared = PageHintTable.EncodeShared(41, 9000, 2, groups);
        List<SharedObjectGroupEntry> back = PageHintTable.DecodeShared(shared, 0, out SharedObjectHintHeader? h);
        h!.FirstSharedObjectNumber.Should().Be(41u);
        h.FirstSharedObjectLocation.Should().Be(9000u);
        h.FirstPageEntryCount.Should().Be(2u);
        back.Should().HaveCount(3);
        back[2].LengthInBytes.Should().Be(300);
        back[2].ObjectCount.Should().Be(2);

        byte[] generic = PageHintTable.EncodeGeneric(5, 777, 3, 210);
        PageHintTable.DecodeGeneric(generic, 0).Should().Be(((uint)5, (uint)777, (uint)3, (uint)210));
    }

    [Fact]
    public void BitsNeeded_IsZeroWhenAllValuesAreEqual()
    {
        PageHintTable.BitsNeeded(0).Should().Be(0);
        PageHintTable.BitsNeeded(1).Should().Be(1);
        PageHintTable.BitsNeeded(255).Should().Be(8);
        PageHintTable.BitsNeeded(256).Should().Be(9);
    }

    // ── Helpers ───────────────────────────────────────────────────────────

    private static void AssertFailsClosed(List<PdfIndirectObject> objects, PdfDictionary trailer)
    {
        using MemoryStream output = new MemoryStream();
        Action act = () => PdfWriter.WriteLinearized(output, objects, trailer);
        act.Should().Throw<LinearizedWriteNotSupportedException>();
        output.Length.Should().Be(0, "nothing may be written when the writer refuses");
    }

    private static PdfIndirectObject Find(List<PdfIndirectObject> objects, int number)
    {
        foreach (PdfIndirectObject o in objects)
        {
            if (o.Id.ObjectNumber == number)
            {
                return o;
            }
        }

        throw new InvalidOperationException("object not found");
    }

    private static string Describe(List<PdfIndirectObject> objects)
    {
        StringBuilder sb = new StringBuilder();
        foreach (PdfIndirectObject o in objects)
        {
            using MemoryStream ms = new MemoryStream();
            PdfWriter.WriteIndirectObject(ms, o);
            sb.Append(Encoding.Latin1.GetString(ms.ToArray()));
        }

        return sb.ToString();
    }
}

/// <summary>A linearized file written by the writer, with a few parsed facts.</summary>
internal sealed class LinFile
{
    private LinFile(byte[] bytes)
    {
        Bytes = bytes;
        Text = Encoding.Latin1.GetString(bytes);
        foreach (Match m in Regex.Matches(Text, @"(?m)^(\d+) 0 obj\n"))
        {
            ObjectOffsets[int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)] = m.Index;
        }

        Match first = Regex.Match(Text, @"(?m)^(\d+) 0 obj\n");
        FirstObjectOffset = first.Index;
        LinNumber = int.Parse(first.Groups[1].Value, CultureInfo.InvariantCulture);
        HintOffset = Param("H");
        Match h = Regex.Match(Text, @"/H \[ (\d+) +(\d+) +\]");
        HintLength = long.Parse(h.Groups[2].Value, CultureInfo.InvariantCulture);
        Match hintHead = Regex.Match(Text.Substring((int)HintOffset), @"^(\d+) 0 obj");
        HintNumber = int.Parse(hintHead.Groups[1].Value, CultureInfo.InvariantCulture);
        string hintDict = ObjectBody(HintNumber);
        int length = int.Parse(Regex.Match(hintDict, @"/Length (\d+)").Groups[1].Value, CultureInfo.InvariantCulture);
        HintS = int.Parse(Regex.Match(hintDict, @"/S (\d+)").Groups[1].Value, CultureInfo.InvariantCulture);
        int dataStart = Text.IndexOf("stream\n", (int)HintOffset, StringComparison.Ordinal) + 7;
        HintBody = new byte[length];
        Buffer.BlockCopy(bytes, dataStart, HintBody, 0, length);
        Match sx = Regex.Match(Text, @"startxref\n(\d+)\n%%EOF\n$");
        FirstXrefOffset = long.Parse(sx.Groups[1].Value, CultureInfo.InvariantCulture);
    }

    public byte[] Bytes { get; }
    public string Text { get; }
    public Dictionary<int, long> ObjectOffsets { get; } = new Dictionary<int, long>();
    public long FirstObjectOffset { get; }
    public int LinNumber { get; }
    public long HintOffset { get; }
    public long HintLength { get; }
    public int HintNumber { get; }
    public int HintS { get; }
    public byte[] HintBody { get; }
    public long FirstXrefOffset { get; }

    public static LinFile Write((List<PdfIndirectObject> Objects, PdfDictionary Trailer) doc)
    {
        using MemoryStream ms = new MemoryStream();
        PdfWriter.WriteLinearized(ms, doc.Objects, doc.Trailer);
        return new LinFile(ms.ToArray());
    }

    public long Param(string key)
    {
        string lin = ObjectBody(LinNumber);
        Match m = key == "H"
            ? Regex.Match(lin, @"/H \[ (\d+)")
            : Regex.Match(lin, "/" + key + @" (\d+)");
        return long.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
    }

    public string ObjectBody(int number)
    {
        long start = ObjectOffsets[number];
        int end = Text.IndexOf("\nendobj\n", (int)start, StringComparison.Ordinal);
        return Text.Substring((int)start, end - (int)start);
    }
}

/// <summary>Small documents that exercise the Annex F layout.</summary>
internal static class LinDocs
{
    public static PdfReference R(int n)
    {
        return new PdfReference(n, 0);
    }

    public static PdfArray Box()
    {
        return new PdfArray(new PdfPrimitive[] { new PdfInteger(0), new PdfInteger(0), new PdfInteger(612), new PdfInteger(792) });
    }

    public static PdfDictionary Font()
    {
        PdfDictionary f = new PdfDictionary();
        f.Set(PdfName.Type, PdfName.Intern("Font"));
        f.Set(PdfName.Intern("Subtype"), PdfName.Intern("Type1"));
        f.Set(PdfName.Intern("BaseFont"), PdfName.Intern("Helvetica"));
        return f;
    }

    public static PdfDictionary Resources(int font)
    {
        PdfDictionary fonts = new PdfDictionary();
        fonts.Set(PdfName.Intern("F1"), R(font));
        PdfDictionary res = new PdfDictionary();
        res.Set(PdfName.Intern("Font"), fonts);
        return res;
    }

    public static PdfStream Text(string s)
    {
        return new PdfStream(new PdfDictionary(), Encoding.ASCII.GetBytes("BT /F1 12 Tf 72 700 Td (" + s + ") Tj ET"));
    }

    public static PdfDictionary Page(int parent, int contents, PdfDictionary? resources, bool mediaBox = true)
    {
        PdfDictionary p = new PdfDictionary();
        p.Set(PdfName.Type, PdfName.Page);
        p.Set(PdfName.Parent, R(parent));
        if (mediaBox)
        {
            p.Set(PdfName.MediaBox, Box());
        }

        p.Set(PdfName.Intern("Contents"), R(contents));
        if (resources is not null)
        {
            p.Set(PdfName.Resources, resources);
        }

        return p;
    }

    public static PdfDictionary Pages(List<PdfPrimitive> kids, int count)
    {
        PdfDictionary p = new PdfDictionary();
        p.Set(PdfName.Type, PdfName.Pages);
        p.Set(PdfName.Kids, new PdfArray(kids));
        p.Set(PdfName.Count, count);
        return p;
    }

    public static PdfDictionary Catalog()
    {
        PdfDictionary c = new PdfDictionary();
        c.Set(PdfName.Type, PdfName.Catalog);
        c.Set(PdfName.Pages, R(2));
        return c;
    }

    public static PdfDictionary TrailerFor()
    {
        PdfDictionary t = new PdfDictionary();
        t.Set(PdfName.Root, R(1));
        return t;
    }

    // n pages, each with its own content stream, all sharing one font.
    public static (List<PdfIndirectObject>, PdfDictionary) SharedFont(int n)
    {
        List<PdfIndirectObject> o = new List<PdfIndirectObject>();
        List<PdfPrimitive> kids = new List<PdfPrimitive>();
        o.Add(new PdfIndirectObject(new PdfObjectId(3, 0), Font()));
        for (int i = 0; i < n; i++)
        {
            int p = 10 + (2 * i);
            o.Add(new PdfIndirectObject(new PdfObjectId(p, 0), Page(2, p + 1, Resources(3))));
            o.Add(new PdfIndirectObject(new PdfObjectId(p + 1, 0), Text("Page " + (i + 1).ToString(CultureInfo.InvariantCulture))));
            kids.Add(R(p));
        }

        o.Insert(0, new PdfIndirectObject(new PdfObjectId(1, 0), Catalog()));
        o.Insert(1, new PdfIndirectObject(new PdfObjectId(2, 0), Pages(kids, n)));
        return (o, TrailerFor());
    }

    // Five pages: page 1 uses font 3; pages 2-5 share font 4 (a shared-section object).
    public static (List<PdfIndirectObject>, PdfDictionary) SharedSection()
    {
        List<PdfIndirectObject> o = new List<PdfIndirectObject>
        {
            new PdfIndirectObject(new PdfObjectId(1, 0), Catalog()),
            new PdfIndirectObject(new PdfObjectId(3, 0), Font()),
            new PdfIndirectObject(new PdfObjectId(4, 0), Font()),
        };
        List<PdfPrimitive> kids = new List<PdfPrimitive>();
        for (int i = 0; i < 5; i++)
        {
            int p = 10 + (2 * i);
            o.Add(new PdfIndirectObject(new PdfObjectId(p, 0), Page(2, p + 1, Resources(i == 0 ? 3 : 4))));
            o.Add(new PdfIndirectObject(new PdfObjectId(p + 1, 0), Text("Shared section page " + (i + 1).ToString(CultureInfo.InvariantCulture))));
            kids.Add(R(p));
        }

        o.Insert(1, new PdfIndirectObject(new PdfObjectId(2, 0), Pages(kids, 5)));
        return (o, TrailerFor());
    }

    // A two-level page tree whose intermediate node carries /Resources and
    // whose root carries /MediaBox; the pages inherit both.
    public static (List<PdfIndirectObject>, PdfDictionary) NestedInherited()
    {
        List<PdfIndirectObject> o = new List<PdfIndirectObject>
        {
            new PdfIndirectObject(new PdfObjectId(1, 0), Catalog()),
            new PdfIndirectObject(new PdfObjectId(3, 0), Font()),
        };
        List<PdfPrimitive> top = new List<PdfPrimitive>();
        int next = 100;
        for (int a = 0; a < 2; a++)
        {
            int node = 20 + a;
            List<PdfPrimitive> kids = new List<PdfPrimitive>();
            for (int c = 0; c < 2; c++)
            {
                int p = next++;
                int cs = next++;
                o.Add(new PdfIndirectObject(new PdfObjectId(p, 0), Page(node, cs, null, mediaBox: false)));
                o.Add(new PdfIndirectObject(new PdfObjectId(cs, 0), Text("Nested " + p.ToString(CultureInfo.InvariantCulture))));
                kids.Add(R(p));
            }

            PdfDictionary n = Pages(kids, 2);
            n.Set(PdfName.Parent, R(2));
            n.Set(PdfName.Resources, Resources(3));
            o.Add(new PdfIndirectObject(new PdfObjectId(node, 0), n));
            top.Add(R(node));
        }

        PdfDictionary root = Pages(top, 4);
        root.Set(PdfName.MediaBox, Box());
        o.Insert(1, new PdfIndirectObject(new PdfObjectId(2, 0), root));
        return (o, TrailerFor());
    }

    // Two pages; page 1's resources point at an object that is not in the set.
    public static (List<PdfIndirectObject>, PdfDictionary) Dangling()
    {
        (List<PdfIndirectObject> o, PdfDictionary t) = SharedFont(2);
        foreach (PdfIndirectObject obj in o)
        {
            if (obj.Id.ObjectNumber == 10)
            {
                ((PdfDictionary)obj.Value).GetDictionary(PdfName.Resources)!.Set(PdfName.Intern("ExtGState"), R(999));
            }
        }

        return (o, t);
    }

    // Three pages; page 1's widget belongs to a field (via /Parent) whose
    // other widgets are on pages 2 and 3, with no /AcroForm in the catalog.
    public static (List<PdfIndirectObject>, PdfDictionary) FieldTreeWithoutAcroForm()
    {
        (List<PdfIndirectObject> o, PdfDictionary t) = SharedFont(3);
        PdfArray widgets = new PdfArray();
        for (int i = 0; i < 3; i++)
        {
            int p = 10 + (2 * i);
            PdfDictionary w = new PdfDictionary();
            w.Set(PdfName.Type, PdfName.Intern("Annot"));
            w.Set(PdfName.Intern("Subtype"), PdfName.Intern("Widget"));
            w.Set(PdfName.Intern("Rect"), Box());
            w.Set(PdfName.Parent, R(300));
            o.Add(new PdfIndirectObject(new PdfObjectId(310 + i, 0), w));
            widgets.Add(R(310 + i));
            ((PdfDictionary)FindObject(o, p).Value).Set(PdfName.Intern("Annots"), new PdfArray(new PdfPrimitive[] { R(310 + i) }));
        }

        PdfDictionary field = new PdfDictionary();
        field.Set(PdfName.Intern("FT"), PdfName.Intern("Tx"));
        field.Set(PdfName.Kids, widgets);
        o.Add(new PdfIndirectObject(new PdfObjectId(300, 0), field));
        return (o, t);
    }

    // Three pages; an annotation on page `page` (0-based) refers back to the
    // catalog, which also has a /PieceInfo dictionary.
    public static (List<PdfIndirectObject>, PdfDictionary) CatalogLink(int page)
    {
        (List<PdfIndirectObject> o, PdfDictionary t) = SharedFont(3);
        PdfDictionary an = new PdfDictionary();
        an.Set(PdfName.Type, PdfName.Intern("Annot"));
        an.Set(PdfName.Intern("Subtype"), PdfName.Intern("Text"));
        an.Set(PdfName.Intern("Rect"), Box());
        an.Set(PdfName.Intern("Data"), R(1));
        o.Add(new PdfIndirectObject(new PdfObjectId(320, 0), an));
        ((PdfDictionary)FindObject(o, 10 + (2 * page)).Value).Set(PdfName.Intern("Annots"), new PdfArray(new PdfPrimitive[] { R(320) }));
        PdfDictionary piece = new PdfDictionary();
        piece.Set(PdfName.Intern("X"), 1);
        o.Add(new PdfIndirectObject(new PdfObjectId(321, 0), piece));
        ((PdfDictionary)o[0].Value).Set(PdfName.Intern("PieceInfo"), R(321));
        return (o, t);
    }

    // D-957: a catalog back-reference (a text annotation's /Data) on one or more
    // pages, with an outline hierarchy hanging off the catalog's /Outlines. The
    // listed pages reach the outlines through the catalog, so (3.37.1) the
    // outlines are those pages' objects (shared when several reach them) and
    // carry no separate outline hint table. page list [2] with useOutlines:false
    // is the later-page case; [0] with useOutlines:true is the /UseOutlines case;
    // [0, 2] is the multi-page (shared) case.
    public static (List<PdfIndirectObject>, PdfDictionary) CatalogLinkWithOutlines(bool useOutlines, params int[] pages)
    {
        (List<PdfIndirectObject> o, PdfDictionary t) = SharedFont(3);
        PdfDictionary outlines = new PdfDictionary();
        outlines.Set(PdfName.Type, PdfName.Intern("Outlines"));
        outlines.Set(PdfName.Intern("First"), R(201));
        outlines.Set(PdfName.Intern("Last"), R(201));
        outlines.Set(PdfName.Count, 1);
        PdfDictionary item = new PdfDictionary();
        item.Set(PdfName.Intern("Title"), new PdfString(Encoding.ASCII.GetBytes("Third page")));
        item.Set(PdfName.Parent, R(200));
        item.Set(PdfName.Intern("Dest"), new PdfArray(new PdfPrimitive[] { R(14), PdfName.Intern("Fit") }));
        o.Add(new PdfIndirectObject(new PdfObjectId(200, 0), outlines));
        o.Add(new PdfIndirectObject(new PdfObjectId(201, 0), item));
        PdfDictionary cat = (PdfDictionary)o[0].Value;
        cat.Set(PdfName.Intern("Outlines"), R(200));
        if (useOutlines)
        {
            cat.Set(PdfName.Intern("PageMode"), PdfName.Intern("UseOutlines"));
        }

        int annotId = 320;
        foreach (int page in pages)
        {
            PdfDictionary an = new PdfDictionary();
            an.Set(PdfName.Type, PdfName.Intern("Annot"));
            an.Set(PdfName.Intern("Subtype"), PdfName.Intern("Text"));
            an.Set(PdfName.Intern("Rect"), Box());
            an.Set(PdfName.Intern("Data"), R(1));
            o.Add(new PdfIndirectObject(new PdfObjectId(annotId, 0), an));
            ((PdfDictionary)FindObject(o, 10 + (2 * page)).Value).Set(PdfName.Intern("Annots"), new PdfArray(new PdfPrimitive[] { R(annotId) }));
            annotId += 2;
        }

        return (o, t);
    }

    // The LiveCycle shape: page 1's widget belongs to an /AcroForm field whose
    // signature value's /Reference names the catalog (FieldMDP), and page 1's
    // resources use a form XObject the structure tree also reaches.
    public static (List<PdfIndirectObject>, PdfDictionary) SignatureReferenceToCatalog()
    {
        (List<PdfIndirectObject> o, PdfDictionary t) = SharedFont(2);
        PdfDictionary fm = new PdfDictionary();
        fm.Set(PdfName.Type, PdfName.Intern("XObject"));
        fm.Set(PdfName.Intern("Subtype"), PdfName.Intern("Form"));
        fm.Set(PdfName.Intern("BBox"), Box());
        o.Add(new PdfIndirectObject(new PdfObjectId(330, 0), new PdfStream(fm, Encoding.ASCII.GetBytes("0 0 m"))));
        PdfDictionary page = (PdfDictionary)FindObject(o, 10).Value;
        PdfDictionary xo = new PdfDictionary();
        xo.Set(PdfName.Intern("Fm0"), R(330));
        page.GetDictionary(PdfName.Resources)!.Set(PdfName.Intern("XObject"), xo);

        PdfDictionary sigRef = new PdfDictionary();
        sigRef.Set(PdfName.Type, PdfName.Intern("SigRef"));
        sigRef.Set(PdfName.Intern("TransformMethod"), PdfName.Intern("FieldMDP"));
        sigRef.Set(PdfName.Intern("Data"), R(1));
        PdfDictionary sig = new PdfDictionary();
        sig.Set(PdfName.Type, PdfName.Intern("Sig"));
        sig.Set(PdfName.Intern("Reference"), new PdfArray(new PdfPrimitive[] { sigRef }));
        o.Add(new PdfIndirectObject(new PdfObjectId(331, 0), sig));
        PdfDictionary w = new PdfDictionary();
        w.Set(PdfName.Type, PdfName.Intern("Annot"));
        w.Set(PdfName.Intern("Subtype"), PdfName.Intern("Widget"));
        w.Set(PdfName.Intern("FT"), PdfName.Intern("Sig"));
        w.Set(PdfName.Intern("Rect"), Box());
        w.Set(PdfName.Intern("V"), R(331));
        w.Set(PdfName.Intern("P"), R(10));
        o.Add(new PdfIndirectObject(new PdfObjectId(332, 0), w));
        page.Set(PdfName.Intern("Annots"), new PdfArray(new PdfPrimitive[] { R(332) }));

        PdfDictionary mcr = new PdfDictionary();
        mcr.Set(PdfName.Type, PdfName.Intern("MCR"));
        mcr.Set(PdfName.Intern("MCID"), 0);
        mcr.Set(PdfName.Intern("Pg"), R(10));
        mcr.Set(PdfName.Intern("Stm"), R(330));
        PdfDictionary se = new PdfDictionary();
        se.Set(PdfName.Type, PdfName.Intern("StructElem"));
        se.Set(PdfName.Intern("S"), PdfName.Intern("Figure"));
        se.Set(PdfName.Intern("K"), mcr);
        o.Add(new PdfIndirectObject(new PdfObjectId(333, 0), se));
        PdfDictionary root = new PdfDictionary();
        root.Set(PdfName.Type, PdfName.Intern("StructTreeRoot"));
        root.Set(PdfName.Intern("K"), R(333));
        o.Add(new PdfIndirectObject(new PdfObjectId(334, 0), root));

        PdfDictionary af = new PdfDictionary();
        af.Set(PdfName.Intern("Fields"), new PdfArray(new PdfPrimitive[] { R(332) }));
        PdfDictionary cat = (PdfDictionary)o[0].Value;
        cat.Set(PdfName.Intern("AcroForm"), af);
        cat.Set(PdfName.Intern("StructTreeRoot"), R(334));
        return (o, t);
    }

    private static PdfIndirectObject FindObject(List<PdfIndirectObject> objects, int number)
    {
        foreach (PdfIndirectObject obj in objects)
        {
            if (obj.Id.ObjectNumber == number)
            {
                return obj;
            }
        }

        throw new InvalidOperationException("object not found");
    }

    // Three pages with a one-item outline; optionally shown at open.
    public static (List<PdfIndirectObject>, PdfDictionary) Outlines(bool useOutlines)
    {
        (List<PdfIndirectObject> o, PdfDictionary t) = SharedFont(3);
        PdfDictionary outlines = new PdfDictionary();
        outlines.Set(PdfName.Type, PdfName.Intern("Outlines"));
        outlines.Set(PdfName.Intern("First"), R(201));
        outlines.Set(PdfName.Intern("Last"), R(201));
        outlines.Set(PdfName.Count, 1);
        PdfDictionary item = new PdfDictionary();
        item.Set(PdfName.Intern("Title"), new PdfString(Encoding.ASCII.GetBytes("Third page")));
        item.Set(PdfName.Parent, R(200));
        item.Set(PdfName.Intern("Dest"), new PdfArray(new PdfPrimitive[] { R(14), PdfName.Intern("Fit") }));
        o.Add(new PdfIndirectObject(new PdfObjectId(200, 0), outlines));
        o.Add(new PdfIndirectObject(new PdfObjectId(201, 0), item));
        PdfDictionary cat = (PdfDictionary)o[0].Value;
        cat.Set(PdfName.Intern("Outlines"), R(200));
        if (useOutlines)
        {
            cat.Set(PdfName.Intern("PageMode"), PdfName.Intern("UseOutlines"));
        }

        return (o, t);
    }
}
