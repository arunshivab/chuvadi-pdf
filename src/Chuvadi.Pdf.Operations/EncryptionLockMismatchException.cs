// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §7.6 — Encryption
// PHASE: 3.37.0 (D-421, Tier 1 / §B) — raised when a join (merge/assemble) is
//        asked to preserve encryption but its sources carry different protection,
//        so there is no single lock to write the output with.

using System;
using Chuvadi.Pdf.Primitives;

namespace Chuvadi.Pdf.Operations;

/// <summary>
/// Thrown when a join operation (<see cref="PageOperations.Merge(System.IO.Stream, System.Collections.Generic.IReadOnlyList{Chuvadi.Pdf.Documents.PdfDocument}, MergeOptions, bool)"/>
/// or <see cref="PageOperations.Assemble(System.IO.Stream, System.Collections.Generic.IReadOnlyList{PageSelector}, Chuvadi.Pdf.Encryption.SourceEncryptionLock, bool)"/>)
/// combines sources whose source encryption differs, so the output cannot be
/// written with a single preserved lock. Resolve it by naming which source's
/// lock the output should carry (capture it with
/// <see cref="Chuvadi.Pdf.Documents.PdfDocument.CaptureEncryptionLock"/> and pass
/// it as the preserve lock), or by decrypting the inputs first and writing the
/// join unencrypted.
/// </summary>
public sealed class EncryptionLockMismatchException : PdfException
{
    /// <summary>Initialises a new <see cref="EncryptionLockMismatchException"/> with a default message.</summary>
    public EncryptionLockMismatchException()
        : base("The documents being joined carry different encryption; name one source's lock to preserve, or decrypt the inputs first.")
    {
    }

    /// <summary>Initialises a new <see cref="EncryptionLockMismatchException"/> with a message.</summary>
    /// <param name="message">The error message.</param>
    public EncryptionLockMismatchException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Initialises a new <see cref="EncryptionLockMismatchException"/> with a
    /// message and an inner exception.
    /// </summary>
    /// <param name="message">The error message.</param>
    /// <param name="innerException">The underlying cause.</param>
    public EncryptionLockMismatchException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
