// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §7.7.2 — Document Catalog
//        PDF 32000-1:2008 §14.3.3 — Document information dictionary
//        PDF 32000-1:2008 §7.9.4 — Date strings
//        PDF 32000-1:2008 §7.6 — Encryption
// PHASE: Phase 1 — Chuvadi.Pdf.Documents
// High-level document model over a PdfReader.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Chuvadi.Pdf.Encryption;
using Chuvadi.Pdf.Filters;
using Chuvadi.Pdf.IO;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Primitives;

namespace Chuvadi.Pdf.Documents;

/// <summary>
/// Represents an opened PDF document.
/// </summary>
/// <remarks>
/// <see cref="PdfDocument"/> wraps a <see cref="PdfReader"/> and exposes
/// the document-level object model: pages, metadata, and the document catalog.
///
/// Open a document with <see cref="Open(Stream, bool)"/> or
/// <see cref="Open(string)"/> on desktop runtimes, or
/// <see cref="OpenAsync(Stream, CancellationToken)"/> /
/// <see cref="OpenAsync(string, CancellationToken)"/> on WebAssembly or
/// any caller that needs to integrate with asynchronous I/O. Dispose the
/// document when finished — it owns the underlying reader and stream.
///
/// A <see cref="PdfDocument"/> is not safe for concurrent use: it loads
/// objects and pages on demand into plain caches and reads through one
/// stream. To work on one file from several threads, open one document per
/// thread (from the same bytes if you like). Different documents on
/// different threads are independent. See docs/THREAD-SAFETY.md.
///
/// PDF 32000-1:2008 §7.7.2 — Document Catalog.
/// PDF 32000-1:2008 §14.3.3 — Document information dictionary.
/// </remarks>
public sealed class PdfDocument : IDisposable
{
    // ── 3.36.0 binary-compatibility overloads (D-535, P-1) ──────────────
    /// <summary>Binary-compatibility overload for 3.36.0 callers; forwards to the 3.37.0 signature with its defaults (D-535, P-1).</summary>
    public void Save(Stream output, EncryptionOptions? encryption) => Save(output, encryption, false, false);

    private readonly PdfReader _reader;
    private OptionalContentVisibility? _defaultOptionalContent;
    private PdfPageCollection? _pages;
    private bool _disposed;

    // 3.34.0 (#52g): opened with RepairIfDamaged, so a page tree that loops
    // back on itself is walked to count its pages.
    private bool _walkPageTreeIfLooped;

    private PdfDocument(PdfReader reader)
    {
        _reader = reader ?? throw new ArgumentNullException(nameof(reader));
        _disposed = false;
    }

    // ── Factory: synchronous ──────────────────────────────────────────────

    /// <summary>
    /// Opens a PDF document from the given stream.
    /// </summary>
    /// <remarks>
    /// Synchronous blocking I/O. Not supported on WebAssembly; use
    /// <see cref="OpenAsync(Stream, CancellationToken)"/> for cross-platform code.
    /// </remarks>
    /// <param name="stream">A readable, seekable PDF stream.</param>
    /// <param name="leaveOpen">
    /// True to leave the stream open when this document is disposed.
    /// </param>
    public static PdfDocument Open(Stream stream, bool leaveOpen = false)
    {
        if (stream is null)
        {
            throw new ArgumentNullException(nameof(stream));
        }

        PdfReader reader = PdfReader.Open(stream, leaveOpen);
        return new PdfDocument(reader);
    }

    /// <summary>
    /// Opens an encrypted PDF using the given user or owner password.
    /// </summary>
    /// <remarks>
    /// Synchronous blocking I/O. Not supported on WebAssembly; use
    /// <see cref="OpenAsync(Stream, string, CancellationToken)"/> for
    /// cross-platform code.
    /// </remarks>
    /// <param name="stream">Readable, seekable PDF stream.</param>
    /// <param name="password">User or owner password. Empty string for default.</param>
    /// <param name="leaveOpen">Whether to leave the underlying stream open on dispose.</param>
    public static PdfDocument Open(Stream stream, string password, bool leaveOpen = false)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(password);

        PdfReader reader = PdfReader.Open(stream, password, leaveOpen);
        return new PdfDocument(reader);
    }

    /// <summary>Opens an encrypted PDF from a file path using the given password.</summary>
    /// <remarks>
    /// Synchronous blocking I/O against the file system. Use
    /// <see cref="OpenAsync(string, string, CancellationToken)"/> for
    /// cross-platform code.
    /// </remarks>
    public static PdfDocument Open(string path, string password)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(password);

        FileStream stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read);

        PdfReader reader = PdfReader.Open(stream, password, leaveOpen: false);
        return new PdfDocument(reader);
    }

    /// <summary>
    /// Opens a PDF document from a file path.
    /// </summary>
    /// <remarks>
    /// Synchronous blocking I/O against the file system. Use
    /// <see cref="OpenAsync(string, CancellationToken)"/> for cross-platform code.
    /// </remarks>
    /// <param name="path">The path to the PDF file.</param>
    public static PdfDocument Open(string path)
    {
        if (path is null)
        {
            throw new ArgumentNullException(nameof(path));
        }

        FileStream stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read);

        PdfReader reader = PdfReader.Open(stream, leaveOpen: false);
        return new PdfDocument(reader);
    }

    /// <summary>
    /// Opens a PDF document from the given stream with a password and/or
    /// resource limits.
    /// </summary>
    /// <param name="stream">A readable, seekable PDF stream.</param>
    /// <param name="options">The password, limits and stream ownership.</param>
    /// <returns>The opened document.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="PdfPasswordRequiredException">
    /// The file is encrypted and no password, or a wrong one, was given.
    /// </exception>
    /// <exception cref="PdfLimitExceededException">
    /// The input is larger than <see cref="PdfLimits.MaxInputBytes"/> or has
    /// more pages than <see cref="PdfLimits.MaxPageCount"/>.
    /// </exception>
    /// <exception cref="PdfParseException">
    /// The file cannot be parsed (any failure outside this list is reported as
    /// a <see cref="PdfParseException"/> with the original as the inner exception).
    /// </exception>
    /// <exception cref="PdfCorruptionException">The file parses but its structure is inconsistent.</exception>
    /// <exception cref="PdfEncryptionException">The file uses an unsupported security handler.</exception>
    public static PdfDocument Open(Stream stream, PdfOpenOptions options)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(options);

        if (options.Limits?.MaxInputBytes is long maxBytes && stream.CanSeek && stream.Length - stream.Position > maxBytes)
        {
            throw new PdfLimitExceededException(nameof(PdfLimits.MaxInputBytes), maxBytes, stream.Length - stream.Position);
        }

        // Open-time work (cross-reference streams, object streams, the page
        // tree) runs under the limits too.
        using PdfWorkScope? scope = options.Limits is null ? null : PdfWorkScope.Enter(options.Limits);
        try
        {
            PdfReader reader = OpenReader(stream, options);
            PdfDocument document = new PdfDocument(reader) { _walkPageTreeIfLooped = options.RepairIfDamaged };
            reader.Objects.OnWarning = options.OnWarning;
            return WithLimits(document, options.Limits);
        }
        catch (Exception ex) when (ex is not (PdfException or OperationCanceledException or OutOfMemoryException or ObjectDisposedException)
            && (ex is not IOException || ex is EndOfStreamException))
        {
            // Malformed input the parser did not anticipate: report it inside
            // the documented exception set.
            throw new PdfParseException("The file could not be read: " + ex.Message, ex);
        }
    }

    /// <summary>
    /// Opens a PDF document from a file path with a password and/or resource
    /// limits. See <see cref="Open(Stream, PdfOpenOptions)"/>.
    /// </summary>
    /// <param name="path">The path to the PDF file.</param>
    /// <param name="options">The password and limits.</param>
    /// <returns>The opened document.</returns>
    public static PdfDocument Open(string path, PdfOpenOptions options)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(options);

        FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            return Open(stream, new PdfOpenOptions { Password = options.Password, Limits = options.Limits, LeaveOpen = false, OnWarning = options.OnWarning, RepairIfDamaged = options.RepairIfDamaged });
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Returns whether the PDF in <paramref name="stream"/> needs a password to
    /// open (it is encrypted and the empty user password does not open it).
    /// Reads only the cross-reference data and the encryption dictionary; the
    /// stream position is restored.
    /// </summary>
    /// <param name="stream">A readable, seekable PDF stream.</param>
    /// <returns>True when a password is needed.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="stream"/> is null.</exception>
    /// <exception cref="PdfParseException">The file structure cannot be read.</exception>
    /// <exception cref="PdfEncryptionException">The file uses an unsupported security handler.</exception>
    public static bool RequiresPassword(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        return PdfReader.RequiresPassword(stream);
    }

    /// <summary>Returns whether the PDF file at <paramref name="path"/> needs a password to open.</summary>
    /// <param name="path">The path to the PDF file.</param>
    /// <returns>True when a password is needed.</returns>
    public static bool RequiresPassword(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        using FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return PdfReader.RequiresPassword(stream);
    }

    // Opens the reader; with RepairIfDamaged, a file whose structure cannot be
    // read is repaired in memory and the repaired copy opened (3.32.1, D-280).
    private static PdfReader OpenReader(Stream stream, PdfOpenOptions options)
    {
        string? password = string.IsNullOrEmpty(options.Password) ? null : options.Password;
        if (!options.RepairIfDamaged)
        {
            return password is null ? PdfReader.Open(stream, options.LeaveOpen) : PdfReader.Open(stream, password, options.LeaveOpen);
        }

        string? reason;
        try
        {
            // 3.34.0 (#52d): a file can open yet have a catalog whose /Pages
            // does not lead to a page tree, so every page access fails. With
            // RepairIfDamaged that is checked on a probe (the stream left
            // open) and repaired; a sound file is then opened normally.
            bool mostlyBroken = false;
            using (PdfReader probe = password is null ? PdfReader.Open(stream, leaveOpen: true) : PdfReader.Open(stream, password, leaveOpen: true))
            {
                reason = PageTreeProblem(probe);
                // More than half the leaves cannot be read as pages. A tree
                // with no leaves is a document with no pages, and earlier
                // pages are not brought back.
                if (reason is null)
                {
                    int pages = PdfReader.ReachablePages(probe, out int broken);
                    mostlyBroken = broken > pages;
                }
            }

            // 3.35.0 (B8, D-399): most of the latest revision's page tree
            // cannot be read, while an earlier revision is intact: that
            // revision is opened, with a warning.
            if (mostlyBroken && PdfReader.OpenEarlierRevision(stream, password) is PdfReader earlier)
            {
                earlier.AllowLenientObjects();
                if (!options.LeaveOpen)
                {
                    stream.Dispose();
                }

                return earlier;
            }

            if (reason is null)
            {
                stream.Seek(0, SeekOrigin.Begin);
                PdfReader sound = password is null ? PdfReader.Open(stream, options.LeaveOpen) : PdfReader.Open(stream, password, options.LeaveOpen);
                sound.AllowLenientObjects();
                return sound;
            }
        }
        catch (Exception ex) when (IsStructureFailure(ex))
        {
            reason = ex.Message;
        }

        PdfReader repaired = PdfReader.OpenRepaired(stream, password, reason);
        repaired.AllowLenientObjects();
        if (!options.LeaveOpen)
        {
            stream.Dispose();
        }

        return repaired;
    }

    // Why the page tree cannot be reached, or null when it can.
    private static string? PageTreeProblem(PdfReader reader)
    {
        if (reader.Trailer.TryGetValue(PdfName.Root, out PdfPrimitive? root)
            && reader.Objects.Resolve(root) is PdfDictionary catalog
            && catalog.TryGetValue(PdfName.Pages, out PdfPrimitive? pages)
            && reader.Objects.Resolve(pages) is PdfDictionary)
        {
            return null;
        }

        return "The catalog's /Pages entry does not resolve to a page tree.";
    }

    // A failure to read the file's structure, which a repair may fix. A
    // password, limit, security-handler or cancellation failure is not.
    // 3.34.0 (#52d): a stream that cannot be decoded while the file is
    // opened (a cross-reference or object stream) is a structure failure.
    private static bool IsStructureFailure(Exception ex) => ex switch
    {
        PdfPasswordRequiredException => false,
        PdfParseException or PdfCorruptionException or FilterException => true,
        PdfException or OperationCanceledException or OutOfMemoryException or ObjectDisposedException => false,
        IOException and not EndOfStreamException => false,
        _ => true,
    };

    // Applies the open-time limits (page count) and keeps the rest for
    // rendering and extraction.
    private static PdfDocument WithLimits(PdfDocument document, PdfLimits? limits)
    {
        if (limits is null)
        {
            return document;
        }

        document._reader.Objects.Limits = limits;
        if (limits.MaxPageCount is int maxPages)
        {
            int count;
            try
            {
                count = document.Pages.Count;
            }
            catch
            {
                document.Dispose();
                throw;
            }

            if (count > maxPages)
            {
                document.Dispose();
                throw new PdfLimitExceededException(nameof(PdfLimits.MaxPageCount), maxPages, count);
            }
        }

        return document;
    }

    // ── Factory: asynchronous (WASM-friendly) ─────────────────────────────

    /// <summary>
    /// Asynchronously opens a PDF document from the given stream.
    /// </summary>
    /// <remarks>
    /// The input stream is fully buffered into memory before parsing begins,
    /// making this method WebAssembly-compatible and tolerant of non-seekable
    /// streams. The document owns the internal buffer; the caller retains
    /// responsibility for disposing <paramref name="stream"/>.
    /// </remarks>
    /// <param name="stream">A readable PDF stream. Need not be seekable.</param>
    /// <param name="cancellationToken">A token that cancels the buffer fill.</param>
    public static async Task<PdfDocument> OpenAsync(
        Stream stream,
        CancellationToken cancellationToken = default)
    {
        PdfReader reader = await PdfReader.OpenAsync(stream, cancellationToken)
            .ConfigureAwait(false);
        return new PdfDocument(reader);
    }

    /// <summary>
    /// Asynchronously opens an encrypted PDF document with the given password.
    /// </summary>
    /// <remarks>
    /// See <see cref="OpenAsync(Stream, CancellationToken)"/> for the buffering
    /// and cancellation semantics. For unencrypted PDFs the password is ignored.
    /// </remarks>
    /// <param name="stream">A readable PDF stream. Need not be seekable.</param>
    /// <param name="password">User or owner password. Empty string for default.</param>
    /// <param name="cancellationToken">A token that cancels the buffer fill.</param>
    public static async Task<PdfDocument> OpenAsync(
        Stream stream,
        string password,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(password);

        PdfReader reader = await PdfReader.OpenAsync(stream, password, cancellationToken)
            .ConfigureAwait(false);
        return new PdfDocument(reader);
    }

    /// <summary>
    /// Asynchronously opens a PDF document with a password and/or resource
    /// limits. The stream is buffered into memory (stopping early, with
    /// <see cref="PdfLimitExceededException"/>, past
    /// <see cref="PdfLimits.MaxInputBytes"/>); the caller keeps ownership of it.
    /// </summary>
    /// <param name="stream">A readable PDF stream. Need not be seekable.</param>
    /// <param name="options">The password and limits.</param>
    /// <param name="cancellationToken">A token that cancels the buffer fill.</param>
    /// <returns>The opened document.</returns>
    public static async Task<PdfDocument> OpenAsync(
        Stream stream,
        PdfOpenOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(options);

        MemoryStream buffer = new MemoryStream();
        try
        {
            byte[] chunk = new byte[81920];
            long max = options.Limits?.MaxInputBytes ?? long.MaxValue;
            int read;
            while ((read = await stream.ReadAsync(chunk.AsMemory(0, chunk.Length), cancellationToken).ConfigureAwait(false)) > 0)
            {
                if (buffer.Length + read > max)
                {
                    throw new PdfLimitExceededException(nameof(PdfLimits.MaxInputBytes), max, buffer.Length + read);
                }

                buffer.Write(chunk, 0, read);
            }

            buffer.Position = 0;
            return Open(buffer, new PdfOpenOptions { Password = options.Password, Limits = options.Limits, LeaveOpen = false, OnWarning = options.OnWarning, RepairIfDamaged = options.RepairIfDamaged });
        }
        catch
        {
            buffer.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Asynchronously opens a PDF document from a file path.
    /// </summary>
    /// <remarks>
    /// Opens the file with <see cref="FileStream"/> configured for async I/O,
    /// buffers it fully into memory, then parses. The file handle is released
    /// before this method returns.
    /// </remarks>
    /// <param name="path">The path to the PDF file.</param>
    /// <param name="cancellationToken">A token that cancels the buffer fill.</param>
    public static async Task<PdfDocument> OpenAsync(
        string path,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(path);

        using FileStream stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 4096,
            useAsync: true);

        return await OpenAsync(stream, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Asynchronously opens an encrypted PDF document from a file path.
    /// </summary>
    /// <remarks>
    /// See <see cref="OpenAsync(string, CancellationToken)"/> for I/O semantics.
    /// </remarks>
    /// <param name="path">The path to the PDF file.</param>
    /// <param name="password">User or owner password. Empty string for default.</param>
    /// <param name="cancellationToken">A token that cancels the buffer fill.</param>
    public static async Task<PdfDocument> OpenAsync(
        string path,
        string password,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(password);

        using FileStream stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 4096,
            useAsync: true);

        return await OpenAsync(stream, password, cancellationToken).ConfigureAwait(false);
    }

    // ── Pages ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Gets the collection of pages in the document.
    /// Pages are resolved lazily from the page tree.
    /// PDF 32000-1:2008 §7.7.3 — Page tree.
    /// </summary>
    public PdfPageCollection Pages
    {
        get
        {
            if (_pages is null)
            {
                PdfDictionary? pagesDict = GetPagesRoot();
                _pages = new PdfPageCollection(
                    pagesDict,
                    _reader.Objects,
                    () => DefaultOptionalContent,
                    () => StructTreeRoot,
                    () => ResolveCatalogDictionary("AcroForm"),
                    _reader.AddWarningOnce,
                    _walkPageTreeIfLooped,
                    DeclaredObjectCeiling());
            }

            return _pages;
        }
    }

    /// <summary>Gets the total number of pages.</summary>
    public int PageCount => Pages.Count;

    // IO-02 (3.37.0, D-434): the trailer /Size is the number of indirect
    // objects the file declares; no page tree can hold more leaves than that,
    // so it is the ceiling the page collection uses to reject an implausibly
    // large /Count. 0 means "unknown" (missing or unreadable /Size) — the
    // collection then skips the check and trusts /Count as before.
    private int DeclaredObjectCeiling()
    {
        if (_reader.Trailer.TryGetValue(PdfName.Intern("Size"), out PdfPrimitive? size)
            && _reader.Objects.Resolve(size ?? PdfNull.Value) is PdfInteger value
            && value.Value > 0)
        {
            return value.Value;
        }

        return 0;
    }

    // Default-configuration layer visibility, built once on first use.
    private OptionalContentVisibility DefaultOptionalContent
    {
        get
        {
            OptionalContentVisibility? cached = Volatile.Read(ref _defaultOptionalContent);
            if (cached is not null)
            {
                return cached;
            }

            OptionalContentVisibility built;
            try
            {
                built = OptionalContentVisibility.FromCatalog(Catalog, _reader.Objects);
            }
            catch (PdfException abortCheck) when (!Chuvadi.Pdf.Primitives.PdfWorkScope.IsAbort(abortCheck))
            {
                // Unreadable /OCProperties: show everything rather than fail.
                built = OptionalContentVisibility.AllVisible;
            }

            return Interlocked.CompareExchange(ref _defaultOptionalContent, built, null) ?? built;
        }
    }

    // ── Document metadata ─────────────────────────────────────────────────

    /// <summary>
    /// Gets the document Title, or null when not set.
    /// PDF 32000-1:2008 §14.3.3, Table 317 — Title.
    /// </summary>
    public string? Title => GetInfoString(PdfName.Intern("Title"));

    /// <summary>Gets the document Author, or null when not set.</summary>
    public string? Author => GetInfoString(PdfName.Intern("Author"));

    /// <summary>Gets the document Subject, or null when not set.</summary>
    public string? Subject => GetInfoString(PdfName.Intern("Subject"));

    /// <summary>Gets the document Keywords, or null when not set.</summary>
    public string? Keywords => GetInfoString(PdfName.Intern("Keywords"));

    /// <summary>Gets the name of the application that created the document.</summary>
    public string? Creator => GetInfoString(PdfName.Intern("Creator"));

    /// <summary>Gets the name of the PDF producer application.</summary>
    public string? Producer => GetInfoString(PdfName.Intern("Producer"));

    /// <summary>
    /// Gets the date and time the document was created, or null when not
    /// set or unparsable. PDF 32000-1:2008 §14.3.3, Table 317 — CreationDate.
    /// </summary>
    /// <remarks>
    /// The /CreationDate entry is a PDF date string per §7.9.4 of the form
    /// <c>D:YYYYMMDDHHmmSSOHH'mm'</c>. Missing trailing fields default to zero;
    /// a missing timezone offset is treated as UTC.
    /// </remarks>
    public DateTimeOffset? CreationDate => TryParseDate(GetInfoString(PdfName.Intern("CreationDate")));

    /// <summary>
    /// Gets the date and time the document was last modified, or null when
    /// not set or unparsable. PDF 32000-1:2008 §14.3.3, Table 317 — ModDate.
    /// </summary>
    /// <remarks>
    /// Same format and parsing semantics as <see cref="CreationDate"/>.
    /// </remarks>
    public DateTimeOffset? ModDate => TryParseDate(GetInfoString(PdfName.Intern("ModDate")));

    /// <summary>
    /// Gets the /Trapped entry indicating whether the document has been
    /// modified to include trapping information.
    /// </summary>
    /// <remarks>
    /// Returns the name as a string (typically <c>"True"</c>, <c>"False"</c>,
    /// or <c>"Unknown"</c>) or null when absent. Some producers erroneously
    /// store this entry as a PDF string instead of a PDF name; both forms
    /// are accepted.
    /// </remarks>
    public string? Trapped => GetInfoName(PdfName.Intern("Trapped"));

    /// <summary>
    /// Gets the XMP metadata stream bytes, or null when the document has no
    /// /Metadata entry in its Catalog. PDF 32000-1:2008 §14.3.2 — Metadata streams.
    /// </summary>
    /// <remarks>
    /// Returns the raw stream bytes as they appear in the file. The XMP
    /// specification recommends that metadata streams be uncompressed for
    /// searchability; if a producer has chosen to apply a filter, the
    /// returned bytes will be in their filtered form. Callers needing the
    /// decoded form can read <see cref="Catalog"/>'s /Metadata entry directly
    /// and apply the appropriate filter.
    /// </remarks>
    public byte[]? XmpMetadata => GetXmpMetadata();

    // ── Document catalog ──────────────────────────────────────────────────

    /// <summary>
    /// Gets the raw document Catalog dictionary.
    /// PDF 32000-1:2008 §7.7.2 — Document Catalog.
    /// </summary>
    public PdfDictionary Catalog
    {
        get
        {
            return _reader.Catalog ??
                throw new PdfCorruptionException(
                    "The PDF file does not have a valid document Catalog. " +
                    "The trailer /Root entry is missing or does not point to a dictionary.");
        }
    }

    /// <summary>
    /// Gets the raw trailer dictionary.
    /// </summary>
    public PdfDictionary Trailer => _reader.Trailer;

    private PdfStream? _cmykOutputIntentProfile;
    private bool _cmykOutputIntentResolved;

    /// <summary>
    /// Gets the ICC profile stream of the document's CMYK output intent — the
    /// first <c>/OutputIntents</c> entry whose <c>/DestOutputProfile</c> is a
    /// 4-component (CMYK) profile — or null when the document declares none
    /// (PDF 32000-1:2008 §14.11.5). Renderers convert DeviceCMYK through this
    /// profile when present (3.37.0, #61). Resolved once and cached; a missing
    /// Catalog or a non-CMYK/absent profile yields null rather than throwing.
    /// </summary>
    public PdfStream? CmykOutputIntentProfile
    {
        get
        {
            if (_cmykOutputIntentResolved)
            {
                return _cmykOutputIntentProfile;
            }

            _cmykOutputIntentProfile = ResolveCmykOutputIntentProfile();
            _cmykOutputIntentResolved = true;
            return _cmykOutputIntentProfile;
        }
    }

    private PdfStream? ResolveCmykOutputIntentProfile()
    {
        PdfDictionary catalog;
        try
        {
            catalog = Catalog;
        }
        catch (PdfCorruptionException)
        {
            return null;
        }

        if (!catalog.TryGetValue(PdfName.Intern("OutputIntents"), out PdfPrimitive? intentsRef)
            || Objects.Resolve(intentsRef) is not PdfArray intents)
        {
            return null;
        }

        foreach (PdfPrimitive entry in intents)
        {
            if (Objects.Resolve(entry) is not PdfDictionary dict
                || !dict.TryGetValue(PdfName.Intern("DestOutputProfile"), out PdfPrimitive? profileRef)
                || Objects.Resolve(profileRef) is not PdfStream profile)
            {
                continue;
            }

            if (profile.Dictionary.GetNumber(PdfName.Intern("N"), 0) == 4)
            {
                return profile;
            }
        }

        return null;
    }

    /// <summary>
    /// Gets the document's linearization parameter dictionary, or null when the
    /// document is not linearized (Fast Web View).
    /// </summary>
    public LinearizationInfo? Linearization
    {
        get
        {
            if (_linearization is null && !_linearizationProbed)
            {
                // Determine the highest object number from the trailer's /Size.
                int maxObjNum = 5;
                if (_reader.Trailer.TryGetValue(PdfName.Size, out PdfPrimitive? sizePrim) &&
                    sizePrim is PdfInteger sizeInt && sizeInt.Value > 0)
                {
                    maxObjNum = sizeInt.Value - 1;
                }
                _linearization = LinearizationReader.TryRead(_reader.Objects, maxObjNum);
                _linearizationProbed = true;
            }
            return _linearization;
        }
    }

    /// <summary>Returns true when the document is linearized (Fast Web View).</summary>
    public bool IsLinearized => Linearization is not null;

    /// <summary>
    /// Returns true when the document is an XFA form, i.e. its
    /// <c>/AcroForm</c> dictionary carries an <c>/XFA</c> entry. XFA content
    /// lives outside standard page content, so rendering such a document
    /// produces an essentially empty page; consumers can use this flag to show
    /// a notice instead of a blank page. Equivalent to
    /// <c>XfaKind != XfaKind.None</c>; see <see cref="XfaKind"/> to distinguish
    /// static, hybrid, and dynamic XFA.
    /// </summary>
    public bool IsXfa => XfaKind != XfaKind.None;

    /// <summary>
    /// Classifies the document's use of XFA (none, static, hybrid, or dynamic),
    /// so a consumer can tell forms that render from the page content apart from
    /// dynamic XFA that needs a processor. PDF 32000-1:2008 §12.7.8.
    /// </summary>
    public XfaKind XfaKind { get => ComputeXfaKind(); }

    private XfaPackets? _xfa;
    private bool _xfaProbed;

    /// <summary>
    /// Gets the document's XFA (XML Forms Architecture) packets and data layer,
    /// or null when the document has no XFA form (<see cref="XfaKind"/> is
    /// <see cref="XfaKind.None"/>). Exposes the raw packets (template, datasets,
    /// config, …) and, from the datasets packet, the data layer as
    /// <see cref="XfaDataField"/> values with best-effort widget geometry. The
    /// result is computed once and cached. PDF 32000-1:2008 §12.7.8.
    /// </summary>
    public XfaPackets? Xfa
    {
        get
        {
            if (!_xfaProbed)
            {
                _xfa = XfaPackets.TryRead(this);
                _xfaProbed = true;
            }

            return _xfa;
        }
    }

    /// <summary>
    /// Gets the document's structure-tree root dictionary (the catalog's
    /// <c>/StructTreeRoot</c>), or null when the document has no resolvable
    /// structure tree. PDF 32000-1:2008 §14.7.2 — Structure Hierarchy.
    /// </summary>
    public PdfDictionary? StructTreeRoot { get => ResolveCatalogDictionary("StructTreeRoot"); }

    /// <summary>
    /// Returns true when the document carries a structure tree (a resolvable
    /// <c>/StructTreeRoot</c> in the catalog). Independent of <see cref="IsTagged"/>:
    /// a file may carry a structure tree without formally declaring itself tagged,
    /// and a <c>/StructTreeRoot</c> that resolves to nothing reports false here.
    /// </summary>
    public bool HasStructTree => StructTreeRoot is not null;

    /// <summary>
    /// Returns true when the document declares itself a Tagged PDF, i.e. its
    /// catalog <c>/MarkInfo</c> dictionary has <c>/Marked true</c>.
    /// PDF 32000-1:2008 §14.8 — Tagged PDF.
    /// </summary>
    public bool IsTagged { get => MarkInfoIsMarked(); }

    private XfaKind ComputeXfaKind()
    {
        PdfDictionary? acro = ResolveAcroForm();
        if (acro is null || !acro.ContainsKey(PdfName.Intern("XFA")))
        {
            return XfaKind.None;
        }

        if (CatalogFlagIsTrue("NeedsRendering"))
        {
            return XfaKind.Dynamic;
        }

        return AcroFormHasFields(acro) ? XfaKind.Hybrid : XfaKind.Static;
    }

    private bool MarkInfoIsMarked()
    {
        PdfDictionary? mark = ResolveCatalogDictionary("MarkInfo");
        return mark is not null
            && mark.TryGetValue(PdfName.Intern("Marked"), out PdfPrimitive? marked)
            && marked is PdfBoolean flag
            && flag.Value;
    }

    private PdfDictionary? ResolveCatalogDictionary(string key)
    {
        PdfDictionary? catalog = _reader.Catalog;
        if (catalog is null)
        {
            return null;
        }

        if (!catalog.TryGetValue(PdfName.Intern(key), out PdfPrimitive? value))
        {
            return null;
        }

        return Objects.ResolveAs<PdfDictionary>(value);
    }

    private PdfDictionary? ResolveAcroForm() => ResolveCatalogDictionary("AcroForm");

    /// <summary>
    /// Gets a value indicating whether the document carries a digital signature:
    /// an AcroForm field whose value is a signature dictionary (a
    /// <c>/ByteRange</c>), or a catalog permissions dictionary (<c>/Perms</c>,
    /// a usage-rights or DocMDP signature). Redacting, linearizing or fully
    /// re-saving such a document renumbers its objects and invalidates the
    /// signature, so those operations fail closed unless the caller opts in
    /// (3.37.0, D-528).
    /// </summary>
    public bool IsSigned => HasSignature();

    // 3.37.0 (D-421, IO-04; /Perms added in D-528; D-530 made it fail-closed and
    // page-annotation-aware): true when the document carries a digital signature,
    // detected at the dictionary level so Documents need not depend on the
    // Signatures assembly. A signature is any of:
    //   * a catalog /Perms permissions dictionary (usage-rights / DocMDP);
    //   * an AcroForm field (at any depth) whose /V is a dictionary with a
    //     /ByteRange — walked with no depth cut-off that answers "not signed";
    //   * a signature widget reachable only from a page's /Annots (a field not
    //     listed in /AcroForm /Fields, which happens after broken incremental
    //     updates).
    // The field walk is fail-closed: a structure it cannot read to the end (a
    // dangling reference where a field or /Kids array must be, or a cycle) counts
    // as signed, because it could be hiding a signature.
    private bool HasSignature()
    {
        PdfDictionary? catalog = _reader.Catalog;
        if (catalog is not null
            && catalog.TryGetValue(PdfName.Intern("Perms"), out PdfPrimitive? permsValue)
            && Objects.Resolve(permsValue) is PdfDictionary perms && perms.Count > 0)
        {
            return true;
        }

        PdfDictionary? acroForm = ResolveAcroForm();
        if (acroForm is not null
            && acroForm.TryGetValue(PdfName.Intern("Fields"), out PdfPrimitive? fieldsPrim))
        {
            PdfArray? fields = Objects.ResolveAs<PdfArray>(fieldsPrim);
            if (fields is null)
            {
                // /Fields present but not a readable array — fail closed.
                return true;
            }

            if (FieldsContainSignature(fields))
            {
                return true;
            }
        }

        return AnnotationsContainSignature();
    }

    // Iterative walk of the AcroForm field tree with no depth cap that answers
    // "not signed". A reference where a field dictionary or a /Kids array must be
    // but does not resolve, or a revisited node (a cycle), counts as signed.
    private bool FieldsContainSignature(PdfArray roots)
    {
        Stack<PdfPrimitive> work = new Stack<PdfPrimitive>();
        HashSet<PdfDictionary> visited = new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance);
        for (int i = 0; i < roots.Count; i++)
        {
            work.Push(roots[i]);
        }

        while (work.Count > 0)
        {
            PdfPrimitive entry = work.Pop();
            bool wasReference = entry is PdfReference;
            if (Objects.Resolve(entry) is not PdfDictionary field)
            {
                // A reference that does not resolve to a dictionary is an
                // unreadable field — fail closed. A direct null/non-dict entry
                // (not a reference) is just an empty slot.
                if (wasReference)
                {
                    return true;
                }

                continue;
            }

            if (!visited.Add(field))
            {
                // A cycle in the field tree — unreadable structure, fail closed.
                return true;
            }

            if (field.TryGetValue(PdfName.Intern("V"), out PdfPrimitive? valuePrim)
                && Objects.Resolve(valuePrim) is PdfDictionary signature
                && signature.ContainsKey(PdfName.Intern("ByteRange")))
            {
                return true;
            }

            if (field.TryGetValue(PdfName.Intern("Kids"), out PdfPrimitive? kidsPrim))
            {
                if (Objects.ResolveAs<PdfArray>(kidsPrim) is not PdfArray kids)
                {
                    // /Kids present but not a readable array — fail closed.
                    return true;
                }

                for (int i = 0; i < kids.Count; i++)
                {
                    work.Push(kids[i]);
                }
            }
        }

        return false;
    }

    // A signature widget reachable from a page's /Annots but not from
    // /AcroForm /Fields: an annotation whose /V resolves to a dictionary with a
    // /ByteRange. Detection only (no fail-closed here — a text-field widget's /V
    // is a string, not a /ByteRange dictionary, so there is no false positive).
    private bool AnnotationsContainSignature()
    {
        PdfPageCollection pages = Pages;
        for (int p = 0; p < pages.Count; p++)
        {
            if (!pages[p].Dictionary.TryGetValue(PdfName.Intern("Annots"), out PdfPrimitive? annotsPrim)
                || Objects.ResolveAs<PdfArray>(annotsPrim) is not PdfArray annots)
            {
                continue;
            }

            for (int i = 0; i < annots.Count; i++)
            {
                if (Objects.Resolve(annots[i]) is PdfDictionary annot
                    && annot.TryGetValue(PdfName.Intern("V"), out PdfPrimitive? valuePrim)
                    && Objects.Resolve(valuePrim) is PdfDictionary signature
                    && signature.ContainsKey(PdfName.Intern("ByteRange")))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private bool CatalogFlagIsTrue(string key)
    {
        PdfDictionary? catalog = _reader.Catalog;
        return catalog is not null
            && catalog.TryGetValue(PdfName.Intern(key), out PdfPrimitive? value)
            && Objects.Resolve(value) is PdfBoolean flag
            && flag.Value;
    }

    private bool AcroFormHasFields(PdfDictionary acroForm)
    {
        if (!acroForm.TryGetValue(PdfName.Intern("Fields"), out PdfPrimitive? fieldsPrim))
        {
            return false;
        }

        PdfArray? fields = Objects.ResolveAs<PdfArray>(fieldsPrim);
        return fields is not null && fields.Count > 0;
    }

    private LinearizationInfo? _linearization;
    private bool _linearizationProbed;

    /// <summary>
    /// Gets the raw document information dictionary, or null when absent.
    /// </summary>
    public PdfDictionary? Info => _reader.Info;

    /// <summary>
    /// Gets the encryption properties of this document, or null when the
    /// document is not encrypted. PDF 32000-1:2008 §7.6 — Encryption.
    /// </summary>
    /// <remarks>
    /// Parses the trailer's /Encrypt entry into a strongly-typed view. The
    /// document has been successfully opened, so when this returns non-null,
    /// the encryption was understood and decryption is in effect for all
    /// subsequent object access. Returns null when no /Encrypt entry is
    /// present (the document is not encrypted) or when the security handler
    /// is recognised by the reader but not exposed via this typed view.
    /// </remarks>
    public EncryptionInfo? Encryption
    {
        get
        {
            if (!_reader.Trailer.TryGetValue(PdfName.Intern("Encrypt"), out PdfPrimitive? encryptPrim))
            {
                return null;
            }

            PdfDictionary? encryptDict = _reader.Objects.ResolveAs<PdfDictionary>(encryptPrim);

            if (encryptDict is null)
            {
                return null;
            }

            EncryptionDictionary? parsed = EncryptionDictionary.Parse(encryptDict);

            if (parsed is null)
            {
                return null;
            }

            return new EncryptionInfo(
                algorithm: parsed.Algorithm,
                keyLength: parsed.KeyBytes,
                revision: parsed.R,
                version: parsed.V,
                permissions: parsed.Permissions,
                encryptMetadata: parsed.EncryptMetadata)
            {
                OpenedWith = _reader.OpenedWith,
            };
        }
    }

    /// <summary>
    /// Captures this document's encryption as an opaque
    /// <see cref="SourceEncryptionLock"/> when it was opened from an encrypted
    /// file, or returns null when it was not encrypted (3.36.0, item 4). Pass
    /// the lock to a save or compression that preserves encryption to write the
    /// same protection — the same owner and user passwords, permissions and file
    /// key — onto the output without knowing either password. The raw file key
    /// is never readable from the returned lock.
    /// </summary>
    /// <returns>The encryption lock, or null when the document is not encrypted.</returns>
    public SourceEncryptionLock? CaptureEncryptionLock() => _reader.EncryptionLock;

    /// <summary>
    /// Gets the underlying object store for direct object access.
    /// </summary>
    public PdfObjectStore Objects => _reader.Objects;

    /// <summary>
    /// Gets the underlying <see cref="PdfReader"/> for low-level access such as
    /// reading raw file bytes for signature byte-range extraction.
    /// </summary>
    public PdfReader Reader => _reader;

    /// <summary>
    /// Gets the resource limits the document was opened with (applied by
    /// <c>PageRasterizer</c> and <c>TextExtractor</c>), or null for none.
    /// </summary>
    public PdfLimits? Limits => _reader.Objects.Limits;

    /// <summary>
    /// Gets the receiver of warnings the document was opened with
    /// (<see cref="PdfOpenOptions.OnWarning"/>), or null for none.
    /// </summary>
    public Action<PdfWarning>? OnWarning => _reader.Objects.OnWarning;

    /// <summary>
    /// Gets the structural repairs made to the document. A non-empty list means
    /// the file was repaired while loading — for example, a page-tree object
    /// recovered from a corrupt cross-reference table, or an object whose
    /// cross-reference offset was wrong (recovered by scanning, read from a
    /// misnumbered definition, or treated as missing). Since 3.34.0 it also
    /// lists damaged object syntax that was read past, a page whose missing or
    /// invalid MediaBox was taken as US Letter, a page tree that loops back on
    /// itself, and a file opened without a password because only its embedded
    /// files are encrypted. Objects load lazily, so
    /// the list can grow after open: check it after rendering, extracting or
    /// saving, not only at open. The document is usable, and writing it back
    /// out (merge, reorder, extract, save) emits a clean, repaired file.
    /// </summary>
    public IReadOnlyList<string> Warnings => _reader.Warnings;

    /// <summary>
    /// Gets a value indicating whether the document has been repaired so far.
    /// Equivalent to <see cref="Warnings"/> being non-empty; like it, it can
    /// become true after open, when a damaged object is first loaded.
    /// </summary>
    public bool IsRecovered => _reader.Warnings.Count > 0;

    // ── Saving ────────────────────────────────────────────────────────────

    /// <summary>
    /// Re-serializes the document to <paramref name="output"/>, optionally
    /// encrypting it. Passing <see langword="null"/> writes an unencrypted copy
    /// (decrypting the document when it was opened from an encrypted file);
    /// passing an <see cref="EncryptionOptions"/> (for example
    /// <see cref="EncryptionOptions.Aes256(string, string?)"/>, the recommended
    /// AES-256 / V5 / R6 scheme) writes an encrypted file.
    /// PDF 32000-1:2008 §7.6 — encryption.
    /// </summary>
    /// <param name="output">The stream the document is written to.</param>
    /// <param name="encryption">The encryption options, or null for no encryption.</param>
    /// <param name="keepEncryption">
    /// When <see langword="true"/> and the document was opened from an encrypted
    /// file, the saved copy keeps the source encryption (same passwords and
    /// permissions) instead of being written in the clear (3.37.0, D-421). Ignored
    /// when <paramref name="encryption"/> is given (that encryption is applied
    /// instead) or when the document is not encrypted. A legacy RC4 key length
    /// that is not a standard 128-bit key is refused rather than re-written.
    /// </param>
    /// <param name="allowSignedOverwrite">
    /// When <see langword="false"/> (the default) and the document carries a
    /// digital signature, the save is refused with
    /// <see cref="SignedDocumentModificationException"/>, because a full rewrite
    /// invalidates the signature (3.37.0, D-421, IO-04). Set <see langword="true"/>
    /// to overwrite a signed document deliberately (for example to produce a
    /// revision whose signature no longer verifies — the signature dictionary is
    /// still written, over a byte range the rewrite has changed).
    /// </param>
    /// <exception cref="PdfEncryptionException">
    /// Thrown when <paramref name="keepEncryption"/> is set but the source
    /// encryption cannot be captured, or uses a non-standard legacy RC4 key.
    /// </exception>
    /// <exception cref="SignedDocumentModificationException">
    /// Thrown when the document is signed and <paramref name="allowSignedOverwrite"/>
    /// is <see langword="false"/>.
    /// </exception>
    public void Save(Stream output, EncryptionOptions? encryption = null, bool keepEncryption = false, bool allowSignedOverwrite = false)
    {
        // D-421 (3.37.0, IO-04): a full save rewrites the file, which breaks the
        // byte range any existing signature covers, so a signed document is
        // refused unless the caller opts in; D-528/D-530: when the caller opts in,
        // the voided signature is reported through OnWarning. Both are now done by
        // PdfWriteGuard, so every write path shares one fail-closed detector.
        PdfWriteGuard.Run(this, "saved", () =>
        {
            ArgumentNullException.ThrowIfNull(output);

            // D-421 (3.37.0): keep the source encryption when asked, unless the
            // caller supplied its own. The lock carries both passwords; a weak
            // legacy RC4 key length is refused rather than re-written, and
            // encryption that cannot be captured is refused rather than silently
            // emitted in the clear.
            SourceEncryptionLock? preserve = null;
            if (keepEncryption && encryption is null && Encryption is not null)
            {
                preserve = CaptureEncryptionLock()
                    ?? throw new PdfEncryptionException(
                        "The document's encryption cannot be preserved on a save.");
                if ((preserve.Algorithm == EncryptionAlgorithm.Rc4_40
                        || preserve.Algorithm == EncryptionAlgorithm.Rc4_128)
                    && preserve.KeyBits != 128)
                {
                    throw new PdfEncryptionException(
                        "Refusing to preserve a legacy RC4 key length that is not a standard 128-bit key; "
                        + "re-save with AES instead.");
                }
            }

            PdfDictionary trailer = new PdfDictionary();
            Trailer.TryGetValue(PdfName.Root, out PdfPrimitive? root);
            Trailer.TryGetValue(PdfName.Info, out PdfPrimitive? info);

            if (root is not null)
            {
                trailer.Set(PdfName.Root, root);
            }

            if (info is not null)
            {
                trailer.Set(PdfName.Info, info);
            }

            // Collect every object reachable from the trailer rather than only the
            // objects that happen to be materialized in the store. An opened
            // document loads its objects lazily, so content streams are usually not
            // resolved at save time; passing the bare store would drop them and emit
            // a structurally valid but contentless file.
            List<PdfIndirectObject> objects = new List<PdfIndirectObject>();
            HashSet<int> visited = new HashSet<int>();
            CollectReachable(root, objects, visited);
            CollectReachable(info, objects, visited);

            PdfWriter.Write(output, objects, trailer, encryption, preserveEncryption: preserve);
        }, allowSignatureInvalidation: allowSignedOverwrite);
    }

    // Every object reachable from a value, in depth-first order, never
    // following /Parent. Iterative (3.35.0, DOC-01): a long chain of linked
    // objects (bookmarks through /Next or /First) cannot exhaust the stack;
    // before, about 15,000 bookmarks ended the process.
    private void CollectReachable(PdfPrimitive? primitive, List<PdfIndirectObject> collected, HashSet<int> visited)
    {
        if (primitive is null)
        {
            return;
        }

        Stack<PdfPrimitive> pending = new Stack<PdfPrimitive>();
        pending.Push(primitive);
        while (pending.Count > 0)
        {
            PdfPrimitive current = pending.Pop();
            if (current is PdfReference reference)
            {
                if (!visited.Add(reference.ObjectId.ObjectNumber))
                {
                    continue;
                }

                PdfWorkScope.ThrowIfCancellationRequested();
                PdfPrimitive resolved = Objects.Resolve(reference);
                collected.Add(new PdfIndirectObject(reference.ObjectId, resolved));
                pending.Push(resolved);
            }
            else if (current is PdfDictionary dictionary)
            {
                PushValues(dictionary, pending, skipParent: true);
            }
            else if (current is PdfArray array)
            {
                for (int i = array.Count - 1; i >= 0; i--)
                {
                    pending.Push(array[i]);
                }
            }
            else if (current is PdfStream stream)
            {
                PushValues(stream.Dictionary, pending, skipParent: false);
            }
        }
    }

    // Pushes a dictionary's values in reverse, so they are taken in order.
    private static void PushValues(PdfDictionary dictionary, Stack<PdfPrimitive> pending, bool skipParent)
    {
        List<PdfPrimitive> values = new List<PdfPrimitive>(dictionary.Count);
        foreach (KeyValuePair<PdfName, PdfPrimitive> entry in dictionary)
        {
            // Never follow /Parent: it forms a cycle.
            if (!(skipParent && entry.Key == PdfName.Parent))
            {
                values.Add(entry.Value);
            }
        }

        for (int i = values.Count - 1; i >= 0; i--)
        {
            pending.Push(values[i]);
        }
    }

    // ── IDisposable ───────────────────────────────────────────────────────

    /// <inheritdoc/>
    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            _reader.Dispose();
        }
    }

    // ── Private helpers ───────────────────────────────────────────────────

    private PdfDictionary GetPagesRoot()
    {
        PdfDictionary catalog = Catalog;

        if (!catalog.TryGetValue(PdfName.Pages, out PdfPrimitive? pagesRef))
        {
            throw new PdfCorruptionException(
                "Document Catalog is missing the required /Pages entry.");
        }

        PdfPrimitive resolved = _reader.Objects.Resolve(pagesRef);

        if (resolved is not PdfDictionary pagesDict)
        {
            throw new PdfCorruptionException(
                "The /Pages entry in the Catalog does not resolve to a dictionary.");
        }

        return pagesDict;
    }

    private string? GetInfoString(PdfName key)
    {
        PdfDictionary? info = _reader.Info;

        if (info is null)
        {
            return null;
        }

        PdfString? value = info.GetAs<PdfString>(key);

        if (value is null)
        {
            return null;
        }

        return value.ToTextString();
    }

    private string? GetInfoName(PdfName key)
    {
        PdfDictionary? info = _reader.Info;

        if (info is null)
        {
            return null;
        }

        if (!info.TryGetValue(key, out PdfPrimitive? value))
        {
            return null;
        }

        return value switch
        {
            PdfName n => n.Value,
            PdfString s => s.ToTextString(),
            _ => null,
        };
    }

    private byte[]? GetXmpMetadata()
    {
        PdfDictionary? catalog = _reader.Catalog;

        if (catalog is null)
        {
            return null;
        }

        if (!catalog.TryGetValue(PdfName.Intern("Metadata"), out PdfPrimitive? metaRef))
        {
            return null;
        }

        PdfStream? stream = _reader.Objects.ResolveAs<PdfStream>(metaRef);

        if (stream is null)
        {
            return null;
        }

        return stream.RawBytes;
    }

    /// <summary>
    /// Parses a PDF date string per §7.9.4 into a <see cref="DateTimeOffset"/>.
    /// Returns null when the input is missing or unparsable.
    /// </summary>
    private static DateTimeOffset? TryParseDate(string? raw)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return null;
        }

        string s = raw;

        if (s.StartsWith("D:", StringComparison.Ordinal))
        {
            s = s.Substring(2);
        }

        if (s.Length < 4)
        {
            return null;
        }

        try
        {
            int year = int.Parse(s.AsSpan(0, 4), CultureInfo.InvariantCulture);
            int month = s.Length >= 6 ? int.Parse(s.AsSpan(4, 2), CultureInfo.InvariantCulture) : 1;
            int day = s.Length >= 8 ? int.Parse(s.AsSpan(6, 2), CultureInfo.InvariantCulture) : 1;
            int hour = s.Length >= 10 ? int.Parse(s.AsSpan(8, 2), CultureInfo.InvariantCulture) : 0;
            int minute = s.Length >= 12 ? int.Parse(s.AsSpan(10, 2), CultureInfo.InvariantCulture) : 0;
            int second = s.Length >= 14 ? int.Parse(s.AsSpan(12, 2), CultureInfo.InvariantCulture) : 0;

            TimeSpan offset = TimeSpan.Zero;
            int pos = 14;

            if (pos < s.Length)
            {
                char sign = s[pos];

                if (sign == 'Z')
                {
                    offset = TimeSpan.Zero;
                }
                else if ((sign == '+' || sign == '-') && pos + 3 <= s.Length)
                {
                    int sgn = sign == '+' ? 1 : -1;
                    int oh = int.Parse(s.AsSpan(pos + 1, 2), CultureInfo.InvariantCulture);
                    int om = 0;
                    int oPos = pos + 3;

                    if (oPos < s.Length && s[oPos] == '\'')
                    {
                        oPos++;
                    }

                    if (oPos + 2 <= s.Length)
                    {
                        if (!int.TryParse(s.AsSpan(oPos, 2), NumberStyles.Integer, CultureInfo.InvariantCulture, out om))
                        {
                            om = 0;
                        }
                    }

                    offset = new TimeSpan(sgn * oh, sgn * om, 0);
                }
            }

            return new DateTimeOffset(year, month, day, hour, minute, second, offset);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
