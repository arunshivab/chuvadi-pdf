# Third-party notices — Chuvadi.Pdf.Fonts.Cjk

This opt-in package bundles **subset** CJK fallback faces derived from **Noto Sans
CJK**. The subsets are produced by Chuvadi's own subsetter (see `fonts/README.md`),
trimming each regional face to its Adobe ordering's character set; no Noto code is
used, only the font data, which is redistributed under the SIL Open Font License
1.1. The full licence text is in `OFL-1.1.txt` (shipped under `licenses/` in the
NuGet package).

> OFL 1.1 permits bundling in, and redistribution with, commercial software. The
> font (original or subset) is never sold on its own, and the Reserved Font Names
> are not used for the derived subsets' internal names.

## Noto Sans CJK

- **Copyright** 2014–2021 Adobe (https://www.adobe.com/), with Reserved Font Name
  "Noto". "Noto" is a trademark of Google LLC.
- **Source:** https://github.com/notofonts/noto-cjk
- **Version:** Noto Sans CJK v2.004 (newest official Sans release)
- **Release tag:** `Sans2.004`
- **Licence:** SIL Open Font License, Version 1.1 — see `OFL-1.1.txt`.

### Bundled subsets and their source fonts

| Adobe ordering | Source face (Sans2.004 release) | Bundled resource          | SHA-256 of source face |
|----------------|---------------------------------|---------------------------|------------------------|
| Adobe-Japan1   | `NotoSansCJKjp-Regular.otf`     | `noto-sans-cjk-jp.otf`    | `<record at fetch>`    |
| Adobe-GB1      | `NotoSansCJKsc-Regular.otf`     | `noto-sans-cjk-sc.otf`    | `<record at fetch>`    |
| Adobe-CNS1     | `NotoSansCJKtc-Regular.otf`     | `noto-sans-cjk-tc.otf`    | `<record at fetch>`    |
| Adobe-Korea1   | `NotoSansCJKkr-Regular.otf`     | `noto-sans-cjk-kr.otf`    | `<record at fetch>`    |

These four language-specific Regular OTFs ship inside the `Sans2.004` release's OTF
bundle. The exact asset/zip name on the release page must be confirmed at fetch time
(the cloud build that produced this scaffold cannot browse the release page); see
`fonts/README.md`. Record the SHA-256 of each **source** face above when fetched, so
the subsetter's input is pinned; `fonts/README.md` records the SHA-256 of each
**subset** resource actually bundled.

The subset `.otf` resources are committed here as **ordinary git files** (not Git
LFS): four Regular subsets, together roughly 25–30 MB, committed once (Noto updates
rarely) so the package and its build stay self-contained.

The `OFL-1.1.txt` shipped here must equal the licence text from the `Sans2.004`
release verbatim; it is reproduced in this repository and should be confirmed equal
to the release's `LICENSE` when the faces are fetched.
