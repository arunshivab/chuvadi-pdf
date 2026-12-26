# chuvadi-linearize-shrink

Test-only tool. Use it when `qpdf --check` warns on a file that Chuvadi's
linearized writer produced. It shrinks the **input** to the smallest object
graph whose linearized output still draws the same warning. A warning on a
231-object file usually comes down to a few dozen objects, and from there to a
short chain you can read.

## Clean-room rule

qpdf is run **only on Chuvadi's own linearized output**, and only as a black-box
checker: the tool reads the `WARNING:` lines and nothing else. Do not read
qpdf's (or any other PDF tool's) source to interpret a result. Work the fix out
from ISO 32000-1 Annex F.

## Usage

```
dotnet build tools/Chuvadi.Pdf.Tools.LinearizeShrink -c Release
tools/Chuvadi.Pdf.Tools.LinearizeShrink/bin/Release/net10.0/chuvadi-linearize-shrink \
    <input.pdf> <out-dir> [--match <text>] [--qpdf <path>] [--max-trials <n>]
```

- `--match <text>`: keep steps only while a warning contains this text. The
  default is the first warning of the unreduced input, with its numbers ignored.
- `--qpdf <path>`: the qpdf executable. The default is `qpdf` on PATH.
- `--max-trials <n>`: stop after this many trials, a whole number from 1 to
  2147483647. The default is 50000.

| Exit code | Meaning |
|---|---|
| 0 | A minimal input was written. |
| 1 | Nothing to shrink: no warning, or the writer refused the input (fail-closed). |
| 2 | Usage or environment error: a missing, unknown or bad argument (such as `--max-trials abc` or `0`), an input file that does not exist or cannot be read as a PDF, a qpdf that cannot be started or whose `--version` fails, or a `qpdf --check` that fails (exit code other than 0 or 3) on the input's linearized output; during trials such a failure is simply not kept. One `error:` line says which, followed by the usage line. A failing check is never read as "no warnings". |

## What it does

1. Reads the input with Chuvadi's own reader and keeps the objects reachable
   from `/Root`.
2. Repeats passes over every object. Each step tries one small change and
   linearizes the result with `PdfWriter.WriteLinearized`:
   - empty a stream's data;
   - drop one dictionary entry;
   - drop one array element.

   It keeps the change only if **(a)** the target warning is still reported and
   **(b)** no kind of warning appears that the unreduced input did not have.
   That way a step can't "succeed" by breaking the file. Page-tree entries
   (`/Type`, `/Pages`, `/Kids`, `/Count`, a page's `/Parent`) and coordinate
   arrays are never touched.
3. Stops when a pass keeps nothing, then writes to `<out-dir>`:
   - `minimal.objects.txt`: the reduced objects, one per line;
   - `minimal.input.pdf`: the reduced input, written with the plain writer;
   - `minimal.lin.pdf` and `minimal.qpdf.txt`: its linearized output and
     qpdf's report on it.

## Workflow

1. Shrink. Read `minimal.objects.txt` and find the chain from a page (or from a
   catalog entry) to the objects the warning counts.
2. Confirm the cause with a **control**. Change only that link in a copy of
   `minimal.input.pdf` (keep the byte length, e.g. `1 0 R` → `null `), then
   check again. The warning should go away.
3. Write a small generated probe of the same shape, plus variants that tell
   competing explanations apart (first page vs. a later page, with and without
   `/AcroForm`, and so on).
4. Fix the writer from Annex F. Add the probe to
   `tests/Chuvadi.Pdf.IO.Tests/LinearizedExternalCheckTests.cs`. Then check
   that the probe fails with the fix taken out and passes with it.

## Example

A Chuvadi-generated, unsigned document, made with `PdfWriter.Write`: 8 pages,
each with text, a shared image and a text annotation, plus outlines and a
`/PieceInfo`. On page 1, the annotation's `/Data` points back at the catalog.
That shape is the one D-521 fixed; the regression test builds the same shape
with `LinDocs.CatalogLink` in `tests/Chuvadi.Pdf.IO.Tests`.

Against today's writer, the tool finds nothing to do:

```
qpdf --check reports no warnings on the linearized output; nothing to shrink.
```

Against the writer as it was before the D-521 fix, the document draws two
warnings, and the tool shrinks it from 33 objects to 12 in 107 trials:

```
input: 33 objects; 2 warning(s); target: "end of first page section (/E) mismatch: /E = #; computed = #..#"
pass 1: 12 objects reachable, 95 trials, 83 steps kept
pass 2: 12 objects reachable, 107 trials, 83 steps kept
minimal: 12 objects after 107 trials. See out.
```

Leaving out the eight bare page objects, `minimal.objects.txt` reads:

```
1 0: << Type /Catalog Pages 2 0 R Metadata 204 0 R >>
10 0: << Type /Page Parent 2 0 R MediaBox [0 0 612 792] Annots [12 0 R] >>
12 0: << Type /Annot Data 1 0 R >>
204 0: << Type /Metadata Length 762 >> stream[0 bytes]
```

So page 1 reaches the catalog through its annotation, and from there the
catalog's `/Metadata`. A walk has to pass through the catalog rather than stop
at it (see `docs/linearized-writer.md`, "Which objects belong to a page").

## Limits

- Greedy and one step at a time, so the result is small but not guaranteed to
  be the smallest possible. Run it again on `minimal.input.pdf` to squeeze
  further.
- Encrypted inputs are not supported (the reader needs the password; the
  linearized writer refuses `/Encrypt` anyway).
- Signed inputs are reported and still shrunk. Since 3.37.0 `WriteLinearized`
  refuses a signed document unless the caller passes
  `allowSignatureInvalidation: true` (D-528). The tool passes it on every call
  and prints a note when the input is signed. It never modifies the input; its
  trial and result files are unsigned.
- If the writer refuses the unreduced input, the tool prints the writer's own
  reason and exits 1.
- The trial file `trial.lin.pdf` in `<out-dir>` is overwritten on every trial.

## Tests

`tests/Chuvadi.Pdf.Tools.LinearizeShrink.Tests` runs in CI with the rest of the
solution. It covers the exit-code-2 errors above, the signed-input note, and the
example document above: with a stand-in qpdf that warns while page 1's catalog
link and the catalog's `/Metadata` remain, it shrinks to the same 12 objects as
the example (without the pages' `/MediaBox`, which only the real `/E` finding
needed). With the real qpdf and today's writer it reports nothing to shrink;
without qpdf on PATH that test logs and returns, unless `CHUVADI_REQUIRE_QPDF=1`.
