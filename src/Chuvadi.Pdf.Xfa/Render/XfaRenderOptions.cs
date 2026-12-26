// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// PHASE: LA-23b Phase B — public API.

namespace Chuvadi.Pdf.Xfa.Render;

/// <summary>How the renderer treats embedded XFA scripts.</summary>
public enum XfaScriptMode
{
    /// <summary>Do not execute scripts; render the merged/last-saved values.</summary>
    None,

    /// <summary>Execute only calculation scripts, not validations or events.</summary>
    CalculationsOnly,

    /// <summary>Execute calculation, validation, and initialization scripts.</summary>
    Full,
}

/// <summary>Options controlling XFA rendering.</summary>
public sealed class XfaRenderOptions
{
    /// <summary>Gets the default options: full scripting, best-effort rendering.</summary>
    public static XfaRenderOptions Default { get; } = new XfaRenderOptions();

    /// <summary>
    /// Gets or sets a value indicating whether to throw on unsupported template
    /// constructs rather than skipping them. Defaults to <see langword="false"/>.
    /// </summary>
    public bool FailOnUnsupported { get; init; }

    /// <summary>
    /// Gets or sets how embedded scripts are handled. Defaults to
    /// <see cref="XfaScriptMode.None"/> (3.36.0): embedded initialize, calculate
    /// and validate scripts are not run unless <see cref="XfaScriptMode.Full"/>
    /// is set. When scripts run, a per-render budget (one million script steps,
    /// a one-million-character string cap, and the operation's cancellation
    /// token) bounds them; exceeding the budget raises an
    /// <c>XfaScriptException</c>, the remaining scripts are skipped, and the
    /// form renders with the values computed so far.
    /// </summary>
    public XfaScriptMode ScriptMode { get; init; } = XfaScriptMode.None;

    /// <summary>
    /// Gets an optional sink that receives one message for each embedded script
    /// that is skipped because it failed to run or exhausted the per-render
    /// budget (3.37.0, D-434, Tier 0 / XFA-04). Scripts still fail soft — a bad
    /// script never aborts rendering — but a caller that passes a collection
    /// (for example a <see cref="System.Collections.Generic.List{T}"/> of
    /// <see cref="string"/>) is told which scripts were skipped instead of the
    /// skips being silent. Null (the default) keeps the previous silent
    /// behaviour.
    /// </summary>
    public System.Collections.Generic.ICollection<string>? ScriptDiagnostics { get; init; }
}
