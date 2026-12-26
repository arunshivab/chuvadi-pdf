// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.88 (JBIG2) §6.5.10 (symbol-dictionary export flags), §6.4 (text region).
// PHASE: 3.37.0 — JBIG2 lenient-recovery warnings (D-477 / D-478). Two recoveries that
//        fire only on a malformed stream raise a PdfWarningKind.Jbig2RecoveryApplied
//        through the ambient PdfWorkScope warning channel (which a document's
//        PdfOpenOptions.OnWarning is wired to): an out-of-range export run is capped to
//        the symbols available, and a text region that refers to no symbol dictionary
//        falls back to the dictionaries decoded so far. Both streams here are crafted to
//        be malformed in exactly those ways; a spec-valid stream never triggers either.

using System.Collections.Generic;
using System.IO;
using Chuvadi.Pdf.Filters.Jbig2;
using Chuvadi.Pdf.Primitives;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Filters.Tests;

public sealed class Jbig2RecoveryWarningTests
{
    [Fact]
    public void ExportRunOutOfRange_IsCapped_AndRaisesRecoveryWarning()
    {
        // A refinement/aggregate dictionary with one input symbol and one new symbol.
        // Its export section skips the input symbol (run 1) and then carries an export
        // run that decodes to -11 (a 32-bit overflow). Strict decode would reject it; the
        // D-477 recovery caps the run to the one symbol that remains and warns.
        Jbig2Bitmap reference = new Jbig2Bitmap(3, 3);
        reference.Set(0, 0, 1);
        Jbig2Bitmap target = new Jbig2Bitmap(3, 3);
        target.Set(2, 2, 1);

        byte[] data = BuildOverflowExportDictionary(reference, target);

        List<PdfWarning> warnings = new List<PdfWarning>();
        List<Jbig2Bitmap> exported;
        using (PdfWorkScope.Enter(null, default, warnings.Add))
        {
            exported = SymbolDictionary.Decode(data, 0, data.Length, new List<Jbig2Bitmap> { reference });
        }

        // The cap exports the one new symbol that remained after the skip.
        exported.Count.Should().Be(1);
        exported[0].Get(2, 2).Should().Be(1);

        warnings.Should().ContainSingle();
        warnings[0].Kind.Should().Be(PdfWarningKind.Jbig2RecoveryApplied);
        warnings[0].Subject.Should().Be("JBIG2 symbol dictionary");
        warnings[0].Reason.Should().Contain("out of range");
    }

    [Fact]
    public void TextRegionWithNoReferredDictionary_FallsBack_AndRaisesRecoveryWarning()
    {
        // A two-segment stream: an (empty) symbol dictionary so one dictionary has been
        // decoded, then a text region that refers to no segment at all. The D-477 recovery
        // falls the text region back to every dictionary decoded so far and warns. The
        // region carries zero instances, so no symbol id is ever resolved.
        byte[] stream = BuildEmptyDictionaryThenReflessTextRegion();

        List<PdfWarning> warnings = new List<PdfWarning>();
        using (PdfWorkScope.Enter(null, default, warnings.Add))
        {
            Jbig2Bitmap page = new Jbig2Decoder().Decode(stream, null);
            page.Width.Should().Be(8);
            page.Height.Should().Be(8);
        }

        warnings.Should().ContainSingle();
        warnings[0].Kind.Should().Be(PdfWarningKind.Jbig2RecoveryApplied);
        warnings[0].Subject.Should().Be("JBIG2 text region");
        warnings[0].Reason.Should().Contain("no symbol dictionary");
    }

    [Fact]
    public void TextRegion_OutOfRangeSymbolId_IsClamped_AndWarns()
    {
        // One symbol available, one instance whose decoded id is 1 (out of range); the
        // D-480 recovery clamps it to the one symbol and warns.
        Jbig2Bitmap only = new Jbig2Bitmap(4, 4);
        only.Set(1, 1, 1);

        byte[] data = BuildOutOfRangeIdTextRegion();
        List<PdfWarning> warnings = new List<PdfWarning>();
        RegionResult result;
        using (PdfWorkScope.Enter(null, default, warnings.Add))
        {
            result = TextRegion.Decode(data, 0, data.Length, new List<Jbig2Bitmap> { only });
        }

        result.Bitmap.Get(1, 1).Should().Be(1); // the clamped symbol (id 0) was placed
        warnings.Should().Contain(w =>
            w.Kind == PdfWarningKind.Jbig2RecoveryApplied && w.Subject == "JBIG2 text region" && w.Reason.Contains("clamped"));
    }

    [Fact]
    public void TextRegion_NonPositiveRefinedSize_FallsBackToBase_AndWarns()
    {
        // One 6x6 symbol, one refined instance whose RDW is -100 → refined size <= 0; the
        // D-480 recovery uses the unrefined base symbol and warns.
        Jbig2Bitmap only = new Jbig2Bitmap(6, 6);
        only.Set(0, 0, 1);
        only.Set(5, 5, 1);

        byte[] data = BuildNonPositiveRefineTextRegion();
        List<PdfWarning> warnings = new List<PdfWarning>();
        RegionResult result;
        using (PdfWorkScope.Enter(null, default, warnings.Add))
        {
            result = TextRegion.Decode(data, 0, data.Length, new List<Jbig2Bitmap> { only });
        }

        // The unrefined base symbol was placed at (S, T) = (0, 0), top-left reference.
        result.Bitmap.Get(0, 0).Should().Be(1);
        result.Bitmap.Get(5, 5).Should().Be(1);
        warnings.Should().Contain(w =>
            w.Kind == PdfWarningKind.Jbig2RecoveryApplied && w.Subject == "JBIG2 text region" && w.Reason.Contains("non-positive"));
    }

    [Fact]
    public void SymbolDictionary_MalformedDimensions_StopsBestEffort_AndWarns()
    {
        // A generic dictionary declaring one new symbol whose delta width decodes to -5
        // (symbol width <= 0); the D-480 recovery stops decoding, gives the undecoded symbol
        // an empty bitmap, and warns.
        byte[] data = BuildMalformedDimensionsDictionary();
        List<PdfWarning> warnings = new List<PdfWarning>();
        List<Jbig2Bitmap> exported;
        using (PdfWorkScope.Enter(null, default, warnings.Add))
        {
            exported = SymbolDictionary.Decode(data, 0, data.Length, new List<Jbig2Bitmap>());
        }

        exported.Count.Should().Be(1); // the undecoded symbol became an empty placeholder
        warnings.Should().Contain(w =>
            w.Kind == PdfWarningKind.Jbig2RecoveryApplied && w.Subject == "JBIG2 symbol dictionary" && w.Reason.Contains("malformed"));
    }

    // A non-refinement text region (1 symbol, 1 instance) whose instance id decodes to 1.
    private static byte[] BuildOutOfRangeIdTextRegion()
    {
        MQEncoder enc = new MQEncoder();
        byte[] iadt = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iafs = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iads = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iaid = new byte[1 << 2];

        ArithmeticIntegerCoder.Encode(enc, iadt, 0);     // initial STRIPT
        ArithmeticIntegerCoder.Encode(enc, iadt, 0);     // STRIPT delta -> T = 0
        ArithmeticIntegerCoder.Encode(enc, iafs, 0);     // FIRSTS -> S = 0
        ArithmeticIntegerCoder.EncodeId(enc, iaid, 1, 1); // instance id 1 (out of range)
        ArithmeticIntegerCoder.Encode(enc, iads, null);  // end of strip
        byte[] body = enc.Flush();

        return TextRegionSegment(flags: 0x0010 /* REFCORNER TOPLEFT */, refineAt: false, numInstances: 1, body);
    }

    // A refining text region (1 symbol, 1 instance) whose RDW is -100.
    private static byte[] BuildNonPositiveRefineTextRegion()
    {
        MQEncoder enc = new MQEncoder();
        byte[] iadt = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iafs = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iads = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iaid = new byte[1 << 2];
        byte[] iari = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iardw = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iardh = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iardx = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iardy = new byte[ArithmeticIntegerCoder.IntegerContextSize];

        ArithmeticIntegerCoder.Encode(enc, iadt, 0);
        ArithmeticIntegerCoder.Encode(enc, iadt, 0);
        ArithmeticIntegerCoder.Encode(enc, iafs, 0);
        ArithmeticIntegerCoder.EncodeId(enc, iaid, 1, 0); // instance id 0
        ArithmeticIntegerCoder.Encode(enc, iari, 1);      // RI = 1 (refine)
        ArithmeticIntegerCoder.Encode(enc, iardw, -100);  // RDW -> refined width <= 0
        ArithmeticIntegerCoder.Encode(enc, iardh, 0);
        ArithmeticIntegerCoder.Encode(enc, iardx, 0);
        ArithmeticIntegerCoder.Encode(enc, iardy, 0);
        ArithmeticIntegerCoder.Encode(enc, iads, null);   // end of strip (no refinement bitmap decoded)
        byte[] body = enc.Flush();

        // flags: SBREFINE (0x02) + REFCORNER TOPLEFT (0x10) + SBRTEMPLATE 1 (0x8000).
        return TextRegionSegment(flags: 0x8012, refineAt: false, numInstances: 1, body);
    }

    private static byte[] TextRegionSegment(int flags, bool refineAt, int numInstances, byte[] body)
    {
        MemoryStream segment = new MemoryStream();
        WriteUInt32(segment, 8);  // region width
        WriteUInt32(segment, 8);  // region height
        WriteUInt32(segment, 0);  // region X
        WriteUInt32(segment, 0);  // region Y
        segment.WriteByte(0);     // external combination operator

        segment.WriteByte((byte)(flags >> 8));
        segment.WriteByte((byte)(flags & 0xFF));

        if (refineAt)
        {
            segment.WriteByte(0xFF);
            segment.WriteByte(0xFF);
            segment.WriteByte(0xFF);
            segment.WriteByte(0xFF);
        }

        WriteUInt32(segment, (uint)numInstances);
        segment.Write(body, 0, body.Length);
        return segment.ToArray();
    }

    // A generic (non-refinement) dictionary declaring one new symbol with delta width -5.
    private static byte[] BuildMalformedDimensionsDictionary()
    {
        MQEncoder enc = new MQEncoder();
        byte[] iadh = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iadw = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iaex = new byte[ArithmeticIntegerCoder.IntegerContextSize];

        ArithmeticIntegerCoder.Encode(enc, iadh, 2);  // HCHEIGHT = 2
        ArithmeticIntegerCoder.Encode(enc, iadw, -5); // SYMWIDTH = -5 -> malformed
        ArithmeticIntegerCoder.Encode(enc, iaex, 0);  // export run 0 (flag off)
        ArithmeticIntegerCoder.Encode(enc, iaex, 1);  // export run 1 (flag on) -> export the symbol
        byte[] body = enc.Flush();

        MemoryStream segment = new MemoryStream();
        segment.WriteByte(0x00); // flags high: SDHUFF 0, SDREFAGG 0, SDTEMPLATE 0
        segment.WriteByte(0x00); // flags low

        foreach (TemplatePixel p in GenericRegion.DefaultAt(0))
        {
            segment.WriteByte((byte)p.Dx);
            segment.WriteByte((byte)p.Dy);
        }

        WriteUInt32(segment, 1); // SDNUMEXSYMS
        WriteUInt32(segment, 1); // SDNUMNEWSYMS
        segment.Write(body, 0, body.Length);
        return segment.ToArray();
    }

    // A SDREFAGG dictionary (one input + one new symbol) whose export section is a skip
    // of 1 followed by a run that decodes to -11. Modelled on Jbig2SymbolRefineTests.
    private static byte[] BuildOverflowExportDictionary(Jbig2Bitmap reference, Jbig2Bitmap target)
    {
        MQEncoder enc = new MQEncoder();
        byte[] iadh = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iadw = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iaex = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iaai = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iardx = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iardy = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        byte[] iaid = new byte[1 << 2];
        byte[] refinementCx = new byte[RefinementRegion.ContextSize(0)];
        TemplatePixel[] sdrAt = RefinementRegion.DefaultAt(0);

        ArithmeticIntegerCoder.Encode(enc, iadh, 3); // HCHEIGHT = 3
        ArithmeticIntegerCoder.Encode(enc, iadw, 3); // SYMWIDTH = 3

        ArithmeticIntegerCoder.Encode(enc, iaai, 1);     // REFAGGNINST = 1
        ArithmeticIntegerCoder.EncodeId(enc, iaid, 1, 0); // input symbol 0
        ArithmeticIntegerCoder.Encode(enc, iardx, 0);
        ArithmeticIntegerCoder.Encode(enc, iardy, 0);
        RefinementRegion.EncodeInto(enc, refinementCx, target, 0, reference, 0, 0, tpgron: false, sdrAt);

        ArithmeticIntegerCoder.Encode(enc, iadw, null); // end of height class

        ArithmeticIntegerCoder.Encode(enc, iaex, 1);   // run 1, flag off: skip the input symbol
        ArithmeticIntegerCoder.Encode(enc, iaex, -11); // run -11, flag on: out of range -> capped
        byte[] body = enc.Flush();

        MemoryStream segment = new MemoryStream();
        int flags = 0x0002; // SDREFAGG
        segment.WriteByte((byte)(flags >> 8));
        segment.WriteByte((byte)(flags & 0xFF));

        foreach (TemplatePixel p in GenericRegion.DefaultAt(0))
        {
            segment.WriteByte((byte)p.Dx);
            segment.WriteByte((byte)p.Dy);
        }

        segment.WriteByte(0xFF);
        segment.WriteByte(0xFF);
        segment.WriteByte(0xFF);
        segment.WriteByte(0xFF);

        WriteUInt32(segment, 1); // SDNUMEXSYMS
        WriteUInt32(segment, 1); // SDNUMNEWSYMS
        segment.Write(body, 0, body.Length);
        return segment.ToArray();
    }

    // Segment 0: an empty symbol dictionary (0 new, 0 exported) so one dictionary exists.
    // Segment 1: an immediate text region with no referred-to segment and no instances.
    private static byte[] BuildEmptyDictionaryThenReflessTextRegion()
    {
        MemoryStream stream = new MemoryStream();
        byte[] dictBody = BuildEmptyDictionaryBody();
        byte[] textBody = BuildReflessTextRegionBody();

        WriteSegment(stream, segmentNumber: 0, type: SegmentHeader.TypeSymbolDictionary, dictBody);
        WriteSegment(stream, segmentNumber: 1, type: SegmentHeader.TypeImmediateTextRegion, textBody);
        return stream.ToArray();
    }

    private static byte[] BuildEmptyDictionaryBody()
    {
        MemoryStream body = new MemoryStream();
        body.WriteByte(0x00); // flags high: SDHUFF 0, SDREFAGG 0, SDTEMPLATE 0
        body.WriteByte(0x00); // flags low

        foreach (TemplatePixel p in GenericRegion.DefaultAt(0))
        {
            body.WriteByte((byte)p.Dx);
            body.WriteByte((byte)p.Dy);
        }

        WriteUInt32(body, 0); // SDNUMEXSYMS = 0
        WriteUInt32(body, 0); // SDNUMNEWSYMS = 0

        byte[] mq = new MQEncoder().Flush(); // valid (empty) arithmetic stream
        body.Write(mq, 0, mq.Length);
        return body.ToArray();
    }

    private static byte[] BuildReflessTextRegionBody()
    {
        MQEncoder enc = new MQEncoder();
        byte[] iadt = new byte[ArithmeticIntegerCoder.IntegerContextSize];
        ArithmeticIntegerCoder.Encode(enc, iadt, 0); // initial STRIPT; no instances follow
        byte[] body = enc.Flush();

        MemoryStream segment = new MemoryStream();
        WriteUInt32(segment, 8); // region width
        WriteUInt32(segment, 8); // region height
        WriteUInt32(segment, 0); // region X
        WriteUInt32(segment, 0); // region Y
        segment.WriteByte(0);    // external combination operator

        segment.WriteByte(0x00); // text region flags high: SBHUFF 0, SBREFINE 0
        segment.WriteByte(0x00); // text region flags low

        WriteUInt32(segment, 0); // SBNUMINSTANCES = 0
        segment.Write(body, 0, body.Length);
        return segment.ToArray();
    }

    // Writes a JBIG2 segment header (1-byte page association, no referred-to segments)
    // followed by the segment data, matching SegmentHeader.Read.
    private static void WriteSegment(Stream stream, uint segmentNumber, int type, byte[] data)
    {
        WriteUInt32(stream, segmentNumber);
        stream.WriteByte((byte)type); // flags: type in bits 0-5, bit 6 = 0 -> 1-byte page assoc
        stream.WriteByte(0x00);       // referred-to count 0, no retain flags
        stream.WriteByte(0x01);       // page association
        WriteUInt32(stream, (uint)data.Length);
        stream.Write(data, 0, data.Length);
    }

    private static void WriteUInt32(Stream stream, uint value)
    {
        stream.WriteByte((byte)(value >> 24));
        stream.WriteByte((byte)(value >> 16));
        stream.WriteByte((byte)(value >> 8));
        stream.WriteByte((byte)value);
    }
}
