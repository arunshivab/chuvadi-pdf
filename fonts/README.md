# Subsetting the Noto CJK faces with `chuvadi-cjk-subset`

`chuvadi-cjk-subset` (`tools/Chuvadi.Pdf.Tools.CjkSubset`) subsets a CFF-based OpenType
font to just the glyphs a chosen set of characters needs and writes a **standalone
OpenType (`.otf`)** font with a freshly built Unicode cmap. It uses Chuvadi's own CFF
subsetter (`Chuvadi.Pdf.Authoring.CffSubsetter`) and OpenType assembler
(`Chuvadi.Pdf.Fonts.Rendering.OpenTypeFontBuilder`) — no third-party font tooling.

> **Confirm the asset names first.** Noto Sans CJK ships both as per-language OpenType
> files and as one `.ttc`/`.otc` collection, and the exact file names and weight suffixes
> change between releases. Before running, check the names on the Noto Sans CJK release
> page (e.g. the Sans2.004 release) and adjust the `$faces` list / `--face` indices below
> to match the assets you actually downloaded.

## Inputs

1. The **four Noto Sans CJK faces**. The tool reads either form, so use whichever you
   downloaded:

   - **Per-language OpenType files** (one face each) — place them in this `fonts/` folder:

     | File (example)              | Script               |
     |-----------------------------|----------------------|
     | `NotoSansCJKsc-Regular.otf` | Simplified Chinese   |
     | `NotoSansCJKtc-Regular.otf` | Traditional Chinese  |
     | `NotoSansCJKjp-Regular.otf` | Japanese             |
     | `NotoSansCJKkr-Regular.otf` | Korean               |

   - **The `.ttc`/`.otc` collection** (all faces in one file) — place it here and select
     each face with `--face <n>`. List the faces the tool sees by running it once and
     reading the "Source is a collection of N faces" line, or check the release notes for
     the face order.

2. `subset.txt` — a UTF-8 text file in this folder whose **characters** are the subset
   to keep. Put every character you need in it (one long string, or many lines — white
   space and line breaks are ignored). The subset always keeps `.notdef` (glyph 0).

## Run (PowerShell, from the repository root)

```powershell
$repo   = "C:\Users\aruns\Documents\Chuvadi\chuvadi-scaffold\chuvadi"
$fonts  = Join-Path $repo "fonts"
$subset = Join-Path $fonts "subset.txt"
$outDir = Join-Path $fonts "subset-out"
New-Item -ItemType Directory -Force -Path $outDir | Out-Null

$faces = @(
    "NotoSansCJKsc-Regular.otf",
    "NotoSansCJKtc-Regular.otf",
    "NotoSansCJKjp-Regular.otf",
    "NotoSansCJKkr-Regular.otf"
)

foreach ($face in $faces) {
    $in  = Join-Path $fonts $face
    $out = Join-Path $outDir ($face -replace '\.otf$', '-Subset.otf')
    $name = [System.IO.Path]::GetFileNameWithoutExtension($out)
    dotnet run --project (Join-Path $repo "tools\Chuvadi.Pdf.Tools.CjkSubset") -c Release -- `
        $in $out --text $subset --name $name
}
```

Each run prints a one-line report: how many code points were requested, how many the
face actually maps, how many glyphs the subset kept, and the output size. Code points a
face does not map are skipped (the four faces share most CJK ideographs but differ on
region-specific forms, so the "skipped" count varies by face — that is expected).

## Options

```
chuvadi-cjk-subset <input.otf> <output.otf> [options]

  --text <file>        UTF-8 file whose distinct characters define the subset.
  --chars <string>     Characters given directly on the command line.
  --codepoints <list>  Decimal or hex code points (U+4E00, 0x4E00, 19968),
                       separated by commas or spaces.
  --name <ps-name>     Output PostScript/OpenType name (default: output file stem).
  --face <n>           Face index of a .ttc/.otc collection (default 0).
  --bold               Flag the output font bold.
  --italic             Flag the output font italic.
```

To subset the four faces of a single `.ttc` (face order per the release), point every run
at the collection and vary `--face`:

```powershell
$ttc = Join-Path $fonts "NotoSansCJK-Regular.ttc"
0..3 | ForEach-Object {
    $out = Join-Path $outDir ("NotoSansCJK-face$_-Subset.otf")
    dotnet run --project (Join-Path $repo "tools\Chuvadi.Pdf.Tools.CjkSubset") -c Release -- `
        $ttc $out --text $subset --face $_ --name ("NotoSansCJKSubset$_")
}
```

At least one of `--text`, `--chars`, `--codepoints` is required; they combine.

## Notes

- The input must be a **CFF-based** OpenType font or a collection of them (a `CFF `
  table in the selected face). TrueType (`glyf`) faces are rejected with a clear message.
- `.ttc`/`.otc` collections are read directly; `--face` selects the face.
- The output is a minimal, self-contained OTTO font: `head`, `hhea`, `hmtx`, `maxp`,
  `cmap`, `name`, `OS/2`, `post`, and the subsetted `CFF ` table. The subset `CFF ` is
  CID-keyed (each kept glyph's CID is its glyph id in the source), and the cmap maps
  each requested character to its glyph in the subset.
- The subsetter and its output are validated in
  `tests/Chuvadi.Pdf.Tools.CjkSubset.Tests` against the CID-keyed and name-keyed CFF
  conformance fixtures.
