// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: 3.37.0 (D-522) — test-only tool
//
// chuvadi-linearize-shrink: narrows a qpdf --check warning on Chuvadi's
// linearized output down to the smallest input that still draws it.
//
//   chuvadi-linearize-shrink <input.pdf> <out-dir> [--match <text>]
//                            [--qpdf <path>] [--max-trials <n>]
//
// The input is read with Chuvadi's own reader. Each trial writes the reduced
// object graph with PdfWriter.WriteLinearized and runs qpdf --check on that
// output only (a black-box checker; nothing else of qpdf is used). A step is
// kept when the target warning is still reported and no new kind of warning
// has appeared, so a step cannot "succeed" by breaking the file.
//
// Signed inputs (3.37.0, D-534): WriteLinearized refuses a signed document
// unless the caller passes allowSignatureInvalidation: true (D-528). This tool
// only ever writes trial files into its own out-dir and never touches the
// input, so it passes the opt-in on every call and says so when the input is
// signed.
//
// Errors (D-548, D-558): a bad argument, a missing or unreadable input, and a
// qpdf that cannot be started or that fails are each reported on one "error:"
// line followed by the usage line, with exit code 2, never as a crash. qpdf's
// exit code is honoured: 0 means no warnings, 3 means warnings, and anything
// else is a qpdf failure, which is never read as "no warnings". All output goes
// through the writers given to Run, so the tests can capture it.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.IO;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;

namespace Chuvadi.Pdf.Tools.LinearizeShrink;

internal static class Program
{
    /// <summary>Exit code: a minimal input was written.</summary>
    internal const int ExitShrunk = 0;

    /// <summary>Exit code: nothing to shrink (no warning), or the writer refused the input.</summary>
    internal const int ExitNothingToShrink = 1;

    /// <summary>Exit code: a usage or environment error, reported on one "error:" line.</summary>
    internal const int ExitUsage = 2;

    internal const string UsageLine =
        "usage: chuvadi-linearize-shrink <input.pdf> <out-dir> [--match <text>] [--qpdf <path>] [--max-trials <n>]";

    private static readonly Regex Digits = new Regex("[0-9]+", RegexOptions.CultureInvariant);

    internal static int Main(string[] args)
    {
        return Run(args, Console.Out, Console.Error, RunQpdf);
    }

    /// <summary>
    /// Runs the tool. <paramref name="runQpdf"/> starts qpdf with the given
    /// executable and arguments (null when it cannot be started); the tests pass
    /// an in-process stand-in, the command line passes <see cref="RunQpdf"/>.
    /// </summary>
    internal static int Run(string[] args, TextWriter stdout, TextWriter stderr, Func<string, string[], QpdfRun?> runQpdf)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(stderr);
        ArgumentNullException.ThrowIfNull(runQpdf);

        if (args.Length < 2)
        {
            stderr.WriteLine(UsageLine);
            return ExitUsage;
        }

        string inputPath = args[0];
        string outDir = args[1];
        string? match = null;
        string qpdf = "qpdf";
        int maxTrials = 50000;
        for (int i = 2; i < args.Length; i++)
        {
            if (args[i] == "--match" && i + 1 < args.Length)
            {
                match = args[++i];
            }
            else if (args[i] == "--qpdf" && i + 1 < args.Length)
            {
                qpdf = args[++i];
            }
            else if (args[i] == "--max-trials" && i + 1 < args.Length)
            {
                string value = args[++i];
                if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out maxTrials) || maxTrials < 1)
                {
                    return UsageError(stderr, $"--max-trials needs a whole number from 1 to {int.MaxValue}; got '{value}'.");
                }
            }
            else
            {
                return UsageError(stderr, $"unknown or incomplete argument '{args[i]}'.");
            }
        }

        if (!File.Exists(inputPath))
        {
            return UsageError(stderr, $"input file not found: '{inputPath}'.");
        }

        string? qpdfProblem = CheckQpdfStarts(qpdf, runQpdf);
        if (qpdfProblem is not null)
        {
            return UsageError(stderr, qpdfProblem);
        }

        ObjectGraph graph;
        try
        {
            graph = Load(inputPath, stdout);
        }
        catch (Exception ex) when (ex is PdfException or InvalidDataException or IOException)
        {
            return UsageError(stderr, $"input could not be read as a PDF: {ex.Message}");
        }

        Directory.CreateDirectory(outDir);
        string trialPath = Path.Combine(outDir, "trial.lin.pdf");

        // The starting point: which warnings does the unreduced input draw?
        CheckResult start = Check(graph, trialPath, qpdf, runQpdf);
        if (start.Refusal is not null)
        {
            stderr.WriteLine("The linearized writer refused the input (fail-closed); there is no output to check: " + start.Refusal);
            return ExitNothingToShrink;
        }

        if (start.QpdfFailure is not null)
        {
            return UsageError(stderr, start.QpdfFailure);
        }

        List<string> startWarnings = start.Warnings!;
        if (startWarnings.Count == 0)
        {
            stdout.WriteLine("qpdf --check reports no warnings on the linearized output; nothing to shrink.");
            return ExitNothingToShrink;
        }

        HashSet<string> startKinds = new HashSet<string>(StringComparer.Ordinal);
        foreach (string w in startWarnings)
        {
            startKinds.Add(Kind(w));
        }

        string target = match ?? Kind(startWarnings[0]);
        stdout.WriteLine($"input: {graph.Reachable().Count} objects; {startWarnings.Count} warning(s); target: \"{target}\"");

        bool StillFails(ObjectGraph g)
        {
            // A refused or structurally broken trial (qpdf failure) is never kept.
            List<string>? warnings = Check(g, trialPath, qpdf, runQpdf).Warnings;
            if (warnings is null)
            {
                return false;
            }

            bool hit = false;
            foreach (string w in warnings)
            {
                if (!startKinds.Contains(Kind(w)))
                {
                    return false;
                }

                hit |= match is null ? Kind(w) == target : w.Contains(match, StringComparison.Ordinal);
            }

            return hit;
        }

        Shrinker shrinker = new Shrinker(StillFails, maxTrials);
        shrinker.Run(graph, stdout.WriteLine);

        List<PdfIndirectObject> minimal = graph.Reachable();
        WriteResults(graph, minimal, outDir, qpdf, runQpdf);
        stdout.WriteLine($"minimal: {minimal.Count} objects after {shrinker.Trials} trials. See {outDir}.");
        return ExitShrunk;
    }

    // A bad argument or environment problem: one "error:" line, then the usage line.
    private static int UsageError(TextWriter stderr, string message)
    {
        stderr.WriteLine("error: " + message);
        stderr.WriteLine(UsageLine);
        return ExitUsage;
    }

    // Null when qpdf starts and answers --version with exit code 0; otherwise
    // what is wrong, checked once before any work.
    private static string? CheckQpdfStarts(string qpdf, Func<string, string[], QpdfRun?> runQpdf)
    {
        QpdfRun? run = runQpdf(qpdf, new[] { "--version" });
        if (run is null)
        {
            return $"qpdf could not be started ('{qpdf}'); install it or pass --qpdf <path>.";
        }

        if (run.ExitCode != 0)
        {
            return $"qpdf ('{qpdf}') failed: --version exited with code {run.ExitCode}.";
        }

        return null;
    }

    // Every object reachable from the trailer's /Root, as read by Chuvadi.
    private static ObjectGraph Load(string path, TextWriter stdout)
    {
        using FileStream fs = File.OpenRead(path);
        using PdfDocument doc = PdfDocument.Open(fs, leaveOpen: true);
        if (doc.IsSigned)
        {
            stdout.WriteLine("note: the input is signed; trials linearize with allowSignatureInvalidation: true "
                + "(the input file is never modified; trial and result files are unsigned).");
        }

        PdfReference root = doc.Trailer.GetAs<PdfReference>(PdfName.Root)
            ?? throw new InvalidDataException("The trailer has no indirect /Root.");

        Dictionary<PdfObjectId, PdfPrimitive> objects = new Dictionary<PdfObjectId, PdfPrimitive>();
        Stack<PdfPrimitive> stack = new Stack<PdfPrimitive>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            PdfPrimitive value = stack.Pop();
            switch (value)
            {
                case PdfReference r:
                    if (!objects.ContainsKey(r.ObjectId) &&
                        doc.Objects.TryGet(r.ObjectId, out PdfIndirectObject? o) && o is not null)
                    {
                        objects[r.ObjectId] = o.Value;
                        stack.Push(o.Value);
                    }

                    break;
                case PdfArray a:
                    foreach (PdfPrimitive item in a)
                    {
                        stack.Push(item);
                    }

                    break;
                case PdfDictionary d:
                    foreach (KeyValuePair<PdfName, PdfPrimitive> kvp in d)
                    {
                        stack.Push(kvp.Value);
                    }

                    break;
                case PdfStream s:
                    stack.Push(s.Dictionary);
                    break;
            }
        }

        return new ObjectGraph(root, objects);
    }

    private static PdfDictionary TrailerFor(ObjectGraph graph)
    {
        PdfDictionary trailer = new PdfDictionary();
        trailer.Set(PdfName.Root, graph.Root);
        return trailer;
    }

    // The outcome of one trial: the writer's refusal, a qpdf failure, or
    // qpdf's WARNING lines (without the file path). Exactly one is set.
    private sealed class CheckResult
    {
        public List<string>? Warnings { get; init; }

        public string? Refusal { get; init; }

        public string? QpdfFailure { get; init; }
    }

    private static CheckResult Check(ObjectGraph graph, string trialPath, string qpdf, Func<string, string[], QpdfRun?> runQpdf)
    {
        byte[] bytes;
        try
        {
            using MemoryStream ms = new MemoryStream();
            PdfWriter.WriteLinearized(
                ms, graph.Reachable(), TrailerFor(graph),
                preserveEncryption: null, allowSignatureInvalidation: true);
            bytes = ms.ToArray();
        }
        catch (LinearizedWriteNotSupportedException ex)
        {
            return new CheckResult { Refusal = ex.Message };
        }

        File.WriteAllBytes(trialPath, bytes);
        QpdfRun? run = runQpdf(qpdf, new[] { "--check", trialPath });
        if (run is null)
        {
            return new CheckResult { QpdfFailure = $"qpdf could not be started ('{qpdf}'); install it or pass --qpdf <path>." };
        }

        // qpdf --check: 0 = no warnings or errors, 3 = warnings only. Any other
        // code (2 = errors) means the output could not be checked as a whole.
        if (run.ExitCode != 0 && run.ExitCode != 3)
        {
            string firstLine = run.Output.Split('\n')[0].Trim();
            return new CheckResult
            {
                QpdfFailure = $"qpdf --check failed on the linearized output (exit code {run.ExitCode}): {firstLine}",
            };
        }

        List<string> warnings = new List<string>();
        foreach (string line in run.Output.Split('\n'))
        {
            if (line.StartsWith("WARNING: ", StringComparison.Ordinal))
            {
                string message = line.Substring("WARNING: ".Length).TrimEnd('\r');
                string prefix = trialPath + ": ";
                warnings.Add(message.StartsWith(prefix, StringComparison.Ordinal) ? message.Substring(prefix.Length) : message);
            }
        }

        return new CheckResult { Warnings = warnings };
    }

    // A warning with its numbers blanked, so "page 0: hint table = 49" and
    // "page 0: hint table = 33" are the same kind.
    private static string Kind(string warning)
    {
        return Digits.Replace(warning, "#");
    }

    /// <summary>One qpdf run: its exit code and its stdout followed by stderr.</summary>
    internal sealed class QpdfRun
    {
        public QpdfRun(int exitCode, string output)
        {
            ExitCode = exitCode;
            Output = output;
        }

        public int ExitCode { get; }

        public string Output { get; }
    }

    // Runs qpdf with the given arguments; null when it cannot be started.
    internal static QpdfRun? RunQpdf(string qpdf, string[] arguments)
    {
        ProcessStartInfo psi = new ProcessStartInfo(qpdf)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (string a in arguments)
        {
            psi.ArgumentList.Add(a);
        }

        try
        {
            using Process p = Process.Start(psi)!;
            System.Threading.Tasks.Task<string> stderr = p.StandardError.ReadToEndAsync();
            string stdout = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            return new QpdfRun(p.ExitCode, stdout + stderr.Result);
        }
        catch (Win32Exception)
        {
            return null;
        }
    }

    // minimal.input.pdf    the reduced input (plain writer), to reproduce with
    // minimal.lin.pdf      its linearized output
    // minimal.qpdf.txt     qpdf --check on that output
    // minimal.objects.txt  the reduced objects, one per line
    private static void WriteResults(
        ObjectGraph graph, List<PdfIndirectObject> minimal, string outDir, string qpdf, Func<string, string[], QpdfRun?> runQpdf)
    {
        StringBuilder sb = new StringBuilder();
        foreach (PdfIndirectObject o in minimal)
        {
            string text = o.Value is PdfStream s
                ? s.Dictionary.ToString() + " stream[" + s.RawBytes.Length.ToString(CultureInfo.InvariantCulture) + " bytes]"
                : o.Value.ToString() ?? string.Empty;
            sb.Append(o.Id.ObjectNumber.ToString(CultureInfo.InvariantCulture)).Append(' ')
              .Append(o.Id.Generation.ToString(CultureInfo.InvariantCulture)).Append(": ")
              .Append(text.Replace('\n', ' ')).Append('\n');
        }

        File.WriteAllText(Path.Combine(outDir, "minimal.objects.txt"), sb.ToString());

        string linPath = Path.Combine(outDir, "minimal.lin.pdf");
        using (MemoryStream lin = new MemoryStream())
        {
            PdfWriter.WriteLinearized(
                lin, minimal, TrailerFor(graph),
                preserveEncryption: null, allowSignatureInvalidation: true);
            File.WriteAllBytes(linPath, lin.ToArray());
        }

        QpdfRun? report = runQpdf(qpdf, new[] { "--check", linPath });
        File.WriteAllText(Path.Combine(outDir, "minimal.qpdf.txt"), report?.Output ?? string.Empty);

        // The plain writer sets each stream's /Length in place, so it gets copies.
        List<PdfIndirectObject> copies = new List<PdfIndirectObject>(minimal.Count);
        foreach (PdfIndirectObject o in minimal)
        {
            PdfPrimitive value = o.Value is PdfStream st
                ? new PdfStream(CopyOf(st.Dictionary), st.RawBytes)
                : o.Value;
            copies.Add(new PdfIndirectObject(o.Id, value));
        }

        using FileStream plain = File.Create(Path.Combine(outDir, "minimal.input.pdf"));
        PdfWriter.Write(plain, copies, TrailerFor(graph));
    }

    private static PdfDictionary CopyOf(PdfDictionary d)
    {
        PdfDictionary copy = new PdfDictionary(d.Count);
        foreach (KeyValuePair<PdfName, PdfPrimitive> kvp in d)
        {
            copy.Set(kvp.Key, kvp.Value);
        }

        return copy;
    }
}
