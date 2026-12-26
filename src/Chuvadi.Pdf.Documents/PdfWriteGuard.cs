// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.34.0 (D-335 item 7b) — write paths honour the ambient
//        PdfWorkScope and the source documents' PdfLimits, and report
//        unexpected failures as PdfCorruptionException.

using System;
using System.Collections.Generic;
using Chuvadi.Pdf.Primitives;

namespace Chuvadi.Pdf.Documents;

/// <summary>
/// Runs a write path (fill, merge, stamp, redact, save, ...) inside a
/// <see cref="PdfWorkScope"/> carrying the limits each source document was
/// opened with, nested in any scope the caller opened.
/// </summary>
/// <remarks>
/// Failures already documented by the write paths pass through unchanged:
/// every <see cref="PdfException"/>, cancellation, argument and
/// invalid-operation errors (caller mistakes), and I/O errors from the
/// output stream. Anything else (an invalid cast, a missing key, an index out
/// of range, a truncated stream) comes from damaged input and is reported as
/// <see cref="PdfCorruptionException"/> with the original as its inner
/// exception.
/// </remarks>
internal static class PdfWriteGuard
{
    /// <summary>Runs <paramref name="work"/> for one source document.</summary>
    internal static void Run(PdfDocument document, string action, Action work,
        bool allowSignatureInvalidation = false, bool checkSignatures = true) =>
        Run(new[] { document }, action, () =>
        {
            work();
            return true;
        }, allowSignatureInvalidation, checkSignatures);

    /// <summary>Runs <paramref name="work"/> for one source document and returns its result.</summary>
    internal static T Run<T>(PdfDocument document, string action, Func<T> work,
        bool allowSignatureInvalidation = false, bool checkSignatures = true) =>
        Run(new[] { document }, action, work, allowSignatureInvalidation, checkSignatures);

    /// <summary>Runs <paramref name="work"/> for several source documents.</summary>
    internal static void Run(IEnumerable<PdfDocument> documents, string action, Action work,
        bool allowSignatureInvalidation = false, bool checkSignatures = true) =>
        Run(documents, action, () =>
        {
            work();
            return true;
        }, allowSignatureInvalidation, checkSignatures);

    /// <summary>
    /// Runs <paramref name="work"/> for several source documents and returns
    /// its result. Each distinct limits object opens one nested scope.
    /// </summary>
    internal static T Run<T>(IEnumerable<PdfDocument> documents, string action, Func<T> work,
        bool allowSignatureInvalidation = false, bool checkSignatures = true) =>
        Run(documents, action, work, passThrough: null, allowSignatureInvalidation, checkSignatures);

    /// <summary>
    /// Runs <paramref name="work"/> for several source documents and returns
    /// its result; <paramref name="passThrough"/> names further documented
    /// exception types (for assemblies whose own exceptions are not
    /// <see cref="PdfException"/>s).
    /// </summary>
    /// <remarks>
    /// 3.37.0 (D-530): unless <paramref name="checkSignatures"/> is
    /// <see langword="false"/>, every write path refuses a signed source document
    /// (<see cref="SignedDocumentModificationException"/>) — because a full
    /// rewrite renumbers its objects and invalidates the signature — unless
    /// <paramref name="allowSignatureInvalidation"/> is set, in which case the
    /// voided signature is reported through the document's warning sink. Paths
    /// that own their signature handling (redaction, which must detect late to
    /// keep its catalog-pruning report correct, and compression, which skips
    /// rather than throws) pass <paramref name="checkSignatures"/> =
    /// <see langword="false"/>.
    /// </remarks>
    internal static T Run<T>(IEnumerable<PdfDocument> documents, string action, Func<T> work, Func<Exception, bool>? passThrough,
        bool allowSignatureInvalidation = false, bool checkSignatures = true)
    {
        List<PdfWorkScope> scopes = new List<PdfWorkScope>();
        HashSet<PdfLimits> seen = new HashSet<PdfLimits>(ReferenceEqualityComparer.Instance);
        List<PdfDocument> documentList = new List<PdfDocument>(documents ?? Array.Empty<PdfDocument>());
        try
        {
            if (checkSignatures)
            {
                GuardSignatures(documentList, action, allowSignatureInvalidation);
            }

            foreach (PdfDocument document in documentList)
            {
                if (document?.Objects.Limits is PdfLimits limits && seen.Add(limits))
                {
                    scopes.Add(PdfWorkScope.Enter(limits));
                }
            }

            if (scopes.Count == 0)
            {
                scopes.Add(PdfWorkScope.Enter(null));
            }

            return work();
        }
        catch (Exception ex) when (IsUnexpected(ex) && passThrough?.Invoke(ex) != true)
        {
            throw new PdfCorruptionException("The document could not be " + action + ": " + ex.Message, ex);
        }
        finally
        {
            for (int i = scopes.Count - 1; i >= 0; i--)
            {
                scopes[i].Dispose();
            }
        }
    }

    // 3.37.0 (D-530): refuse (or, on opt-in, report) a signed source document on
    // any write path routed through the guard. The detector is fail-closed
    // (PdfDocument.HasSignature), so an unreadable signature structure counts as
    // signed.
    private static void GuardSignatures(List<PdfDocument> documents, string action, bool allowSignatureInvalidation)
    {
        foreach (PdfDocument document in documents)
        {
            if (document is null || !document.IsSigned)
            {
                continue;
            }

            if (!allowSignatureInvalidation)
            {
                throw new SignedDocumentModificationException();
            }

            document.OnWarning?.Invoke(new PdfWarning(
                PdfWarningKind.SignaturesInvalidated, null, action,
                "The document carried a digital signature; the operation rewrote the file and invalidated it."));
        }
    }

    /// <summary>
    /// True for failures that are not part of any write path's documented
    /// set, so that they come from damaged input.
    /// </summary>
    internal static bool IsUnexpected(Exception ex) =>
        ex is not (PdfException or OperationCanceledException or OutOfMemoryException
            or ObjectDisposedException or ArgumentException or InvalidOperationException)
        && (ex is not System.IO.IOException || ex is System.IO.EndOfStreamException);
}
