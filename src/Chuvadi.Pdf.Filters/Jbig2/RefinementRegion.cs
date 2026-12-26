// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  ITU-T T.88 (JBIG2) §6.3 — generic refinement region decoding procedure
//        (§6.3.5.3 templates Figures 12-13, §6.3.5.5/6 TPGR typical prediction,
//        Figures 14-16). CLEAN-ROOM: templates read from the spec figures; no
//        third-party JBIG2 source consulted.
// PROVENANCE: template pixel sets transcribed from ITU-T Rec. T.88 (02/2000),
//        file T-REC-T.88-200002-S-E.pdf, Figures 12-16 (pages 20-23),
//        SHA-256 a94850aa659f4c5267051d1e17081dc4ffd04531c3d659c6bc2835802035ec69.
// PHASE: 3.37.0 — JBIG2 generic refinement (used by REFAGG symbol refinement and
//        SBREFINE text-region refinement).
//
// §6.3.5.3 states the context-gathering order "is not standardised, but must be
// consistent and independent of the location of the AT pixels": only the SET of
// template pixels affects interoperability, not the bit order. This code gathers the
// coding (GRREG) pixels then the reference (GRREFERENCE) pixels, most-significant bit
// first; encode and decode share that order and round-trip exactly. (As a cross-check
// the computed SLTP context for GRTEMPLATE 1 is 8 = the spec's "GR0000001000",
// Figure 15.) Out-of-bounds references are 0 for both bitmaps (§6.3.5.2).

using System;
using Chuvadi.Pdf.Primitives;

namespace Chuvadi.Pdf.Filters.Jbig2;

/// <summary>
/// Generic refinement-region coding (ITU-T T.88 §6.3): decodes — and, for round-trip
/// support, re-encodes — a bilevel bitmap from a reference bitmap using one of the two
/// refinement templates and optional TPGR typical prediction.
/// </summary>
internal static class RefinementRegion
{
    /// <summary>Nominal AT-pixel positions for GRTEMPLATE 0 (RA1 then RA2); empty for template 1.</summary>
    /// <param name="template">GRTEMPLATE index, 0 or 1.</param>
    /// <returns>The default adaptive-template pixel offsets.</returns>
    internal static TemplatePixel[] DefaultAt(int template)
    {
        return template == 0
            ? new[] { new TemplatePixel(-1, -1), new TemplatePixel(-1, -1) }
            : Array.Empty<TemplatePixel>();
    }

    /// <summary>Number of context-state entries required for a refinement template.</summary>
    /// <param name="template">GRTEMPLATE index, 0 or 1.</param>
    /// <returns>The size the caller's context array must have.</returns>
    internal static int ContextSize(int template)
    {
        return template == 0 ? 1 << 13 : 1 << 10;
    }

    /// <summary>
    /// Decodes a refinement-region bitmap (T.88 §6.3.5).
    /// </summary>
    /// <param name="mq">The arithmetic decoder positioned at the region data.</param>
    /// <param name="cx">Context-state array sized by <see cref="ContextSize"/>.</param>
    /// <param name="width">Region width (GRW).</param>
    /// <param name="height">Region height (GRH).</param>
    /// <param name="template">GRTEMPLATE index, 0 or 1.</param>
    /// <param name="reference">The reference bitmap (GRREFERENCE).</param>
    /// <param name="dx">Reference X offset (GRREFERENCEDX).</param>
    /// <param name="dy">Reference Y offset (GRREFERENCEDY).</param>
    /// <param name="tpgron">Whether TPGR typical prediction is enabled.</param>
    /// <param name="at">AT pixels (RA1, RA2) for template 0; ignored for template 1.</param>
    /// <returns>The decoded bitmap.</returns>
    internal static Jbig2Bitmap Decode(
        MQDecoder mq, byte[] cx, int width, int height, int template,
        Jbig2Bitmap reference, int dx, int dy, bool tpgron, TemplatePixel[] at)
    {
        ArgumentNullException.ThrowIfNull(mq);
        ArgumentNullException.ThrowIfNull(cx);
        ArgumentNullException.ThrowIfNull(reference);
        ArgumentNullException.ThrowIfNull(at);

        TemplatePixel[] coding = CodingTemplate(template, at);
        TemplatePixel[] referenceTemplate = ReferenceTemplate(template, at);
        int sltp = SltpContext(coding, referenceTemplate);
        Jbig2Bitmap bitmap = new Jbig2Bitmap(width, height);
        bool ltp = false;

        for (int y = 0; y < height; y++)
        {
            if ((y & 63) == 0)
            {
                PdfWorkScope.ThrowIfCancellationRequested();
            }

            if (tpgron)
            {
                ltp ^= mq.Decode(cx, sltp) == 1;
            }

            for (int x = 0; x < width; x++)
            {
                if (tpgron && ltp && ReferenceNeighbourhoodUniform(reference, x - dx, y - dy, out int predicted))
                {
                    bitmap.Set(x, y, predicted);
                    continue;
                }

                int context = GatherContext(bitmap, reference, coding, referenceTemplate, x, y, dx, dy);
                bitmap.Set(x, y, mq.Decode(cx, context));
            }
        }

        return bitmap;
    }

    /// <summary>
    /// Encodes a refinement-region bitmap — the exact inverse of <see cref="Decode"/>.
    /// A row is coded as typical (TPGR) only when every pixel is predictable and equals
    /// its prediction; otherwise every pixel of the row is coded explicitly.
    /// </summary>
    /// <param name="bitmap">The bitmap to encode.</param>
    /// <param name="template">GRTEMPLATE index, 0 or 1.</param>
    /// <param name="reference">The reference bitmap.</param>
    /// <param name="dx">Reference X offset.</param>
    /// <param name="dy">Reference Y offset.</param>
    /// <param name="tpgron">Whether TPGR typical prediction is enabled.</param>
    /// <param name="at">AT pixels (RA1, RA2) for template 0; ignored for template 1.</param>
    /// <returns>The arithmetic-coded bytes.</returns>
    internal static byte[] Encode(
        Jbig2Bitmap bitmap, int template, Jbig2Bitmap reference, int dx, int dy, bool tpgron, TemplatePixel[] at)
    {
        ArgumentNullException.ThrowIfNull(bitmap);

        MQEncoder mq = new MQEncoder();
        byte[] cx = new byte[ContextSize(template)];
        EncodeInto(mq, cx, bitmap, template, reference, dx, dy, tpgron, at);
        return mq.Flush();
    }

    /// <summary>
    /// Encodes a refinement bitmap onto an existing encoder and context array (the exact
    /// inverse of <see cref="Decode"/>), without flushing, so refinement data can be
    /// interleaved with other arithmetic data on one stream.
    /// </summary>
    /// <param name="mq">The encoder to write onto.</param>
    /// <param name="cx">Context-state array sized by <see cref="ContextSize"/>.</param>
    /// <param name="bitmap">The bitmap to encode.</param>
    /// <param name="template">GRTEMPLATE index, 0 or 1.</param>
    /// <param name="reference">The reference bitmap.</param>
    /// <param name="dx">Reference X offset.</param>
    /// <param name="dy">Reference Y offset.</param>
    /// <param name="tpgron">Whether TPGR typical prediction is enabled.</param>
    /// <param name="at">AT pixels (RA1, RA2) for template 0; ignored for template 1.</param>
    internal static void EncodeInto(
        MQEncoder mq, byte[] cx, Jbig2Bitmap bitmap, int template,
        Jbig2Bitmap reference, int dx, int dy, bool tpgron, TemplatePixel[] at)
    {
        ArgumentNullException.ThrowIfNull(mq);
        ArgumentNullException.ThrowIfNull(cx);
        ArgumentNullException.ThrowIfNull(bitmap);
        ArgumentNullException.ThrowIfNull(reference);
        ArgumentNullException.ThrowIfNull(at);

        TemplatePixel[] coding = CodingTemplate(template, at);
        TemplatePixel[] referenceTemplate = ReferenceTemplate(template, at);
        int sltp = SltpContext(coding, referenceTemplate);
        bool ltp = false;

        for (int y = 0; y < bitmap.Height; y++)
        {
            bool typical = tpgron && RowIsTypical(bitmap, reference, dx, dy, y);
            if (tpgron)
            {
                mq.Encode(cx, sltp, typical != ltp ? 1 : 0);
                ltp = typical;
            }

            for (int x = 0; x < bitmap.Width; x++)
            {
                if (tpgron && ltp)
                {
                    continue; // Every pixel of a typical row is predictable (see RowIsTypical).
                }

                int context = GatherContext(bitmap, reference, coding, referenceTemplate, x, y, dx, dy);
                mq.Encode(cx, context, bitmap.Get(x, y));
            }
        }
    }

    // The coding (GRREG) template pixels for the given GRTEMPLATE (§6.3.5.3, Figures 12-13).
    private static TemplatePixel[] CodingTemplate(int template, TemplatePixel[] at)
    {
        return template == 0
            ? new[]
            {
                new TemplatePixel(0, -1), new TemplatePixel(1, -1), new TemplatePixel(-1, 0),
                at.Length > 0 ? at[0] : new TemplatePixel(-1, -1),
            }
            : new[]
            {
                new TemplatePixel(-1, -1), new TemplatePixel(0, -1), new TemplatePixel(1, -1),
                new TemplatePixel(-1, 0),
            };
    }

    // The reference (GRREFERENCE) template pixels for the given GRTEMPLATE (§6.3.5.3).
    private static TemplatePixel[] ReferenceTemplate(int template, TemplatePixel[] at)
    {
        return template == 0
            ? new[]
            {
                new TemplatePixel(0, -1), new TemplatePixel(1, -1),
                new TemplatePixel(-1, 0), new TemplatePixel(0, 0), new TemplatePixel(1, 0),
                new TemplatePixel(-1, 1), new TemplatePixel(0, 1), new TemplatePixel(1, 1),
                at.Length > 1 ? at[1] : new TemplatePixel(-1, -1),
            }
            : new[]
            {
                new TemplatePixel(0, -1),
                new TemplatePixel(-1, 0), new TemplatePixel(0, 0), new TemplatePixel(1, 0),
                new TemplatePixel(0, 1), new TemplatePixel(1, 1),
            };
    }

    // Gathers the context: coding pixels from the bitmap, then reference pixels from the
    // reference bitmap at the (dx, dy) offset, most-significant bit first.
    private static int GatherContext(
        Jbig2Bitmap bitmap, Jbig2Bitmap reference, TemplatePixel[] coding, TemplatePixel[] referenceTemplate,
        int x, int y, int dx, int dy)
    {
        int context = 0;
        for (int i = 0; i < coding.Length; i++)
        {
            context = (context << 1) | bitmap.Get(x + coding[i].Dx, y + coding[i].Dy);
        }

        for (int i = 0; i < referenceTemplate.Length; i++)
        {
            context = (context << 1) | reference.Get(x - dx + referenceTemplate[i].Dx, y - dy + referenceTemplate[i].Dy);
        }

        return context;
    }

    // The SLTP pseudo-context (§6.3.5.6): all template pixels 0 except the reference pixel
    // at (0, 0), which is 1 (Figures 14-15), formed with the same gathering order.
    private static int SltpContext(TemplatePixel[] coding, TemplatePixel[] referenceTemplate)
    {
        int context = 0;
        for (int i = 0; i < coding.Length; i++)
        {
            context <<= 1;
        }

        for (int i = 0; i < referenceTemplate.Length; i++)
        {
            int bit = referenceTemplate[i].Dx == 0 && referenceTemplate[i].Dy == 0 ? 1 : 0;
            context = (context << 1) | bit;
        }

        return context;
    }

    // True when the 3x3 reference array centred at (rx, ry) is uniform; its value is predicted.
    private static bool ReferenceNeighbourhoodUniform(Jbig2Bitmap reference, int rx, int ry, out int value)
    {
        value = reference.Get(rx, ry);
        for (int oy = -1; oy <= 1; oy++)
        {
            for (int ox = -1; ox <= 1; ox++)
            {
                if (reference.Get(rx + ox, ry + oy) != value)
                {
                    return false;
                }
            }
        }

        return true;
    }

    // True when every pixel of row y is TPGR-predictable and equals its predicted value.
    private static bool RowIsTypical(Jbig2Bitmap bitmap, Jbig2Bitmap reference, int dx, int dy, int y)
    {
        for (int x = 0; x < bitmap.Width; x++)
        {
            if (!ReferenceNeighbourhoodUniform(reference, x - dx, y - dy, out int predicted) || predicted != bitmap.Get(x, y))
            {
                return false;
            }
        }

        return true;
    }
}
