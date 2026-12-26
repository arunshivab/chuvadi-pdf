// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §12.8 — Digital signatures
// PHASE: 3.37.0 (D-421, IO-04) — a full rewrite of a signed document invalidates
//        its signature, so it is refused unless the caller opts in.

using System;
using Chuvadi.Pdf.Primitives;

namespace Chuvadi.Pdf.Documents;

/// <summary>
/// Thrown by <see cref="PdfDocument.Save(System.IO.Stream, Chuvadi.Pdf.IO.EncryptionOptions, bool, bool)"/> when the document carries a digital
/// signature and the caller has not opted in to overwriting it. A full save
/// rewrites the file, which breaks the byte range the signature covers and so
/// invalidates it. Pass the save's opt-in flag to proceed anyway (for example to
/// deliberately produce a revision whose signature no longer verifies — the
/// signature dictionary is still written, over a byte range the rewrite has
/// changed), or append changes as an incremental update instead.
/// </summary>
public sealed class SignedDocumentModificationException : PdfException
{
    /// <summary>Initialises a new <see cref="SignedDocumentModificationException"/> with a default message.</summary>
    public SignedDocumentModificationException()
        : base("Saving rewrites the whole file and would invalidate the document's existing signature; opt in to overwrite it, or append an incremental update instead.")
    {
    }

    /// <summary>Initialises a new <see cref="SignedDocumentModificationException"/> with a message.</summary>
    /// <param name="message">The error message.</param>
    public SignedDocumentModificationException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Initialises a new <see cref="SignedDocumentModificationException"/> with a
    /// message and an inner exception.
    /// </summary>
    /// <param name="message">The error message.</param>
    /// <param name="innerException">The underlying cause.</param>
    public SignedDocumentModificationException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
