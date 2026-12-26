// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// 3.37.0 cp5 (D-708, F-2): a 6-to-9-byte "GIF..." stub is recognised by the format
// sniffer but is too short to carry the logical-screen size at bytes 6-9.
// ImagePdfConverter.Convert measures that size, so the stub must fail with a
// clean ImageException, not an IndexOutOfRangeException leaking out of Measure.

using System;
using System.Text;
using Chuvadi.Pdf.Images;
using FluentAssertions;
using Xunit;

namespace Chuvadi.Pdf.Authoring.Tests;

public sealed class GifStubHardeningTests
{
    [Theory]
    [InlineData("GIF89a")]      // 6 bytes: just the signature
    [InlineData("GIF89a\0\0")]  // 8 bytes
    [InlineData("GIF89a\0\0\0")] // 9 bytes: still short of bytes 6-9 + a valid header
    public void Convert_TruncatedGifStub_ThrowsImageException(string stub)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(stub);

        Action act = () => ImagePdfConverter.Convert(bytes);

        act.Should().Throw<ImageException>();
    }
}
