// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §11.4.7 — Group colour space
// PHASE: 3.37.0 — #68 (D-457) CMYK transparency-group compositing

namespace Chuvadi.Pdf.Rendering.Raster;

/// <summary>
/// The colour space a transparency group's objects are blended and composited
/// in (PDF 32000-1:2008 §11.4.7, the group's <c>/CS</c> entry). Decides whether
/// a layered group accumulates in RGB (the default) or in CMYK, so that
/// per-channel separable blend modes act on the declared components.
/// Since 3.37.0 (#68).
/// </summary>
public enum GroupBlendSpace
{
    /// <summary>
    /// The group composites in RGB. This is the default for every group whose
    /// <c>/CS</c> is absent, DeviceGray, DeviceRGB or any three-component space,
    /// and matches the behaviour of every release before 3.37.0.
    /// </summary>
    Rgb = 0,

    /// <summary>
    /// The group composites in CMYK: its interior objects accumulate in a CMYK
    /// buffer and separable blend modes act per cyan/magenta/yellow/key channel,
    /// converting to RGB only at the group boundary. Selected when the group's
    /// <c>/CS</c> is DeviceCMYK or an ICCBased space with four components.
    /// </summary>
    Cmyk = 1,
}
