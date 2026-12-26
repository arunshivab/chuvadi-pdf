// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.37.0 — #69 cp2. The opt-in CJK fallback package: resolves a bundled
//        subset Noto Sans CJK Regular face for a PDF font's Adobe ordering, as a
//        Chuvadi.Pdf.Fonts.Rendering.FallbackFont to set on RenderOptions. The
//        subset faces (one per ordering) are embedded resources produced by the
//        subsetter (fonts/README.md); until they are added the API returns null, so
//        referencing this package is harmless before the faces are bundled.

using System;
using System.Collections.Concurrent;
using System.IO;
using System.Reflection;
using Chuvadi.Pdf.Fonts.Rendering;

namespace Chuvadi.Pdf.Fonts.Cjk;

/// <summary>
/// Resolves the bundled CJK fallback face for a PDF font's <c>CIDSystemInfo</c>
/// ordering (3.37.0, #69). Set the result on <c>RenderOptions.CjkFallbackFont</c>
/// so non-embedded CJK text draws real glyphs. Each face is a subset Noto Sans CJK
/// Regular (SIL OFL 1.1), trimmed to its Adobe ordering's character set. Returns
/// null for an unknown ordering, or when the subset for a known ordering has not
/// been bundled — callers treat null as "no fallback" (opt-out), never an error.
/// </summary>
public static class CjkFallbackFonts
{
    private static readonly ConcurrentDictionary<string, FallbackFont?> Cache =
        new ConcurrentDictionary<string, FallbackFont?>(StringComparer.Ordinal);

    /// <summary>
    /// The bundled fallback face for an Adobe ordering (<c>Japan1</c>, <c>GB1</c>,
    /// <c>CNS1</c> or <c>Korea1</c>), or null for an unknown ordering or one whose
    /// subset is not bundled. Cached per ordering.
    /// </summary>
    /// <param name="ordering">The Adobe ordering from the font's CIDSystemInfo.</param>
    /// <returns>The fallback face, or null.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="ordering"/> is null.</exception>
    public static FallbackFont? ForOrdering(string ordering)
    {
        ArgumentNullException.ThrowIfNull(ordering);
        return Cache.GetOrAdd(ordering, Load);
    }

    /// <summary>
    /// The bundled fallback face for a <c>CIDSystemInfo</c> registry and ordering;
    /// non-Adobe registries return null. Convenience over <see cref="ForOrdering"/>.
    /// </summary>
    /// <param name="registry">The CIDSystemInfo registry (e.g. <c>Adobe</c>).</param>
    /// <param name="ordering">The CIDSystemInfo ordering.</param>
    /// <returns>The fallback face, or null.</returns>
    /// <exception cref="ArgumentNullException">A parameter is null.</exception>
    public static FallbackFont? ForCidSystemInfo(string registry, string ordering)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(ordering);
        return string.Equals(registry, "Adobe", StringComparison.Ordinal) ? ForOrdering(ordering) : null;
    }

    private static string? ResourceSuffixFor(string ordering)
    {
        return ordering switch
        {
            "Japan1" => "noto-sans-cjk-jp.otf",
            "GB1" => "noto-sans-cjk-sc.otf",
            "CNS1" => "noto-sans-cjk-tc.otf",
            "Korea1" => "noto-sans-cjk-kr.otf",
            _ => null,
        };
    }

    private static FallbackFont? Load(string ordering)
    {
        string? suffix = ResourceSuffixFor(ordering);
        if (suffix is null)
        {
            return null;
        }

        Assembly assembly = typeof(CjkFallbackFonts).Assembly;
        string? resourceName = Array.Find(
            assembly.GetManifestResourceNames(),
            name => name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
        if (resourceName is null)
        {
            return null;
        }

        try
        {
            using Stream? stream = assembly.GetManifestResourceStream(resourceName);
            return stream is null ? null : FallbackFont.FromStream(stream);
        }
        catch (Exception)
        {
            return null;
        }
    }
}
