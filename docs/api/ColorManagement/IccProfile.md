# IccProfile

**Class** in `Chuvadi.Pdf.ColorManagement` (ColorManagement)

Parsed ICC color profile. Provides a `ToSrgb` method to convert source-space color tuples to sRGB.

```csharp
public sealed class IccProfile
```

## Remarks

Tag types supported: `desc`, `XYZ` (XYZType colorants), `curv` and `para` (tone curves), and the tag-based 8/16-bit lookup tables `mft1` (lut8Type) / `mft2` (lut16Type) for A2B0. The lut path runs the full input-table → multidimensional CLUT (multilinear interpolation) → output-table pipeline and decodes the PCS result (Lab or XYZ) to sRGB.  

 For a matrix/TRC RGB profile the colorant matrix (`rXYZ`/`gXYZ`/ `bXYZ`) and tone curves (`rTRC`/`gTRC`/`bTRC`) are honoured.  

 Modern `mAB` (lutAtoBType) blocks are recognized but not yet evaluated; when the A2B0 tag is `mAB` (or absent) `ToSrgb` returns the pure-math fallback. The legacy 16-bit PCSLAB encoding (lut16Type) and the PCSXYZ u1Fixed15 encoding follow ICC.1:2022 clause 6.3.4.2 and Tables 42/43.

## Properties

### `ColorSpace`

```csharp
IccColorSpace ColorSpace
```

The color space declared by the profile header.

### `Channels`

```csharp
int Channels
```

Number of color channels in the input color space.

## Methods

### `Parse`

__static__

```csharp
static IccProfile Parse(byte[] data)
```

Parses an ICC profile from a byte buffer.

### `ToSrgb`

```csharp
(double R, double G, double B) ToSrgb(ReadOnlySpan<double> input)
```

Converts source-space components to sRGB [0, 1].

---

_Source: [`src/Chuvadi.Pdf.Color/IccProfile.cs`](../../../src/Chuvadi.Pdf.Color/IccProfile.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
