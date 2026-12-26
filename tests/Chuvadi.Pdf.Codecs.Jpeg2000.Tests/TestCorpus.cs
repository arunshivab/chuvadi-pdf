// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// Locates the TEST-ONLY JPEG 2000 conformance corpus under the repository's
// gitignored test-assets/ (D-437). Never committed; conformance tests skip
// cleanly when the corpus is absent, so a fresh clone and CI stay green.

using System.IO;

namespace Chuvadi.Pdf.Codecs.Jpeg2000.Tests;

internal static class TestCorpus
{
    private static readonly string? Root = FindRoot();

    /// <summary>True when the conformance corpus is present in this checkout.</summary>
    internal static bool Available => Root != null;

    /// <summary>The full path to a codestream file, or a non-existent path when the corpus is absent.</summary>
    internal static string CodestreamPath(string fileName)
    {
        return Root == null ? fileName : Path.Combine(Root, "codestreams", fileName);
    }

    /// <summary>The full path to a reference (PGX/PPM/PGM) file, or a non-existent path when absent.</summary>
    internal static string ReferencePath(string fileName)
    {
        return Root == null ? fileName : Path.Combine(Root, "references", fileName);
    }

    private static string? FindRoot()
    {
        DirectoryInfo? dir = new DirectoryInfo(System.AppContext.BaseDirectory);
        while (dir != null)
        {
            string candidate = Path.Combine(dir.FullName, "test-assets", "jpeg2000");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        return null;
    }
}
