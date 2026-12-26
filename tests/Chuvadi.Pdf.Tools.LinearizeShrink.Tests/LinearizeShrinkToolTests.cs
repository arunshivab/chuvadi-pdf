// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.37.0 (D-558) — tests for the test-only chuvadi-linearize-shrink tool
//
// Argument and environment errors exit 2 with one "error:" line and the usage
// line; a missing input, an unreadable input, and a missing or failing qpdf
// are reported, never crashed or read as "no warnings"; a signed input is
// announced; and the unsigned README shape shrinks as documented. qpdf is
// stood in for in-process where a test needs a particular qpdf answer; the
// real qpdf is run only on Chuvadi's own output, in the last test.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Chuvadi.Pdf.IO;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;
using FluentAssertions;
using Xunit;
using Xunit.Abstractions;

namespace Chuvadi.Pdf.Tools.LinearizeShrink.Tests;

public sealed class LinearizeShrinkToolTests
{
    private readonly ITestOutputHelper _log;

    public LinearizeShrinkToolTests(ITestOutputHelper log)
    {
        _log = log;
    }

    // ── Argument errors ───────────────────────────────────────────────────

    [Theory]
    [InlineData("abc")]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("99999999999")]
    [InlineData("1.5")]
    [InlineData("")]
    public void BadMaxTrials_ExitsTwo_WithOneErrorLineAndUsage(string value)
    {
        string input = WriteReadmeShape(nameof(BadMaxTrials_ExitsTwo_WithOneErrorLineAndUsage));
        ToolRun run = RunTool(new[] { input, OutDir("bad-max-trials"), "--max-trials", value }, FakeQpdf.NeverCalled);

        run.ExitCode.Should().Be(Program.ExitUsage);
        run.StdErrLines.Should().HaveCount(2);
        run.StdErrLines[0].Should().Be($"error: --max-trials needs a whole number from 1 to {int.MaxValue}; got '{value}'.");
        run.StdErrLines[1].Should().Be(Program.UsageLine);
        run.StdOut.Should().BeEmpty();
    }

    [Theory]
    [InlineData("--bogus")]
    [InlineData("--max-trials")]
    [InlineData("--qpdf")]
    [InlineData("--match")]
    public void UnknownOrIncompleteArgument_ExitsTwo_WithOneErrorLineAndUsage(string argument)
    {
        string input = WriteReadmeShape(nameof(UnknownOrIncompleteArgument_ExitsTwo_WithOneErrorLineAndUsage));
        ToolRun run = RunTool(new[] { input, OutDir("unknown-argument"), argument }, FakeQpdf.NeverCalled);

        run.ExitCode.Should().Be(Program.ExitUsage);
        run.StdErrLines.Should().Equal($"error: unknown or incomplete argument '{argument}'.", Program.UsageLine);
    }

    [Fact]
    public void TooFewArguments_ExitTwo_WithTheUsageLine()
    {
        ToolRun run = RunTool(new[] { "only-one.pdf" }, FakeQpdf.NeverCalled);

        run.ExitCode.Should().Be(Program.ExitUsage);
        run.StdErrLines.Should().Equal(Program.UsageLine);
    }

    // ── Input and qpdf problems are reported, not crashed ────────────────

    [Fact]
    public void MissingInput_IsReported()
    {
        string missing = Path.Combine(OutDir("missing-input"), "does-not-exist.pdf");
        ToolRun run = RunTool(new[] { missing, OutDir("missing-input") }, FakeQpdf.NeverCalled);

        run.ExitCode.Should().Be(Program.ExitUsage);
        run.StdErrLines.Should().Equal($"error: input file not found: '{missing}'.", Program.UsageLine);
    }

    [Fact]
    public void InputThatIsNotAPdf_IsReported()
    {
        string notPdf = Path.Combine(OutDir("not-a-pdf"), "not-a-pdf.pdf");
        File.WriteAllText(notPdf, "this is plain text, not a PDF");
        ToolRun run = RunTool(new[] { notPdf, OutDir("not-a-pdf") }, FakeQpdf.Clean);

        run.ExitCode.Should().Be(Program.ExitUsage);
        run.StdErrLines.Should().HaveCount(2);
        run.StdErrLines[0].Should().StartWith("error: input could not be read as a PDF: ");
        run.StdErrLines[1].Should().Be(Program.UsageLine);
    }

    [Fact]
    public void MissingQpdf_IsReported()
    {
        // The real process runner, pointed at an executable that does not exist.
        string input = WriteReadmeShape(nameof(MissingQpdf_IsReported));
        string qpdf = Path.Combine(OutDir("missing-qpdf"), "no-such-qpdf");
        ToolRun run = RunTool(new[] { input, OutDir("missing-qpdf"), "--qpdf", qpdf }, Program.RunQpdf);

        run.ExitCode.Should().Be(Program.ExitUsage);
        run.StdErrLines.Should().Equal(
            $"error: qpdf could not be started ('{qpdf}'); install it or pass --qpdf <path>.", Program.UsageLine);
    }

    [Fact]
    public void QpdfWhoseVersionCheckFails_IsReported()
    {
        string input = WriteReadmeShape(nameof(QpdfWhoseVersionCheckFails_IsReported));
        ToolRun run = RunTool(new[] { input, OutDir("qpdf-version-fails") }, FakeQpdf.VersionFails);

        run.ExitCode.Should().Be(Program.ExitUsage);
        run.StdErrLines.Should().Equal("error: qpdf ('qpdf') failed: --version exited with code 1.", Program.UsageLine);
    }

    [Fact]
    public void QpdfWhoseCheckFails_IsReported_NotReadAsNoWarnings()
    {
        // qpdf --check exiting 2 (errors) must not be taken for "no warnings".
        string input = WriteReadmeShape(nameof(QpdfWhoseCheckFails_IsReported_NotReadAsNoWarnings));
        ToolRun run = RunTool(new[] { input, OutDir("qpdf-check-fails") }, FakeQpdf.CheckFails);

        run.ExitCode.Should().Be(Program.ExitUsage);
        run.StdErrLines.Should().Equal(
            "error: qpdf --check failed on the linearized output (exit code 2): ERROR: stand-in qpdf could not check the file",
            Program.UsageLine);
        run.StdOut.Should().NotContain("nothing to shrink");
    }

    // ── Signed input ──────────────────────────────────────────────────────

    [Fact]
    public void SignedInput_IsAnnounced_AndStillLinearizedForChecking()
    {
        string input = WriteReadmeShape(nameof(SignedInput_IsAnnounced_AndStillLinearizedForChecking), signed: true);
        ToolRun run = RunTool(new[] { input, OutDir("signed") }, FakeQpdf.Clean);

        run.StdOutLines[0].Should().StartWith("note: the input is signed; trials linearize with allowSignatureInvalidation: true");
        run.StdOutLines.Should().Contain("qpdf --check reports no warnings on the linearized output; nothing to shrink.");
        run.ExitCode.Should().Be(Program.ExitNothingToShrink);
        run.StdErr.Should().BeEmpty("the writer did not refuse the signed input");
    }

    [Fact]
    public void UnsignedInput_HasNoSignedNote()
    {
        string input = WriteReadmeShape(nameof(UnsignedInput_HasNoSignedNote));
        ToolRun run = RunTool(new[] { input, OutDir("unsigned") }, FakeQpdf.Clean);

        run.StdOut.Should().NotContain("signed");
        run.ExitCode.Should().Be(Program.ExitNothingToShrink);
    }

    // ── The README shape ──────────────────────────────────────────────────

    [Fact]
    public void ReadmeShape_ShrinksToItsCatalogLink()
    {
        // The stand-in qpdf warns while the linearized output still has page 1's
        // annotation linking back to the catalog (/Data) and the catalog's
        // /Metadata, the two things the real pre-D-521 finding needed. The
        // shrinker must strip everything else and land on the README's 12
        // objects: the catalog, the page tree, 8 pages, the annotation and the
        // metadata stream.
        string input = WriteReadmeShape(nameof(ReadmeShape_ShrinksToItsCatalogLink));
        string outDir = OutDir("readme-shape");
        ToolRun run = RunTool(new[] { input, outDir }, FakeQpdf.WarnsWhileCatalogLinkRemains);

        run.ExitCode.Should().Be(Program.ExitShrunk, run.StdErr);
        run.StdOutLines[0].Should().Be("input: 33 objects; 1 warning(s); target: \"test: annotation refers back to the catalog\"");
        run.StdOutLines[^1].Should().Be($"minimal: 12 objects after {TrialsFrom(run)} trials. See {outDir}.");

        // The README's minimal.objects.txt, less the pages' /MediaBox, which
        // only the real pre-D-521 /E finding (a byte-offset mismatch) needed.
        string[] objects = File.ReadAllLines(Path.Combine(outDir, "minimal.objects.txt"));
        objects.Should().HaveCount(12);
        objects.Should().Contain("1 0: << Type /Catalog Pages 2 0 R Metadata 204 0 R >>");
        objects.Should().Contain("10 0: << Type /Page Parent 2 0 R Annots [12 0 R] >>");
        objects.Should().Contain("12 0: << Type /Annot Data 1 0 R >>");
        objects.Should().Contain(l => l.StartsWith("204 0: << Type /Metadata ", StringComparison.Ordinal));
        foreach (int page in new[] { 14, 18, 22, 26, 30, 34, 38 })
        {
            objects.Should().Contain($"{page} 0: << Type /Page Parent 2 0 R >>");
        }
        File.Exists(Path.Combine(outDir, "minimal.input.pdf")).Should().BeTrue();
        File.Exists(Path.Combine(outDir, "minimal.lin.pdf")).Should().BeTrue();
    }

    [Fact]
    public void ReadmeShape_WithTheRealQpdf_HasNothingToShrink()
    {
        // As the README documents: today's writer gives qpdf nothing to warn
        // about on this shape. Real qpdf, run on Chuvadi's own output only.
        if (Program.RunQpdf("qpdf", new[] { "--version" }) is null)
        {
            if (Environment.GetEnvironmentVariable("CHUVADI_REQUIRE_QPDF") == "1")
            {
                throw new InvalidOperationException("qpdf is not on PATH; CHUVADI_REQUIRE_QPDF=1 requires it.");
            }

            _log.WriteLine("qpdf is not on PATH; the end-to-end check was not run.");
            return;
        }

        string input = WriteReadmeShape(nameof(ReadmeShape_WithTheRealQpdf_HasNothingToShrink));
        ToolRun run = RunTool(new[] { input, OutDir("readme-real-qpdf") }, Program.RunQpdf);

        run.StdOutLines.Should().Equal("qpdf --check reports no warnings on the linearized output; nothing to shrink.");
        run.ExitCode.Should().Be(Program.ExitNothingToShrink);
    }

    // ── Helpers ───────────────────────────────────────────────────────────

    private sealed class ToolRun
    {
        public int ExitCode { get; init; }

        public string StdOut { get; init; } = string.Empty;

        public string StdErr { get; init; } = string.Empty;

        public string[] StdOutLines => Lines(StdOut);

        public string[] StdErrLines => Lines(StdErr);

        private static string[] Lines(string text)
        {
            return text.Replace("\r\n", "\n", StringComparison.Ordinal)
                .Split('\n', StringSplitOptions.RemoveEmptyEntries);
        }
    }

    private static ToolRun RunTool(string[] args, Func<string, string[], Program.QpdfRun?> qpdf)
    {
        using StringWriter stdout = new StringWriter();
        using StringWriter stderr = new StringWriter();
        int exit = Program.Run(args, stdout, stderr, qpdf);
        return new ToolRun { ExitCode = exit, StdOut = stdout.ToString(), StdErr = stderr.ToString() };
    }

    private static string TrialsFrom(ToolRun run)
    {
        string last = run.StdOutLines[^1];
        int after = last.IndexOf(" after ", StringComparison.Ordinal) + " after ".Length;
        return last.Substring(after, last.IndexOf(" trials", after, StringComparison.Ordinal) - after);
    }

    // A per-test folder under the test output, overwritten on each run.
    private static string OutDir(string name)
    {
        string dir = Path.Combine(AppContext.BaseDirectory, "shrink-tests", name);
        Directory.CreateDirectory(dir);
        return dir;
    }

    // Stand-ins for qpdf. Each answers --version and --check as a particular
    // qpdf would, without starting a process.
    private static class FakeQpdf
    {
        public static readonly Func<string, string[], Program.QpdfRun?> NeverCalled =
            (_, _) => throw new InvalidOperationException("qpdf must not be run for an argument error.");

        public static readonly Func<string, string[], Program.QpdfRun?> Clean =
            (_, args) => args[0] == "--version"
                ? new Program.QpdfRun(0, "qpdf stand-in")
                : new Program.QpdfRun(0, "No syntax or stream encoding errors found");

        public static readonly Func<string, string[], Program.QpdfRun?> VersionFails =
            (_, _) => new Program.QpdfRun(1, "qpdf stand-in: broken install");

        public static readonly Func<string, string[], Program.QpdfRun?> CheckFails =
            (_, args) => args[0] == "--version"
                ? new Program.QpdfRun(0, "qpdf stand-in")
                : new Program.QpdfRun(2, "ERROR: stand-in qpdf could not check the file\n");

        public static readonly Func<string, string[], Program.QpdfRun?> WarnsWhileCatalogLinkRemains =
            (_, args) =>
            {
                if (args[0] == "--version")
                {
                    return new Program.QpdfRun(0, "qpdf stand-in");
                }

                string text = Encoding.Latin1.GetString(File.ReadAllBytes(args[1]));
                return text.Contains("/Data ", StringComparison.Ordinal) && text.Contains("/Metadata ", StringComparison.Ordinal)
                    ? new Program.QpdfRun(3, "WARNING: " + args[1] + ": test: annotation refers back to the catalog\n")
                    : new Program.QpdfRun(0, "No syntax or stream encoding errors found");
            };
    }

    // The README's example document (D-548 generator case g21), written with
    // Chuvadi's plain writer, which adds the catalog's /Metadata (object 204):
    // 8 pages, each with text, a shared image and a text annotation, outlines,
    // a /PieceInfo, and on page 1 an annotation whose /Data refers back to the
    // catalog; 33 objects. With signed: true the catalog also gets /Perms.
    private static string WriteReadmeShape(string name, bool signed = false)
    {
        List<PdfIndirectObject> o = new List<PdfIndirectObject>();
        o.Add(Obj(3, Font()));
        o.Add(Obj(4, Font()));
        PdfDictionary img = new PdfDictionary();
        img.Set(PdfName.Type, PdfName.Intern("XObject"));
        img.Set(PdfName.Intern("Subtype"), PdfName.Intern("Image"));
        img.Set(PdfName.Intern("Width"), 2);
        img.Set(PdfName.Intern("Height"), 2);
        img.Set(PdfName.Intern("ColorSpace"), PdfName.Intern("DeviceGray"));
        img.Set(PdfName.Intern("BitsPerComponent"), 8);
        o.Add(Obj(5, new PdfStream(img, new byte[] { 0, 85, 170, 255 })));

        List<PdfPrimitive> kids = new List<PdfPrimitive>();
        for (int i = 0; i < 8; i++)
        {
            int p = 10 + (4 * i);
            PdfDictionary fonts = new PdfDictionary();
            fonts.Set(PdfName.Intern("F1"), R(i % 2 == 0 ? 3 : 4));
            PdfDictionary xobjects = new PdfDictionary();
            xobjects.Set(PdfName.Intern("Im1"), R(5));
            PdfDictionary res = new PdfDictionary();
            res.Set(PdfName.Intern("Font"), fonts);
            res.Set(PdfName.Intern("XObject"), xobjects);

            PdfDictionary page = new PdfDictionary();
            page.Set(PdfName.Type, PdfName.Page);
            page.Set(PdfName.Parent, R(2));
            page.Set(PdfName.MediaBox, Box());
            page.Set(PdfName.Intern("Contents"), R(p + 1));
            page.Set(PdfName.Resources, res);
            page.Set(PdfName.Intern("Annots"), new PdfArray(new PdfPrimitive[] { R(p + 2) }));

            PdfDictionary annot = new PdfDictionary();
            annot.Set(PdfName.Type, PdfName.Intern("Annot"));
            annot.Set(PdfName.Intern("Subtype"), PdfName.Intern("Text"));
            annot.Set(PdfName.Intern("Rect"), Box());
            annot.Set(PdfName.Intern("P"), R(p));
            annot.Set(PdfName.Intern("Contents"), new PdfString(Encoding.ASCII.GetBytes($"Note on page {i + 1}")));
            if (i == 0)
            {
                annot.Set(PdfName.Intern("Data"), R(1));
            }

            byte[] content = Encoding.ASCII.GetBytes($"BT /F1 12 Tf 72 700 Td (Example page {i + 1}) Tj ET q 30 0 0 30 72 600 cm /Im1 Do Q");
            o.Add(Obj(p, page));
            o.Add(Obj(p + 1, new PdfStream(new PdfDictionary(), content)));
            o.Add(Obj(p + 2, annot));
            kids.Add(R(p));
        }

        PdfDictionary outlines = new PdfDictionary();
        outlines.Set(PdfName.Type, PdfName.Intern("Outlines"));
        outlines.Set(PdfName.Intern("First"), R(201));
        outlines.Set(PdfName.Intern("Last"), R(201));
        outlines.Set(PdfName.Count, 1);
        PdfDictionary item = new PdfDictionary();
        item.Set(PdfName.Intern("Title"), new PdfString(Encoding.ASCII.GetBytes("Page 5")));
        item.Set(PdfName.Parent, R(200));
        item.Set(PdfName.Intern("Dest"), new PdfArray(new PdfPrimitive[] { R(26), PdfName.Intern("Fit") }));
        PdfDictionary piece = new PdfDictionary();
        piece.Set(PdfName.Intern("Example"), 1);

        PdfDictionary catalog = new PdfDictionary();
        catalog.Set(PdfName.Type, PdfName.Catalog);
        catalog.Set(PdfName.Pages, R(2));
        catalog.Set(PdfName.Intern("Outlines"), R(200));
        catalog.Set(PdfName.Intern("PieceInfo"), R(202));
        if (signed)
        {
            PdfDictionary sigRef = new PdfDictionary();
            sigRef.Set(PdfName.Type, PdfName.Intern("SigRef"));
            sigRef.Set(PdfName.Intern("TransformMethod"), PdfName.Intern("DocMDP"));
            PdfDictionary perms = new PdfDictionary();
            perms.Set(PdfName.Intern("DocMDP"), sigRef);
            catalog.Set(PdfName.Intern("Perms"), perms);
        }

        PdfDictionary pages = new PdfDictionary();
        pages.Set(PdfName.Type, PdfName.Pages);
        pages.Set(PdfName.Kids, new PdfArray(kids));
        pages.Set(PdfName.Count, 8);

        o.Insert(0, Obj(1, catalog));
        o.Insert(1, Obj(2, pages));
        o.Add(Obj(200, outlines));
        o.Add(Obj(201, item));
        o.Add(Obj(202, piece));

        PdfDictionary trailer = new PdfDictionary();
        trailer.Set(PdfName.Root, R(1));
        string path = Path.Combine(OutDir("inputs"), name + (signed ? ".signed" : string.Empty) + ".pdf");
        using (FileStream fs = File.Create(path))
        {
            PdfWriter.Write(fs, o, trailer);
        }

        return path;
    }

    private static PdfIndirectObject Obj(int number, PdfPrimitive value)
    {
        return new PdfIndirectObject(new PdfObjectId(number, 0), value);
    }

    private static PdfReference R(int number)
    {
        return new PdfReference(number, 0);
    }

    private static PdfArray Box()
    {
        return new PdfArray(new PdfPrimitive[] { new PdfInteger(0), new PdfInteger(0), new PdfInteger(612), new PdfInteger(792) });
    }

    private static PdfDictionary Font()
    {
        PdfDictionary f = new PdfDictionary();
        f.Set(PdfName.Type, PdfName.Intern("Font"));
        f.Set(PdfName.Intern("Subtype"), PdfName.Intern("Type1"));
        f.Set(PdfName.Intern("BaseFont"), PdfName.Intern("Helvetica"));
        return f;
    }
}
