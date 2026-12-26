// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.37.0 — #69 cp2. The opt-in CJK package resolves a bundled subset face by
//        Adobe ordering. Until the subset faces are bundled (produced on a dev
//        machine from the Noto release, see fonts/README.md), the API is a harmless
//        no-op: a known ordering with no bundled subset, an unknown ordering, and a
//        non-Adobe registry all return null, and null arguments throw.

using System;
using Chuvadi.Pdf.Fonts.Rendering;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Fonts.Cjk.Tests;

public sealed class CjkFallbackFontsTests
{
    [Theory]
    [InlineData("Japan1")]
    [InlineData("GB1")]
    [InlineData("CNS1")]
    [InlineData("Korea1")]
    public void ForOrdering_KnownOrdering_NullUntilSubsetBundled(string ordering)
    {
        // No subset .otf is committed in this repo build, so the resource is absent
        // and the API returns null (opt-out) rather than throwing.
        FallbackFont? face = CjkFallbackFonts.ForOrdering(ordering);
        face.Should().BeNull();
    }

    [Fact]
    public void ForOrdering_UnknownOrdering_IsNull()
    {
        CjkFallbackFonts.ForOrdering("Identity").Should().BeNull();
    }

    [Fact]
    public void ForCidSystemInfo_NonAdobeRegistry_IsNull()
    {
        CjkFallbackFonts.ForCidSystemInfo("Chuvadi", "Japan1").Should().BeNull();
    }

    [Fact]
    public void NullArguments_Throw()
    {
        Action nullOrdering = () => CjkFallbackFonts.ForOrdering(null!);
        Action nullRegistry = () => CjkFallbackFonts.ForCidSystemInfo(null!, "Japan1");
        nullOrdering.Should().Throw<ArgumentNullException>();
        nullRegistry.Should().Throw<ArgumentNullException>();
    }
}
