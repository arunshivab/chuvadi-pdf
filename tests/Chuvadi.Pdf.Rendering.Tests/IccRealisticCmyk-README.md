# Realistic CMYK ICC check — TEST-ONLY data (not committed, not bundled)

`IccRealisticCmyk337Tests.IsoCoatedV2_BeforeAfter_WhenProvided` renders a CMYK
swatch page twice — once with a **real** CMYK ICC profile applied, once with the
pre-ICC subtractive math — and writes `icc-realistic-cmyk-before.png` and
`icc-realistic-cmyk-after.png` for visual review. It asserts the real profile
shifts the rendered colour away from the math.

The profile is **supplied out-of-band by the developer and is never committed or
bundled** in this repository, exactly like the HarfBuzz corpus and the planned
JPEG 2000 corpus (D-443). The test **skips cleanly** (passes, does nothing) when
the profile is not provided, so CI is unaffected.

## How to provide it

1. Set `CHUVADI_ICC_CMYK` to the absolute path of a CMYK `.icc` profile.
2. Optionally set `CHUVADI_ICC_OUT` to the folder for the two PNGs (defaults to
   the folder that holds the profile).
3. Run only this test:
   `dotnet test tests/Chuvadi.Pdf.Rendering.Tests --filter FullyQualifiedName~IccRealisticCmyk337Tests`

## Recommended profile and its licence

**ECI "ISO Coated v2 (ECI)"**, file name **`ISOcoated_v2_eci.icc`**, inside the
package **`eci_offset_2009.zip`** from the European Color Initiative:

- Download page: the ECI downloads page (`https://eci.org`, "Downloads" →
  "Old versions of offset profiles"); direct archive
  `https://eci.org/lib/exe/eci_offset_2009.zip` (dated 2009-05-29, ~16.6 MB).

- **Licence (HEIDELBERG):** this profile is distributed under the HEIDELBERG
  licence, which grants **"free distribution and use of the PROFILES"**, allows
  redistribution and transfer of the right of use, **prohibits charging any
  remuneration** for distribution, and **prohibits editing** the profile or
  changing its tags. Our use — downloading it, using it unmodified for local
  testing, never selling it, never charging for it, never editing it — is within
  these terms. (Verified via the Debian `icc-profiles` package copyright, which
  catalogues `ISOcoated_v2_eci.icc` / `ISOcoated_v2_300_eci.icc` under the
  HEIDELBERG licence.)

Any other freely redistributable CMYK profile works too; record its source and
licence here if a different one is used. Do not use Adobe's bundled profiles
(e.g. "U.S. Web Coated (SWOP) v2") — their licence restricts redistribution.

**Do not commit the `.icc` file or the generated PNGs to the repository.**
