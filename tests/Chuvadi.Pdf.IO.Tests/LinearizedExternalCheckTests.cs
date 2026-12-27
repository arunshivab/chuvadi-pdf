// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ISO 32000-1:2008 Annex F — Linearized PDF
// PHASE: 3.37.0 (D-520) — linearized output accepted by external checkers
//
// Runs qpdf and Poppler as black-box checkers on the writer's own output only:
// qpdf --check must exit 0 with no warnings, pdfinfo must print no syntax
// warning, and pdftotext must give the same text for the output as for the
// input. When a tool is not on PATH the test logs that and returns; set
// CHUVADI_REQUIRE_QPDF=1 (CI) to make a missing tool a failure instead.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;
using FluentAssertions;
using Xunit;
using Xunit.Abstractions;

namespace Chuvadi.Pdf.IO.Tests;

public sealed class LinearizedExternalCheckTests
{
    private readonly ITestOutputHelper _log;

    public LinearizedExternalCheckTests(ITestOutputHelper log)
    {
        _log = log;
    }

    public static IEnumerable<object[]> Fixtures()
    {
        yield return new object[] { "single_object_pages.pdf" };
        yield return new object[] { "multi_object_pages.pdf" };
        yield return new object[] { "shared_font_pages.pdf" };

        // A signed LiveCycle form from the repo whose signature reference
        // leads back to the catalog (D-521).
        yield return new object[] { "livecycle-coi-redacted.pdf" };
    }

    public static IEnumerable<object[]> Generated()
    {
        yield return new object[] { "shared_font_60" };
        yield return new object[] { "shared_section" };
        yield return new object[] { "nested_inherited" };
        yield return new object[] { "outlines_at_open" };
        yield return new object[] { "outlines_closed" };
        yield return new object[] { "field_tree_without_acroform" };
        yield return new object[] { "catalog_link_page1" };
        yield return new object[] { "catalog_link_page3" };
        yield return new object[] { "signature_reference_to_catalog" };
        yield return new object[] { "catalog_link_outline_page3" };
        yield return new object[] { "catalog_link_outline_useoutlines" };
        yield return new object[] { "catalog_link_outline_pages13" };
    }

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void Fixture_PassesQpdfAndPoppler(string name)
    {
        string input = Path.Combine(AppContext.BaseDirectory, "fixtures", "linearize", name);
        File.Exists(input).Should().BeTrue("the fixture is copied next to the tests");

        byte[] linearized;
        using (FileStream fs = File.OpenRead(input))
        {
            using PdfDocument doc = PdfDocument.Open(fs, leaveOpen: true);
            (List<PdfIndirectObject> objects, PdfDictionary trailer) = Collect(doc);
            using MemoryStream ms = new MemoryStream();
            // These fixtures exercise the linearizer's LAYOUT; some (the LiveCycle
            // form) are signed, so opt in to the signature-invalidation policy
            // (D-528) — this test is not about that policy.
            PdfWriter.WriteLinearized(ms, objects, trailer, preserveEncryption: null, allowSignatureInvalidation: true);
            linearized = ms.ToArray();
        }

        CheckWithTools(name, File.ReadAllBytes(input), linearized);
    }

    [Theory]
    [MemberData(nameof(Generated))]
    public void GeneratedDocument_PassesQpdfAndPoppler(string name)
    {
        // Each writer gets its own fresh copy: the plain writer adds entries
        // (such as /Info) to the trailer it is given.
        (List<PdfIndirectObject> plainObjects, PdfDictionary plainTrailer) = Build(name);
        using MemoryStream plain = new MemoryStream();
        PdfWriter.Write(plain, plainObjects, plainTrailer);

        (List<PdfIndirectObject> objects, PdfDictionary trailer) = Build(name);
        using MemoryStream lin = new MemoryStream();
        PdfWriter.WriteLinearized(lin, objects, trailer, preserveEncryption: null, allowSignatureInvalidation: true);
        CheckWithTools(name + ".pdf", plain.ToArray(), lin.ToArray());
    }

    private static (List<PdfIndirectObject>, PdfDictionary) Build(string name)
    {
        return name switch
        {
            "shared_font_60" => LinDocs.SharedFont(60),
            "shared_section" => LinDocs.SharedSection(),
            "nested_inherited" => LinDocs.NestedInherited(),
            "outlines_at_open" => LinDocs.Outlines(useOutlines: true),
            "field_tree_without_acroform" => LinDocs.FieldTreeWithoutAcroForm(),
            "catalog_link_page1" => LinDocs.CatalogLink(page: 0),
            "catalog_link_page3" => LinDocs.CatalogLink(page: 2),
            "signature_reference_to_catalog" => LinDocs.SignatureReferenceToCatalog(),
            "catalog_link_outline_page3" => LinDocs.CatalogLinkWithOutlines(useOutlines: false, 2),
            "catalog_link_outline_useoutlines" => LinDocs.CatalogLinkWithOutlines(useOutlines: true, 0),
            "catalog_link_outline_pages13" => LinDocs.CatalogLinkWithOutlines(useOutlines: false, 0, 2),
            _ => LinDocs.Outlines(useOutlines: false),
        };
    }

    private void CheckWithTools(string name, byte[] input, byte[] linearized)
    {
        string dir = Path.Combine(AppContext.BaseDirectory, "linearize-out");
        Directory.CreateDirectory(dir);
        string inPath = Path.Combine(dir, "in-" + name);
        string outPath = Path.Combine(dir, "lin-" + name);
        File.WriteAllBytes(inPath, input);
        File.WriteAllBytes(outPath, linearized);

        if (!TryRun("qpdf", new[] { "--check", outPath }, out int qExit, out string qOut))
        {
            ToolMissing("qpdf");
            return;
        }

        qExit.Should().Be(0, "qpdf --check must accept the linearized file:\n" + qOut);
        qOut.Should().Contain("File is linearized");
        qOut.Should().NotContain("WARNING");

        if (!TryRun("pdfinfo", new[] { outPath }, out int iExit, out string iOut))
        {
            ToolMissing("pdfinfo");
            return;
        }

        iExit.Should().Be(0);
        iOut.Should().NotContain("Syntax Warning").And.NotContain("Syntax Error");

        TryRun("pdftotext", new[] { "-layout", inPath, "-" }, out int t1, out string textIn).Should().BeTrue();
        TryRun("pdftotext", new[] { "-layout", outPath, "-" }, out int t2, out string textOut).Should().BeTrue();
        t1.Should().Be(0);
        t2.Should().Be(0);
        textOut.Should().Be(textIn, "linearization must not change any page's text");
    }

    private void ToolMissing(string tool)
    {
        string message = tool + " is not on PATH; the external check was not run.";
        if (Environment.GetEnvironmentVariable("CHUVADI_REQUIRE_QPDF") == "1")
        {
            throw new InvalidOperationException(message + " CHUVADI_REQUIRE_QPDF=1 requires it.");
        }

        _log.WriteLine(message);
    }

    // Runs a tool with stdout and stderr captured together. Returns false
    // when the tool cannot be started (not installed).
    private static bool TryRun(string tool, string[] args, out int exitCode, out string output)
    {
        ProcessStartInfo psi = new ProcessStartInfo(tool)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (string a in args)
        {
            psi.ArgumentList.Add(a);
        }

        try
        {
            using Process p = Process.Start(psi)!;
            System.Threading.Tasks.Task<string> stderr = p.StandardError.ReadToEndAsync();
            string stdout = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            exitCode = p.ExitCode;
            output = stdout + stderr.Result;
            return true;
        }
        catch (Win32Exception)
        {
            exitCode = -1;
            output = string.Empty;
            return false;
        }
    }

    // The objects reachable from the trailer's /Root and /Info, and a trailer
    // with /Root, /Info and /ID, as a document-level caller would pass them.
    private static (List<PdfIndirectObject>, PdfDictionary) Collect(PdfDocument doc)
    {
        Dictionary<PdfObjectId, PdfIndirectObject> found = new Dictionary<PdfObjectId, PdfIndirectObject>();
        List<PdfIndirectObject> order = new List<PdfIndirectObject>();
        Stack<PdfPrimitive> stack = new Stack<PdfPrimitive>();
        PdfDictionary trailer = new PdfDictionary();
        foreach (KeyValuePair<PdfName, PdfPrimitive> kv in doc.Trailer)
        {
            if (kv.Key.Value is "Root" or "Info" or "ID")
            {
                trailer.Set(kv.Key, kv.Value);
                stack.Push(kv.Value);
            }
        }

        while (stack.Count > 0)
        {
            PdfPrimitive v = stack.Pop();
            switch (v)
            {
                case PdfReference r:
                    if (!found.ContainsKey(r.ObjectId) && doc.Objects.TryGet(r.ObjectId, out PdfIndirectObject? o) && o is not null)
                    {
                        found[r.ObjectId] = o;
                        order.Add(o);
                        stack.Push(o.Value);
                    }

                    break;
                case PdfArray a:
                    foreach (PdfPrimitive x in a)
                    {
                        stack.Push(x);
                    }

                    break;
                case PdfDictionary d:
                    foreach (KeyValuePair<PdfName, PdfPrimitive> kv in d)
                    {
                        stack.Push(kv.Value);
                    }

                    break;
                case PdfStream s:
                    stack.Push(s.Dictionary);
                    break;
            }
        }

        order.Sort((x, y) => x.Id.CompareTo(y.Id));
        return (order, trailer);
    }
}
