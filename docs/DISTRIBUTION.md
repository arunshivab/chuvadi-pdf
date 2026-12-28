# Distributing Chuvadi

## Principle

Chuvadi is a **general-purpose PDF library built for the whole world to use.**
It is not designed, shaped, or packaged around any single consumer. Applications
that use it — including the Chuvadi Reader — are downstream consumers like any
other, and their needs do not drive the library's public surface or its
packaging. Every packaging decision here assumes an anonymous developer
somewhere pulling Chuvadi to build something we will never see.

That framing is deliberate: it keeps the modules cohesive, the dependencies
honest (zero external NuGet dependencies in `src/`), and the public API stable
for everyone rather than convenient for one app.

## What ships

The library is **35 packable `src/` projects** — 34 modules plus the
`Chuvadi.Pdf` meta-package. (`Chuvadi.Pdf.Fonts.Cjk` is held out of 3.38.0 —
`IsPackable=false` — because it bundles no faces yet; the
`RenderOptions.CjkFallbackFont` API ships in `Chuvadi.Pdf.Fonts.Rendering`, and
consumers supply their own `FallbackFont` until the subset faces are added.) Each
module is published as its own package, so a consumer can take exactly what they
need:

- **Object model and read/write core** — `Chuvadi.Pdf.Primitives`,
  `Chuvadi.Pdf.Objects`, `Chuvadi.Pdf.IO`, `Chuvadi.Pdf.Documents`,
  `Chuvadi.Pdf.Encryption`, `Chuvadi.Cryptography`.
- **Content, fonts, and colour primitives** — `Chuvadi.Pdf.Filters`,
  `Chuvadi.Pdf.Content`, `Chuvadi.Pdf.Graphics`, `Chuvadi.Pdf.Color`,
  `Chuvadi.Pdf.Images`, `Chuvadi.Pdf.Fonts`, `Chuvadi.Pdf.Fonts.Rendering`,
  `Chuvadi.Pdf.Fonts.Woff2`.
- **Text and rendering** — `Chuvadi.Pdf.Text`, `Chuvadi.Pdf.Text.Shaping`,
  `Chuvadi.Pdf.Rendering.Walking`, `Chuvadi.Pdf.Rendering.DisplayList`,
  `Chuvadi.Pdf.Rendering.Raster`, `Chuvadi.Pdf.Rendering`, `Chuvadi.Pdf.Svg`.
- **Higher-level operations** — `Chuvadi.Pdf.Authoring`, `Chuvadi.Pdf.Operations`,
  `Chuvadi.Pdf.Annotations`, `Chuvadi.Pdf.Forms`, `Chuvadi.Pdf.Xfa`,
  `Chuvadi.Pdf.Redaction`, `Chuvadi.Pdf.Watermark`, `Chuvadi.Pdf.Signatures`,
  `Chuvadi.Pdf.PdfA`, `Chuvadi.Pdf.Reader`.
- **`Chuvadi.Pdf`** — a convenience **meta-package**. It has no code of its own;
  installing it pulls in the stack as dependencies, so a consumer who just wants
  "the PDF library" runs one command: `dotnet add package Chuvadi.Pdf`.

`Chuvadi.Pdf.Rendering.Wpf` targets `net10.0-windows` and is a separate,
Windows-only package. It is **not** referenced by the `Chuvadi.Pdf`
meta-package, so the meta-package stays cross-platform.

Not packed: tests, examples, `tools/Chuvadi.Pdf.Cli`, and benchmarks — all marked
`IsPackable=false`.

## Versioning

One version for the whole library (mono-versioning). All packages are stamped
with the same `-p:Version=x.y.z`, which makes the inter-package dependency
versions line up automatically (a `ProjectReference` becomes a package
dependency at the same version). This matches the `git tag vX.Y.Z` release flow.
The current released version is **3.38.0**.

## Release checklist (every release)

The order matters: the CHANGELOG date and the version strings must already be
in the commit that the tag points at, and `pack.ps1` packs **only** a clean
checkout whose `HEAD` is the tag (it refuses a dirty tree or an untagged
commit). So date and bump **first**, merge, **then** tag, **then** pack from the
tag — never pack before the tag exists (D-535).

1. **Date the CHANGELOG heading.** Change the top section from
   `## [X.Y.Z] - Unreleased` to `## [X.Y.Z] - <tag date, YYYY-MM-DD>`. The
   heading must never ship as `Unreleased` (v3.35.0 did, by mistake). The date
   is the day the tag is created.
2. **Bump the version strings in this file** — the "current released version"
   line above and the `vX.Y.Z` / `-Version X.Y.Z` values in the block below —
   to the version being released.
3. **Commit steps 1–2 and merge to `main`.** This merged commit is the one you
   tag; its tree already carries the dated CHANGELOG and bumped versions.
4. **Tag the merged commit, then pack from the tag** (below).

## Build and publish (local feeds)

Chuvadi currently publishes to **local folder feeds only, not nuget.org.**
From the repository root. The dated-CHANGELOG/version commit is already on
`main` (checklist steps 1–3); now tag that commit and build **from the tag**, so
the published packages are provably the exact tagged commit — never a later edit
that slipped in before the pack.

```powershell
# 1. Tag the merged main commit with a signed, annotated tag, and push it.
git tag -s v3.38.0 -m "Chuvadi v3.38.0"
git push origin v3.38.0

# 2. Check out the tag (detached) and produce every package at that version.
#    pack.ps1 cleans bin/obj, builds Release, runs the full test suite, then
#    packs — so the .nupkg bytes come from the tagged commit, not the branch.
#    Pass the previous release as the baseline so SDK package validation fails
#    the pack on any unintended public API break. A brand-new package has no
#    baseline and is exempt only while it is listed in both $brandNewPackages
#    (build\pack.ps1) and Directory.Build.props (D-1029).
git checkout v3.38.0
.\build\pack.ps1 -Version 3.38.0 -BaselineVersion 3.37.1 -BaselineDir C:\Users\aruns\Documents\local-nuget
#    -> artifacts\nupkg\*.nupkg   (all packages at 3.38.0)

# 3. Publish by FLAT-COPYING the .nupkg files into each local feed.
#    Do NOT use `dotnet nuget push` for the local feeds — it creates a
#    hierarchical id/version layout that the flat-feed consumers do not expect.
Copy-Item artifacts\nupkg\*.nupkg "C:\Users\aruns\Documents\local-nuget\" -Force
Copy-Item artifacts\nupkg\*.nupkg "C:\Users\aruns\Documents\ChuvadiReader\ChuvadiReader\localpackages\" -Force

# 4. Return to your working branch.
git checkout -
```

`pack.ps1` cleans `bin`/`obj`, builds Release, runs the full test suite (pass
`-NoTest` to skip), then packs the solution. The version passed to `pack.ps1`
must match the tag, so the package version and the tag never drift apart.

> The meta-package must be in the solution for the solution-level pack to
> include it. It is already registered in `Chuvadi.slnx`.

## Public nuget.org publishing — not done (D-727)

**Chuvadi is distributed commercially and is not published to nuget.org.** There
is no public-push step: distribution is the two local folder feeds above
(produced by `build\pack.ps1` and flat-copied in) plus the GitHub release assets
attached by `build\release-assets.ps1`. Consumers restore from the local feeds,
not from a public source.

`build\publish.ps1` (which previously pushed to nuget.org) is disabled: running
it refuses with a message pointing here. It is kept only so the removal is
visible in history; do not re-enable a public push without an explicit decision
from Arun.
