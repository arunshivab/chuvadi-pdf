// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §14.11.5 (output intents); §8.6.5.5 (ICCBased); ICC.1.
// PHASE: 3.37.0 — #61 cp2 (D-468). Resolves a document's CMYK output-intent ICC
//        profile stream into an ICC colour space, so DeviceCMYK vector fills can
//        convert through it (as CMYK images already do). The profile is untrusted
//        input: a malformed or non-CMYK profile yields null (the caller then keeps
//        the naive CMYK path), never an exception.

using System;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;

namespace Chuvadi.Pdf.Content;

/// <summary>
/// Builds an ICC CMYK colour space from a document's output-intent profile
/// (<c>PdfDocument.CmykOutputIntentProfile</c>), for converting DeviceCMYK through
/// the output profile at render time (3.37.0, #61).
/// </summary>
public static class OutputIntentCmyk
{
    /// <summary>
    /// Resolves <paramref name="profile"/> (a 4-component ICC profile stream) into
    /// an ICC CMYK colour space, reusing the ICCBased parse path. Returns null when
    /// <paramref name="profile"/> is null, is not a usable 4-component ICC profile,
    /// or cannot be parsed — the caller then keeps DeviceCMYK on the naive path.
    /// </summary>
    /// <param name="profile">The output-intent ICC profile stream, or null.</param>
    /// <param name="objects">The object store for resolving references.</param>
    /// <returns>The ICC CMYK colour space, or null.</returns>
    public static ResolvedColorSpace? Resolve(PdfStream? profile, PdfObjectStore objects)
    {
        ArgumentNullException.ThrowIfNull(objects);
        if (profile is null)
        {
            return null;
        }

        try
        {
            PdfArray iccBased = new PdfArray(new PdfPrimitive[] { PdfName.Intern("ICCBased"), profile });
            ResolvedColorSpace? space = ResolvedColorSpace.Parse(iccBased, objects);
            return space is not null
                && space.Kind == ResolvedColorSpace.Family.IccBased
                && space.ComponentCount == 4
                && space.HasIccTransform
                ? space
                : null;
        }
        catch (ContentException)
        {
            return null;
        }
    }
}
