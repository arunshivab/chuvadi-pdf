// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §14.9.4 (replacement text)
// PHASE: 3.38.0 (D-1041) — search reads the replacement text a PDF carries.

namespace Chuvadi.Pdf.Rendering.DisplayList;

/// <summary>
/// One marked-content sequence with an /ActualText: the text that stands for
/// everything shown inside it. Every text op of the sequence shares the instance.
/// </summary>
internal sealed class ActualTextSpan
{
    internal ActualTextSpan(string text)
    {
        Text = text;
    }

    /// <summary>The replacement text; empty when the content stands for nothing.</summary>
    internal string Text { get; }

    /// <summary>
    /// False while the sequence has no EMC. A sequence that is never closed
    /// replaces nothing, as in text extraction.
    /// </summary>
    internal bool IsClosed { get; set; }
}
