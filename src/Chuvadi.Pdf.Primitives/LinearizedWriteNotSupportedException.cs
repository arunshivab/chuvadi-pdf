// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ISO 32000-1:2008 Annex F — Linearized PDF
// PHASE: Phase 1.1.6 — Chuvadi.Pdf.IO linearization

using System;

namespace Chuvadi.Pdf.Primitives;

/// <summary>
/// Thrown when linearized output is requested but cannot yet be produced
/// conformantly, so the writer refuses rather than emit a file that strict
/// readers reject.
/// </summary>
/// <remarks>
/// The linearized writer (ISO 32000-1 Annex F) builds the whole file in memory
/// and checks its own layout before writing. It throws this exception, and
/// writes nothing, when the input cannot be laid out as a conformant linearized
/// file: no page reachable from the catalog, a page tree that reaches a node
/// twice or holds a non-reference kid, a missing catalog, a duplicated object,
/// a source <c>/Encrypt</c> entry (renumbering would break the encryption
/// keys), a file too large for the hint tables' 32-bit offsets, or a layout
/// that fails the self-check. A non-linearized save is unaffected.
/// </remarks>
public sealed class LinearizedWriteNotSupportedException : PdfException
{
    /// <summary>Initialises a new instance with a default message.</summary>
    public LinearizedWriteNotSupportedException()
        : base("Linearized (Fast Web View) output is not supported in this release; "
            + "save without linearization to produce a valid file.")
    {
    }

    /// <summary>Initialises a new instance with the given message.</summary>
    /// <param name="message">A human-readable description of the failure.</param>
    public LinearizedWriteNotSupportedException(string message) : base(message)
    {
    }

    /// <summary>
    /// Initialises a new instance with the given message and an inner exception.
    /// </summary>
    /// <param name="message">A human-readable description of the failure.</param>
    /// <param name="innerException">The exception that triggered this one.</param>
    public LinearizedWriteNotSupportedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
