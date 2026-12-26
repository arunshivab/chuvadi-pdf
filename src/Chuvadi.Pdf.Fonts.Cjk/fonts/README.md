# Bundled CJK subset faces — production procedure

This folder holds the **subset** Noto Sans CJK Regular faces embedded by
`Chuvadi.Pdf.Fonts.Cjk` (one per Adobe ordering). They are committed as **ordinary
git files** (not Git LFS) — four Regular subsets, together roughly 25–30 MB, added
once (Noto updates rarely) so the package and its build stay self-contained. They
are produced on a developer machine from the Noto release (the cloud build has no
Noto access). Until they are present the folder embeds nothing and
`CjkFallbackFonts.ForOrdering` returns null (the package is a harmless no-op).

Expected files (exact names — the loader matches these suffixes):

| Adobe ordering | File                     | From (Sans2.004 release)        |
|----------------|--------------------------|---------------------------------|
| Adobe-Japan1   | `noto-sans-cjk-jp.otf`   | `NotoSansCJKjp-Regular.otf`     |
| Adobe-GB1      | `noto-sans-cjk-sc.otf`   | `NotoSansCJKsc-Regular.otf`     |
| Adobe-CNS1     | `noto-sans-cjk-tc.otf`   | `NotoSansCJKtc-Regular.otf`     |
| Adobe-Korea1   | `noto-sans-cjk-kr.otf`   | `NotoSansCJKkr-Regular.otf`     |

## Provenance

- Source: https://github.com/notofonts/noto-cjk — release tag **`Sans2.004`**
  (Noto Sans CJK v2.004, the newest official Sans release).
- The four language-specific Regular OTFs above ship inside that release's OTF
  bundle. **Confirm the exact asset/zip filename on the release page**
  https://github.com/notofonts/noto-cjk/releases/tag/Sans2.004 — this scaffold was
  produced in a build environment that cannot browse the release, so the asset name
  in the commands below is the expected one, to verify before running.
- Licence: SIL OFL 1.1 (`../OFL-1.1.txt`). Confirm it equals the release `LICENSE`.

## Subsetter

> **Not yet in the repo.** The subsetter tool (`tools/Chuvadi.Pdf.Tools.CjkSubset`)
> is pending one decision — which engine it wraps (Chuvadi's own CFF subsetter, or a
> dev-only `pyftsubset`); see the cp2 checkpoint notes. The commands below assume the
> C# tool once it lands. Until then this folder stays empty and the package is a
> no-op.

Subsetting uses Chuvadi's own tool, `tools/Chuvadi.Pdf.Tools.CjkSubset` (a small
console app in the repo — see its README). It derives the ordering's covered Unicode
set from the same Adobe CID↔Unicode data the shipped predefined CMaps are built from
(`tools/gen_cjk_cmaps.py`), keeps only those glyphs and the tables the rasterizer
reads, and drops the Reserved Font Name from the subset's internal name. The tool is
built and validated on the developer machine against the real Noto faces; it is not
exercised in the cloud build (no Noto there).

## Exact procedure (PowerShell, run on the dev machine)

Repo path used below: `C:\Users\aruns\Documents\Chuvadi\chuvadi-scaffold\chuvadi`
(the Chuvadi PDF repo, where this package lives).

### 1. Download the release OTF bundle
```powershell
$rel = "https://github.com/notofonts/noto-cjk/releases/download/Sans2.004"
$dl  = "$env:USERPROFILE\Downloads\noto-cjk"
New-Item -ItemType Directory -Force -Path $dl | Out-Null
# Confirm this asset name on the release page first.
Invoke-WebRequest -Uri "$rel/03_NotoSansCJK-OTF.zip" -OutFile "$dl\noto-sans-cjk-otf.zip"
```

### 2. Record the SHA-256 of the downloaded bundle
```powershell
Get-FileHash "$env:USERPROFILE\Downloads\noto-cjk\noto-sans-cjk-otf.zip" -Algorithm SHA256
```

### 3. Extract the four Regular faces
```powershell
$dl = "$env:USERPROFILE\Downloads\noto-cjk"
Expand-Archive -Path "$dl\noto-sans-cjk-otf.zip" -DestinationPath "$dl\otf" -Force
Get-ChildItem -Recurse "$dl\otf" -Filter "NotoSansCJK??-Regular.otf" | Select-Object FullName
```

### 4. Record the SHA-256 of each source face (paste into THIRD-PARTY-NOTICES.md)
```powershell
$otf = "$env:USERPROFILE\Downloads\noto-cjk\otf"
"jp","sc","tc","kr" | ForEach-Object {
    $f = Get-ChildItem -Recurse $otf -Filter "NotoSansCJK$_-Regular.otf" | Select-Object -First 1
    "{0}  {1}" -f (Get-FileHash $f.FullName -Algorithm SHA256).Hash, $f.Name
}
```

### 5. Build the subsetter
```powershell
cd "C:\Users\aruns\Documents\Chuvadi\chuvadi-scaffold\chuvadi"
dotnet build tools\Chuvadi.Pdf.Tools.CjkSubset\Chuvadi.Pdf.Tools.CjkSubset.csproj -c Release
```

### 6. Subset JP
```powershell
cd "C:\Users\aruns\Documents\Chuvadi\chuvadi-scaffold\chuvadi"
$otf = "$env:USERPROFILE\Downloads\noto-cjk\otf"
dotnet run --project tools\Chuvadi.Pdf.Tools.CjkSubset -c Release -- --ordering Japan1 --in (Get-ChildItem -Recurse $otf -Filter "NotoSansCJKjp-Regular.otf").FullName --out src\Chuvadi.Pdf.Fonts.Cjk\fonts\noto-sans-cjk-jp.otf
```

### 7. Subset SC
```powershell
cd "C:\Users\aruns\Documents\Chuvadi\chuvadi-scaffold\chuvadi"
$otf = "$env:USERPROFILE\Downloads\noto-cjk\otf"
dotnet run --project tools\Chuvadi.Pdf.Tools.CjkSubset -c Release -- --ordering GB1 --in (Get-ChildItem -Recurse $otf -Filter "NotoSansCJKsc-Regular.otf").FullName --out src\Chuvadi.Pdf.Fonts.Cjk\fonts\noto-sans-cjk-sc.otf
```

### 8. Subset TC
```powershell
cd "C:\Users\aruns\Documents\Chuvadi\chuvadi-scaffold\chuvadi"
$otf = "$env:USERPROFILE\Downloads\noto-cjk\otf"
dotnet run --project tools\Chuvadi.Pdf.Tools.CjkSubset -c Release -- --ordering CNS1 --in (Get-ChildItem -Recurse $otf -Filter "NotoSansCJKtc-Regular.otf").FullName --out src\Chuvadi.Pdf.Fonts.Cjk\fonts\noto-sans-cjk-tc.otf
```

### 9. Subset KR
```powershell
cd "C:\Users\aruns\Documents\Chuvadi\chuvadi-scaffold\chuvadi"
$otf = "$env:USERPROFILE\Downloads\noto-cjk\otf"
dotnet run --project tools\Chuvadi.Pdf.Tools.CjkSubset -c Release -- --ordering Korea1 --in (Get-ChildItem -Recurse $otf -Filter "NotoSansCJKkr-Regular.otf").FullName --out src\Chuvadi.Pdf.Fonts.Cjk\fonts\noto-sans-cjk-kr.otf
```

### 10. Record the SHA-256 of each bundled subset (paste into THIRD-PARTY-NOTICES.md)
```powershell
cd "C:\Users\aruns\Documents\Chuvadi\chuvadi-scaffold\chuvadi"
Get-ChildItem src\Chuvadi.Pdf.Fonts.Cjk\fonts\*.otf | ForEach-Object {
    "{0}  {1}" -f (Get-FileHash $_.FullName -Algorithm SHA256).Hash, $_.Name
}
```

### 11. Rebuild — the faces are now embedded
```powershell
cd "C:\Users\aruns\Documents\Chuvadi\chuvadi-scaffold\chuvadi"
dotnet build src\Chuvadi.Pdf.Fonts.Cjk\Chuvadi.Pdf.Fonts.Cjk.csproj -c Release
```
