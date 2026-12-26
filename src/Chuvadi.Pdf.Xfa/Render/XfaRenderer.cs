// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  XFA 3.3 — template rendering.
// PHASE: LA-23b Phase C — merged, flowed, paginated rendering.

using System;
using System.IO;
using Chuvadi.Pdf.Authoring;
using Chuvadi.Pdf.Documents;
using Chuvadi.Pdf.Xfa.Layout;
using Chuvadi.Pdf.Xfa.Model;
using Chuvadi.Pdf.Xfa.Parse;
using Chuvadi.Pdf.Xfa.Scripting;

namespace Chuvadi.Pdf.Xfa.Render;

/// <summary>
/// Renders a document's XFA template to a new PDF. Positioned and flowed
/// (top-to-bottom, left-right-top-to-bottom) layouts are supported; datasets
/// values are merged into bound fields; flowed content paginates across
/// content areas and pages per the page set's occurrence rules, honoring
/// forced breaks.
/// </summary>
public static class XfaRenderer
{
    /// <summary>
    /// Opens a PDF so that XFA "just works": a dynamic XFA document (catalog
    /// <c>/NeedsRendering true</c>, whose page content is a placeholder) is
    /// composed through <see cref="Render"/> and the composed static document
    /// is returned; every other document — hybrid and static XFA included,
    /// whose real content already lives in pages and widget appearances —
    /// comes back exactly as <see cref="PdfDocument.Open(Stream, bool)"/>
    /// returns it. A dynamic document whose template cannot be composed falls
    /// back to the original document rather than failing the open.
    /// </summary>
    /// <param name="input">The stream holding the PDF.</param>
    /// <param name="leaveOpen">
    /// Whether <paramref name="input"/> is left open when the returned
    /// document is disposed (or, for a composed document, after composition).
    /// </param>
    /// <param name="options">
    /// Rendering options for the dynamic composition, or null for
    /// <see cref="XfaRenderOptions.Default"/> (scripts run in Full mode).
    /// </param>
    /// <returns>The opened document, composed when it was dynamic XFA.</returns>
    public static PdfDocument OpenComposed(
        Stream input, bool leaveOpen = false, XfaRenderOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(input);

        PdfDocument document = PdfDocument.Open(input, leaveOpen);
        if (document.XfaKind != XfaKind.Dynamic)
        {
            return document;
        }

        MemoryStream composed = new MemoryStream();
        try
        {
            Render(composed, document, options ?? XfaRenderOptions.Default);
        }
        catch (XfaRenderException)
        {
            // No usable template: the placeholder document is still a valid
            // PDF, so the open succeeds with what the file actually carries.
            composed.Dispose();
            return document;
        }
        catch
        {
            // Unexpected failure: dispose what this call opened, then let the
            // caller see the original exception.
            composed.Dispose();
            document.Dispose();
            throw;
        }

        document.Dispose();
        composed.Position = 0;
        return PdfDocument.Open(composed, leaveOpen: false);
    }

    /// <summary>
    /// Renders the XFA template of <paramref name="document"/> to a new PDF
    /// written to <paramref name="output"/>.
    /// </summary>
    /// <param name="output">The destination stream for the rendered PDF.</param>
    /// <param name="document">The source document; must contain an XFA template.</param>
    /// <param name="options">Rendering options.</param>
    /// <exception cref="ArgumentNullException">A required argument is null.</exception>
    /// <exception cref="XfaRenderException">The document has no usable XFA template.</exception>
    public static void Render(Stream output, PdfDocument document, XfaRenderOptions options)
    {
        PdfWriteGuard.Run(new[] { document }, "rendered", () =>
        {
            ArgumentNullException.ThrowIfNull(output);
            ArgumentNullException.ThrowIfNull(document);
            ArgumentNullException.ThrowIfNull(options);

            XfaPackets? packets = document.Xfa;
            if (packets?.Template is null)
            {
                throw new XfaRenderException("The document does not contain an XFA template packet.");
            }

            XfaSubform root = XfaTemplateParser.Parse(packets.Template.Xml)
                ?? throw new XfaRenderException("The XFA template does not contain a root subform.");

            // Merge datasets values into the template fields so bound fields render
            // their actual values rather than the (usually empty) template defaults.
            XfaDataMerge.Apply(root, packets.DataFields);

            // Run embedded scripts per the requested mode. Scripts execute after the
            // data merge so they observe merged values, and before pagination so the
            // computed values flow through layout. Each script fails soft.
            RunScripts(root, options.ScriptMode, options.ScriptDiagnostics);

            // 3.37.0 (backlog #80): enable the bundled LiPi faces so form text in
            // Tamil/Indic (and other non-WinAnsi scripts) renders with real glyphs
            // instead of '?'. WinAnsi text is unaffected — it still draws with its
            // standard font; only non-WinAnsi runs route to the LiPi faces.
            PdfDocumentBuilder builder = PdfDocumentBuilder.Create().UseLipiFonts();

            foreach (XfaComposedPage composed in XfaPaginator.Compose(root))
            {
                PageBuilder page = builder.AddPage(ResolvePageSize(composed.Area));
                XfaContentEmitter.Emit(page, composed.Boxes);
            }

            byte[] bytes = builder.ToByteArray();
            output.Write(bytes, 0, bytes.Length);
            return true;
            // D-530: XFA rendering builds a brand-new static PDF (PdfDocumentBuilder
            // above) from the source's XFA template and data; the signed source is
            // read-only and is never rewritten, and the rendered output never carries
            // the source's signature. So there is no signature to invalidate, and the
            // shared signature guard is skipped. (Scope note for Arun: confirm this —
            // XFA render is a derive-new-document path, like rasterizing a page, not a
            // rewrite of the signed file.)
        }, passThrough: ex => ex is XfaRenderException or XfaScriptException, checkSignatures: false);
    }

    private static void RunScripts(XfaSubform root, XfaScriptMode mode, System.Collections.Generic.ICollection<string>? diagnostics)
    {
        if (mode == XfaScriptMode.None)
        {
            return;
        }

        // The budget's cancellation token comes from the ambient work scope, so
        // a caller that wants a time limit passes a token with a timeout.
        System.Threading.CancellationToken token =
            Chuvadi.Pdf.Primitives.PdfWorkScope.Current?.CancellationToken ?? System.Threading.CancellationToken.None;
        XfaScriptHost host = new XfaScriptHost(root, token);

        if (mode == XfaScriptMode.Full)
        {
            XfaScriptRunner.RunInitialize(root, host, diagnostics);
        }

        XfaScriptRunner.RunCalculate(root, host, diagnostics);

        if (mode == XfaScriptMode.Full)
        {
            XfaScriptRunner.RunValidate(root, host, diagnostics);
        }
    }

    private static PageSize ResolvePageSize(XfaPageArea? pageArea)
    {
        if (pageArea?.MediumLong is { } longEdge && pageArea.MediumShort is { } shortEdge)
        {
            double l = longEdge.Points;
            double s = shortEdge.Points;
            return pageArea.Landscape ? new PageSize(l, s) : new PageSize(s, l);
        }

        return PageSize.Letter;
    }
}
