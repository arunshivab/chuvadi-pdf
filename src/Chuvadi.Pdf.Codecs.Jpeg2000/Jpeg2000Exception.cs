// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.37.0 — E.1 JPEG 2000 (JPXDecode), checkpoint 1

using System;

namespace Chuvadi.Pdf.Codecs.Jpeg2000;

/// <summary>
/// Thrown when a JPEG 2000 codestream is malformed, uses an unsupported feature,
/// or exceeds a <see cref="Jpeg2000Limits"/> bound (a decompression-bomb guard).
/// </summary>
public sealed class Jpeg2000Exception : Exception
{
    /// <summary>Initialises a new instance of the <see cref="Jpeg2000Exception"/> class.</summary>
    public Jpeg2000Exception()
    {
    }

    /// <summary>Initialises a new instance with a message.</summary>
    /// <param name="message">The error message.</param>
    public Jpeg2000Exception(string message)
        : base(message)
    {
    }

    /// <summary>Initialises a new instance with a message and an inner exception.</summary>
    /// <param name="message">The error message.</param>
    /// <param name="innerException">The underlying cause.</param>
    public Jpeg2000Exception(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
