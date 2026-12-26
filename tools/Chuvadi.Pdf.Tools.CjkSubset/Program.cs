// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
//
// chuvadi-cjk-subset: command-line front end over CjkSubsetter. Reads a CFF-based
// OpenType font, collects the code points to keep from --text / --chars / --codepoints,
// subsets the font to the glyphs they need, and writes a standalone OpenType font.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Chuvadi.Pdf.Tools.CjkSubset;

internal static class Program
{
    internal static int Main(string[] args)
    {
        if (args.Length < 2)
        {
            Usage();
            return 2;
        }

        string inputPath = args[0];
        string outputPath = args[1];
        string? textFile = null;
        string? chars = null;
        string? codePointList = null;
        string? name = null;
        int face = 0;
        bool bold = false;
        bool italic = false;

        for (int i = 2; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--text":
                    textFile = NextValue(args, ref i);
                    break;
                case "--chars":
                    chars = NextValue(args, ref i);
                    break;
                case "--codepoints":
                    codePointList = NextValue(args, ref i);
                    break;
                case "--name":
                    name = NextValue(args, ref i);
                    break;
                case "--face":
                    face = int.Parse(NextValue(args, ref i) ?? "0", CultureInfo.InvariantCulture);
                    break;
                case "--bold":
                    bold = true;
                    break;
                case "--italic":
                    italic = true;
                    break;
                default:
                    Console.Error.WriteLine("Unknown option: " + args[i]);
                    Usage();
                    return 2;
            }
        }

        try
        {
            HashSet<int> codePoints = new HashSet<int>();
            if (textFile != null)
            {
                AddRunes(codePoints, File.ReadAllText(textFile, Encoding.UTF8));
            }

            if (chars != null)
            {
                AddRunes(codePoints, chars);
            }

            if (codePointList != null)
            {
                AddCodePoints(codePoints, codePointList);
            }

            if (codePoints.Count == 0)
            {
                Console.Error.WriteLine("No characters requested. Pass --text, --chars, and/or --codepoints.");
                Usage();
                return 2;
            }

            byte[] source = File.ReadAllBytes(inputPath);
            string psName = name ?? Path.GetFileNameWithoutExtension(outputPath);

            byte[] otf = CjkSubsetter.SubsetToOtf(source, face, codePoints, psName, bold, italic, out CjkSubsetReport report);
            File.WriteAllBytes(outputPath, otf);

            if (report.FaceCount > 1)
            {
                Console.WriteLine(string.Format(
                    CultureInfo.InvariantCulture,
                    "Source is a collection of {0} faces; subsetted face {1}.",
                    report.FaceCount,
                    face));
            }

            Console.WriteLine(string.Format(
                CultureInfo.InvariantCulture,
                "Subset {0}: {1} code points requested, {2} mapped, {3} glyphs kept, {4} bytes written.",
                Path.GetFileName(outputPath),
                report.RequestedCodePoints,
                report.MappedCodePoints,
                report.KeptGlyphs,
                otf.Length));

            if (report.UnmappedCodePoints.Count > 0)
            {
                Console.WriteLine(string.Format(
                    CultureInfo.InvariantCulture,
                    "  {0} code point(s) not in the source cmap were skipped.",
                    report.UnmappedCodePoints.Count));
            }

            return 0;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException or FormatException or OverflowException)
        {
            Console.Error.WriteLine("Error: " + ex.Message);
            return 1;
        }
    }

    private static string? NextValue(string[] args, ref int i)
    {
        if (i + 1 >= args.Length)
        {
            return null;
        }

        i++;
        return args[i];
    }

    private static void AddRunes(HashSet<int> set, string text)
    {
        foreach (Rune rune in text.EnumerateRunes())
        {
            if (rune.Value != '\r' && rune.Value != '\n' && rune.Value != '\t')
            {
                set.Add(rune.Value);
            }
        }
    }

    private static void AddCodePoints(HashSet<int> set, string list)
    {
        string[] tokens = list.Split(new[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries);
        foreach (string token in tokens)
        {
            string t = token.Trim();
            bool hex = t.StartsWith("U+", StringComparison.OrdinalIgnoreCase) || t.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
            string digits = hex ? t.Substring(2) : t;
            int value = hex
                ? int.Parse(digits, NumberStyles.HexNumber, CultureInfo.InvariantCulture)
                : int.Parse(digits, CultureInfo.InvariantCulture);
            if (value > 0)
            {
                set.Add(value);
            }
        }
    }

    private static void Usage()
    {
        Console.Error.WriteLine(
            "Usage: chuvadi-cjk-subset <input.otf|.ttc> <output.otf> [--text <file>] [--chars <string>] "
            + "[--codepoints <list>] [--name <ps-name>] [--face <n>] [--bold] [--italic]");
        Console.Error.WriteLine(
            "  Subsets a CFF-based OpenType font (or one face of a .ttc/.otc collection) to the");
        Console.Error.WriteLine(
            "  glyphs the given characters need.");
        Console.Error.WriteLine(
            "  --codepoints accepts decimal or hex (U+4E00, 0x4E00) separated by commas or spaces.");
        Console.Error.WriteLine(
            "  --face selects the face of a collection (default 0).");
    }
}
