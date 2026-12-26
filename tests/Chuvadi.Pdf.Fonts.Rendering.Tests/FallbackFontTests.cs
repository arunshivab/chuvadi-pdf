// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.37.0 — #69 cp1. A caller-supplied fallback face resolves glyphs for code
//        points the PDF font has none for. The test constructs its own face (no
//        downloaded font): a minimal OpenType/CFF whose cmap maps a CJK code point
//        (U+4E00) to a real glyph, then checks FallbackFont loads it and produces
//        that glyph's outline, and returns .notdef (empty) for an unmapped code.

using System;
using System.Collections.Generic;
using System.IO;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Fonts.Rendering.Tests;

public sealed class FallbackFontTests
{
    // Minimal valid CFF: glyphs [.notdef, A(gid1), checkmark(gid2)], 1000 upm
    // (same fixture the OpenType builder tests use).
    private const string MinimalCffBase64 =
        "AQAEAQABAQEMTWluaW1hbFRlc3QAAQEBE/gcArNZ+Tz5UAXTD4v3BBLYEQACAQEKFmNoZWNrbWFya01pbmltYWwgVGVzdAAAAAAiAYcAAwEBBBAd+IgO+Oy9FviI+VD8iAYO+WSzWRX5FPky/RQGDg==";

    private static readonly byte[] MinimalCff = Convert.FromBase64String(MinimalCffBase64);

    // An OpenType face whose cmap maps U+4E00 (a CJK ideograph) to gid 1 — a real
    // outline — so a fallback lookup for that code point produces a glyph.
    private static byte[] CjkFace()
    {
        CffLoader loader = new CffLoader(MinimalCff);
        Dictionary<int, int> unicodeToGid = new Dictionary<int, int> { [0x4E00] = 1 };
        return OpenTypeFontBuilder.Build(MinimalCff, loader, unicodeToGid, "CjkFallbackTest", false, false);
    }

    [Fact]
    public void FromBytes_ResolvesMappedCjkGlyph_AndNotdefForUnmapped()
    {
        FallbackFont face = FallbackFont.FromBytes(CjkFace());

        face.HasGlyph(0x4E00).Should().BeTrue("the face's cmap maps U+4E00 to a glyph");
        face.GetGlyphPath(0x4E00, 12.0).IsEmpty.Should().BeFalse("the mapped CJK code point yields an outline");

        face.HasGlyph(0x0041).Should().BeFalse("'A' is not mapped in this face");
        face.GetGlyphPath(0x0041, 12.0).IsEmpty.Should().BeTrue("an unmapped code point is .notdef");
    }

    [Fact]
    public void GetGlyphPath_NonPositiveSize_IsEmpty()
    {
        FallbackFont face = FallbackFont.FromBytes(CjkFace());
        face.GetGlyphPath(0x4E00, 0.0).IsEmpty.Should().BeTrue();
    }

    [Fact]
    public void FromStream_LoadsEquivalently()
    {
        using MemoryStream stream = new MemoryStream(CjkFace());
        FallbackFont face = FallbackFont.FromStream(stream);
        face.GetGlyphPath(0x4E00, 10.0).IsEmpty.Should().BeFalse();
    }
}
