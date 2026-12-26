// Copyright 2025 Chuvadi Contributors
// SPDX-License-Identifier: Apache-2.0
// SPEC:  PDF 32000-1:2008 §7.5 — File structure
// PHASE: Phase 1 — Chuvadi.Pdf.IO
// Writes PDF files in full-rewrite mode with classic xref tables.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Security.Cryptography;
using Chuvadi.Pdf.Objects;
using Chuvadi.Pdf.Encryption;
using Chuvadi.Pdf.Filters;
using Chuvadi.Pdf.Primitives;

namespace Chuvadi.Pdf.IO;

/// <summary>
/// Writes a complete PDF file to an output stream.
/// </summary>
/// <remarks>
/// <see cref="PdfWriter"/> performs a full rewrite — it serialises all
/// provided indirect objects, builds a fresh cross-reference table, and
/// writes a valid PDF trailer.
///
/// Streams are written with their existing raw bytes unchanged.
/// The <c>/Length</c> entry is updated to reflect the actual byte count.
///
/// PDF version written: <c>%PDF-1.7</c>.
/// xref format: classic cross-reference table (not a cross-reference stream).
///
/// PDF 32000-1:2008 §7.5 — File structure.
/// </remarks>
public static class PdfWriter
{
    // ── 3.36.0 binary-compatibility overloads (D-535, P-1) ──────────────
    /// <summary>Binary-compatibility overload for 3.36.0 callers; forwards to the 3.37.0 signature with its defaults (D-535, P-1).</summary>
    public static void WriteLinearized(Stream output, IEnumerable<PdfIndirectObject> objects, PdfDictionary trailer) => WriteLinearized(output, objects, trailer, null, false, null);

    // 3.33.0 (D-318): the binary comment on line 2 is written as Latin-1, so
    // its four bytes are above 127 (PDF 32000-1:2008 §7.5.2; ISO 19005-1
    // §6.1.2). Before, ASCII turned them into "????".
    private static readonly byte[] PdfHeader =
        Encoding.Latin1.GetBytes("%PDF-1.7\n%\xE2\xE3\xCF\xD3\n");

    // ── Public API ────────────────────────────────────────────────────────

    /// <summary>
    /// Returns only the objects reachable from the trailer by following every
    /// indirect reference (through dictionaries, arrays and stream
    /// dictionaries), starting from <c>/Root</c>, <c>/Info</c>, <c>/Encrypt</c>
    /// and <c>/ID</c>. Objects not reachable — orphans the pipeline left behind,
    /// such as the deeper members of an over-deep form chain that redaction
    /// blanked, or a flattened annotation's appearance stream — are dropped, so
    /// their bytes never reach the file (D-507/D-508 F-1). A single trailer
    /// walk; callers that must not leak orphaned plaintext (redaction,
    /// annotation flattening) run it just before writing.
    /// </summary>
    /// <param name="objects">The candidate indirect objects.</param>
    /// <param name="trailer">The trailer whose references define reachability.</param>
    /// <returns>The reachable subset, preserving the input order.</returns>
    public static List<PdfIndirectObject> KeepReachableFromTrailer(
        IEnumerable<PdfIndirectObject> objects, PdfDictionary trailer)
    {
        ArgumentNullException.ThrowIfNull(objects);
        ArgumentNullException.ThrowIfNull(trailer);

        List<PdfIndirectObject> list = new List<PdfIndirectObject>(objects);
        Dictionary<int, PdfPrimitive> byNumber = new Dictionary<int, PdfPrimitive>();
        foreach (PdfIndirectObject obj in list)
        {
            byNumber[obj.Id.ObjectNumber] = obj.Value;
        }

        HashSet<int> reachable = new HashSet<int>();
        Stack<PdfPrimitive> pending = new Stack<PdfPrimitive>();
        pending.Push(trailer);
        while (pending.Count > 0)
        {
            switch (pending.Pop())
            {
                case PdfReference r:
                    if (reachable.Add(r.ObjectId.ObjectNumber)
                        && byNumber.TryGetValue(r.ObjectId.ObjectNumber, out PdfPrimitive? target))
                    {
                        pending.Push(target);
                    }

                    break;
                case PdfDictionary d:
                    foreach (PdfName key in d.Keys)
                    {
                        pending.Push(d[key]);
                    }

                    break;
                case PdfArray a:
                    for (int i = 0; i < a.Count; i++)
                    {
                        pending.Push(a[i]);
                    }

                    break;
                case PdfStream st:
                    pending.Push(st.Dictionary);
                    break;
            }
        }

        List<PdfIndirectObject> kept = new List<PdfIndirectObject>(list.Count);
        foreach (PdfIndirectObject obj in list)
        {
            if (reachable.Contains(obj.Id.ObjectNumber))
            {
                kept.Add(obj);
            }
        }

        return kept;
    }

    /// <summary>
    /// Writes a complete PDF file containing the given indirect objects.
    /// </summary>
    /// <param name="output">The stream to write to. Must be writable.</param>
    /// <param name="objects">
    /// The indirect objects to include. Object 0 (the free list head) is
    /// added automatically and must not be included by the caller.
    /// </param>
    /// <param name="trailer">
    /// The trailer dictionary. <c>/Size</c> is computed automatically.
    /// <c>/Root</c> must be set by the caller.
    /// </param>
    /// <remarks>
    /// This low-level overload writes the object list it is given and has no
    /// <see cref="T:Chuvadi.Pdf.Documents.PdfDocument"/> to inspect, so it applies
    /// no signed-document guard of its own: a caller assembling objects that carry
    /// a signature is responsible for the signature policy. Document-level write
    /// paths (save, merge, stamp, repair and the rest) enforce that policy before
    /// they reach here (3.37.0, D-632).
    /// </remarks>
    public static void Write(
        Stream output,
        IEnumerable<PdfIndirectObject> objects,
        PdfDictionary trailer)
    {
        Write(output, objects, trailer, encryption: null);
    }

    /// <summary>
    /// Writes a linearized (Fast Web View) PDF.
    /// </summary>
    /// <param name="output">Writable output stream.</param>
    /// <param name="objects">Indirect objects to write.</param>
    /// <param name="trailer">Trailer dictionary with /Root.</param>
    /// <param name="preserveEncryption">
    /// A lock captured from an encrypted source document.
    /// Linearized output cannot yet carry encryption (3.37.0, D-421), so a
    /// non-null lock throws <see cref="PdfEncryptionException"/> rather than
    /// silently writing a decrypted copy. Null (the default) is the normal path.
    /// </param>
    /// <param name="allowSignatureInvalidation">
    /// When <see langword="false"/> (the default) and the objects carry a digital
    /// signature (a signed <c>/ByteRange</c> or a catalog <c>/Perms</c>),
    /// linearizing is refused with
    /// <see cref="LinearizedWriteNotSupportedException"/>, because renumbering the
    /// file invalidates the signature (3.37.0, D-528). Set <see langword="true"/>
    /// to linearize it anyway, producing a file whose signature no longer verifies.
    /// </param>
    /// <param name="onWarning">
    /// Optional sink notified when a signed document is linearized under
    /// <paramref name="allowSignatureInvalidation"/>: it receives a
    /// <see cref="PdfWarningKind.SignaturesInvalidated"/> warning so the voided
    /// signature is observable, since the writer has no <c>PdfDocument</c> of its
    /// own (3.37.0, D-530). Null (the default) linearizes silently.
    /// </param>
    /// <remarks>
    /// Per ISO 32000-1 Annex F, the output is laid out so that the first page
    /// can be rendered after reading only the file's prefix. Encryption is not
    /// yet supported in combination with linearization.
    /// </remarks>
    /// <exception cref="PdfEncryptionException">
    /// Thrown when <paramref name="preserveEncryption"/> is non-null, because
    /// linearization cannot yet preserve a source document's encryption.
    /// </exception>
    /// <exception cref="LinearizedWriteNotSupportedException">
    /// Thrown when the objects carry a signature and
    /// <paramref name="allowSignatureInvalidation"/> is <see langword="false"/>.
    /// </exception>
    public static void WriteLinearized(
        Stream output,
        IEnumerable<PdfIndirectObject> objects,
        PdfDictionary trailer,
        SourceEncryptionLock? preserveEncryption = null,
        bool allowSignatureInvalidation = false,
        Action<PdfWarning>? onWarning = null)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(objects);
        ArgumentNullException.ThrowIfNull(trailer);
        if (preserveEncryption is not null)
        {
            throw new PdfEncryptionException(
                "Linearized output cannot yet preserve source encryption; write without " +
                "linearization to keep encryption, or linearize without a preserve lock.");
        }

        List<PdfIndirectObject> list = new List<PdfIndirectObject>(objects);

        // D-528/D-530: linearizing renumbers the file's objects, which invalidates
        // any existing signature (a signed /ByteRange or a catalog /Perms). A
        // signed document is refused unless the caller opts in; when it opts in,
        // the voided signature is reported through onWarning (the writer has no
        // PdfDocument through which to raise it otherwise).
        if (ContainsSignature(list, trailer))
        {
            if (!allowSignatureInvalidation)
            {
                throw new LinearizedWriteNotSupportedException(
                    "Linearizing rewrites and renumbers the whole file and would invalidate the document's "
                    + "existing signature; pass allowSignatureInvalidation: true to linearize it anyway.");
            }

            onWarning?.Invoke(new PdfWarning(
                PdfWarningKind.SignaturesInvalidated, null, "WriteLinearized",
                "The document carried a digital signature; linearizing renumbered the file and invalidated it."));
        }

        // 3.37.0 (D-520): the linearized writer lays the file out per ISO
        // 32000-1 Annex F — objects renumbered so each page's objects are
        // consecutive, a first-page cross-reference section whose trailer
        // chains to the main one, and a primary hint stream with page offset,
        // shared object and (when there are outlines) outline hint tables. It
        // builds the whole file in memory and checks it before writing; input
        // it cannot lay out conformantly throws LinearizedWriteNotSupportedException
        // and nothing is written.
        LinearizedWriter.Write(output, list, trailer);
    }

    // D-528 (broadened in D-530): whether the objects carry a digital signature.
    // The writer has the whole file as a flat object list, so instead of walking
    // the AcroForm field tree it scans every object for a signature value
    // dictionary — one carrying a /ByteRange — which catches a signature reached
    // through /AcroForm /Fields, through a page's /Annots, or at any nesting
    // depth, with no depth cut-off that could answer "not signed". A non-empty
    // catalog /Perms (usage-rights / DocMDP) counts too. This mirrors, at the
    // object-list level, the fail-closed detector in PdfDocument.HasSignature, so
    // the linearized writer (which has no PdfDocument) refuses the same shapes.
    // Internal (D-632, F-2): PdfRepairer reuses it to guard a repaired signed file.
    internal static bool ContainsSignature(List<PdfIndirectObject> objects, PdfDictionary trailer)
    {
        Dictionary<int, PdfPrimitive> byNumber = new Dictionary<int, PdfPrimitive>();
        foreach (PdfIndirectObject obj in objects)
        {
            byNumber[obj.Id.ObjectNumber] = obj.Value;
        }

        PdfName byteRange = PdfName.Intern("ByteRange");
        foreach (PdfIndirectObject obj in objects)
        {
            PdfDictionary? dict = obj.Value as PdfDictionary ?? (obj.Value as PdfStream)?.Dictionary;
            if (dict is not null && dict.ContainsKey(byteRange))
            {
                return true;
            }
        }

        if (Follow(trailer.TryGetValue(PdfName.Root, out PdfPrimitive? root) ? root : null, byNumber) is PdfDictionary catalog
            && catalog.TryGetValue(PdfName.Intern("Perms"), out PdfPrimitive? permsValue)
            && Follow(permsValue, byNumber) is PdfDictionary perms && perms.Count > 0)
        {
            return true;
        }

        return false;
    }

    private static PdfPrimitive? Follow(PdfPrimitive? value, Dictionary<int, PdfPrimitive> byNumber)
    {
        for (int hops = 0; value is PdfReference reference && hops < 32; hops++)
        {
            value = byNumber.TryGetValue(reference.ObjectId.ObjectNumber, out PdfPrimitive? target) ? target : null;
        }

        return value is PdfStream stream ? stream.Dictionary : value;
    }

    /// <summary>
    /// Writes a PDF with optional encryption applied to every string and stream
    /// inside the written objects.
    /// </summary>
    /// <param name="output">Writable, seekable output stream.</param>
    /// <param name="objects">Indirect objects to write.</param>
    /// <param name="trailer">
    /// Trailer dictionary. When <paramref name="encryption"/> is supplied, this
    /// method appends an /Encrypt entry referencing a newly created encryption
    /// dictionary; the trailer must NOT already contain one.
    /// </param>
    /// <param name="encryption">
    /// Encryption configuration. When null, no encryption is applied.
    /// </param>
    /// <param name="synthesized">
    /// Which absent document-level metadata to synthesise. Defaults to
    /// <see cref="SynthesizedMetadata.All"/>, matching the standard behaviour;
    /// reduce it to suppress synthesis of /Info and/or /Metadata.
    /// </param>
    /// <param name="xrefStyle">
    /// The cross-reference format to emit. Defaults to
    /// <see cref="XrefStyle.Classic"/> (a plaintext cross-reference table).
    /// <see cref="XrefStyle.Stream"/> packs eligible objects into object
    /// streams and writes a compressed cross-reference stream, producing a
    /// smaller file (PDF 1.5+). Object streams compose with encryption: each
    /// container is encrypted as a whole and the cross-reference stream is left
    /// unencrypted, per ISO 32000-1 §7.6.
    /// </param>
    /// <param name="preserveEncryption">
    /// An opaque lock captured from an encrypted source document (3.36.0, item
    /// 4). When supplied, the source's <c>/Encrypt</c> dictionary and <c>/ID</c>
    /// are written back verbatim and objects are re-encrypted with the preserved
    /// file key, so the original passwords still open the output. Mutually
    /// exclusive with <paramref name="encryption"/>.
    /// </param>
    public static void Write(
        Stream output,
        IEnumerable<PdfIndirectObject> objects,
        PdfDictionary trailer,
        EncryptionOptions? encryption,
        SynthesizedMetadata synthesized = SynthesizedMetadata.All,
        XrefStyle xrefStyle = XrefStyle.Classic,
        SourceEncryptionLock? preserveEncryption = null)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(objects);
        ArgumentNullException.ThrowIfNull(trailer);
        if (encryption is not null && preserveEncryption is not null)
        {
            throw new ArgumentException(
                "Pass either new encryption options or a source encryption lock to preserve, not both.",
                nameof(preserveEncryption));
        }

        // D-523 C: work on a copy of the trailer. The writer adds /Size, /ID,
        // /Info and /Encrypt as it goes; mutating the caller's dictionary would
        // leak those into a trailer that is reused for a later write (a dangling
        // /Info reference made Poppler reconstruct). The entries are shared by
        // reference — only top-level keys are added — so the copy is cheap.
        PdfDictionary callerTrailer = trailer;
        trailer = new PdfDictionary(callerTrailer.Count);
        foreach (PdfName key in callerTrailer.Keys)
        {
            trailer.Set(key, callerTrailer[key]);
        }

        // Write PDF header.
        output.Write(PdfHeader, 0, PdfHeader.Length);

        // Build sorted object list.
        List<PdfIndirectObject> sortedObjects = new List<PdfIndirectObject>(objects);
        sortedObjects.Sort((a, b) => a.Id.ObjectNumber.CompareTo(b.Id.ObjectNumber));

        int maxObjectNumber = 0;
        foreach (PdfIndirectObject obj in sortedObjects)
        {
            if (obj.Id.ObjectNumber > maxObjectNumber)
            {
                maxObjectNumber = obj.Id.ObjectNumber;
            }
        }

        // Ensure the trailer carries a file identifier (/ID, ISO 32000-1 §14.4).
        // Without it some viewers (e.g. Adobe) synthesise one on open and then
        // prompt to save on close even after only viewing. The value is derived
        // from the document content, so the output is deterministic and any
        // caller-supplied /ID is preserved.
        byte[] fileId = GetOrCreateFileId(trailer, sortedObjects);

        // Document information (/Info) and XMP metadata (/Metadata on the
        // catalog). Deterministic — a fixed Producer plus identifiers derived
        // from the file id, no timestamps — so identical input stays
        // byte-identical. Any caller-supplied /Info or /Metadata is preserved.
        maxObjectNumber = AddDocumentMetadata(sortedObjects, trailer, fileId, maxObjectNumber, synthesized);

        // If encrypting, create the /Encrypt indirect object and append to objects.
        int encryptObjectNumber = -1;
        Encryptor? encryptor = null;
        bool encryptMetadata = true;

        if (encryption is not null)
        {
            encryptObjectNumber = maxObjectNumber + 1;
            PdfObjectId encryptId = new PdfObjectId(encryptObjectNumber, 0);

            PdfDictionary encryptDict = EncryptionDictionaryBuilder.Build(
                encryption, GetOrCreateFileId(trailer, sortedObjects));

            sortedObjects.Add(new PdfIndirectObject(encryptId, encryptDict));
            maxObjectNumber = encryptObjectNumber;

            trailer.Set(PdfName.Intern("Encrypt"), new PdfReference(encryptId));
            encryptor = new Encryptor(encryption.FileKey, encryption.Algorithm);
            encryptMetadata = encryption.EncryptMetadata;
        }
        else if (preserveEncryption is not null)
        {
            // D-421 (3.37.0): refuse to preserve a non-standard legacy RC4 key
            // length (not a standard 128-bit key) rather than write it back. The
            // 3.36.0 callers (PdfCompressor, PdfDocument.Save) already check this
            // before calling; enforcing it here too covers every writer that
            // threads a captured lock, so each one need not repeat the guard.
            if ((preserveEncryption.Algorithm == EncryptionAlgorithm.Rc4_40
                    || preserveEncryption.Algorithm == EncryptionAlgorithm.Rc4_128)
                && preserveEncryption.KeyBits != 128)
            {
                throw new PdfEncryptionException(
                    "Refusing to preserve a legacy RC4 key length that is not a standard 128-bit key; "
                    + "re-save with AES instead.");
            }

            // 3.36.0 (item 4): re-apply the source document's encryption. The
            // /Encrypt dictionary is written back verbatim (so every password,
            // permission and key-derivation entry is identical) and the source
            // /ID is restored (R≤4 hashes /ID[0] into the key), so both the
            // original owner and user passwords still open the output. The
            // objects are re-encrypted with the preserved file key.
            encryptObjectNumber = maxObjectNumber + 1;
            PdfObjectId encryptId = new PdfObjectId(encryptObjectNumber, 0);

            PdfDictionary encryptDict = new PdfDictionary(preserveEncryption.EncryptDictionary.Count);
            foreach (KeyValuePair<PdfName, PdfPrimitive> entry in preserveEncryption.EncryptDictionary)
            {
                encryptDict.Set(entry.Key, entry.Value);
            }

            sortedObjects.Add(new PdfIndirectObject(encryptId, encryptDict));
            maxObjectNumber = encryptObjectNumber;

            trailer.Set(PdfName.Intern("Encrypt"), new PdfReference(encryptId));
            if (preserveEncryption.Id is PdfArray preservedId)
            {
                trailer.Set(PdfName.Intern("ID"), preservedId);
            }

            encryptor = new Encryptor(preserveEncryption.CopyFileKey(), preserveEncryption.Algorithm);
            encryptMetadata = !(encryptDict.TryGetValue(PdfName.Intern("EncryptMetadata"), out PdfPrimitive? emv)
                && emv is PdfBoolean emb && !emb.Value);
        }

        if (xrefStyle == XrefStyle.Stream)
        {
            WriteObjectStreamBody(
                output, sortedObjects, trailer, maxObjectNumber,
                encryptor, encryptObjectNumber, encryptMetadata);
            return;
        }

        XrefTable xref = new XrefTable();

        foreach (PdfIndirectObject obj in sortedObjects)
        {
            PdfWorkScope.ThrowIfCancellationRequested();
            long offset = output.Position;
            PdfIndirectObject toWrite = obj;

            // Encrypt every object EXCEPT the /Encrypt dictionary itself.
            if (encryptor is not null && obj.Id.ObjectNumber != encryptObjectNumber)
            {
                PdfPrimitive encryptedValue = EncryptionVisitor.Transform(
                    obj.Value,
                    obj.Id.ObjectNumber,
                    obj.Id.Generation,
                    encryptor.Encrypt,
                    skipMetadataEncryption: !encryptMetadata);
                toWrite = new PdfIndirectObject(obj.Id, encryptedValue);
            }

            WriteIndirectObject(output, toWrite);
            xref.Set(new XrefEntry(obj.Id.ObjectNumber, obj.Id.Generation, offset));
        }

        // Xref + trailer + EOF.
        long xrefOffset = xref.Write(output);
        int size = maxObjectNumber + 1;
        trailer.Set(PdfName.Size, size);

        byte[] trailerLine = Encoding.ASCII.GetBytes("trailer\n");
        output.Write(trailerLine, 0, trailerLine.Length);
        WriteValue(output, trailer);
        output.WriteByte((byte)'\n');

        string startxref = $"\nstartxref\n{xrefOffset}\n%%EOF\n";
        byte[] startxrefBytes = Encoding.ASCII.GetBytes(startxref);
        output.Write(startxrefBytes, 0, startxrefBytes.Length);
    }

    /// <summary>
    /// Appends an incremental update section to an existing PDF, returning the
    /// resulting bytes. The original bytes are preserved verbatim, so any
    /// existing signatures on the source document remain valid.
    /// </summary>
    /// <remarks>
    /// <para>
    /// ISO 32000-1 §7.5.6 / ISO 32000-2 §7.5.6. The update section consists of:
    /// </para>
    /// <list type="number">
    ///   <item>The <paramref name="updatedObjects"/>, written in declaration
    ///   order with their existing object numbers. New objects use IDs at or
    ///   above the source's <c>/Size</c>; modifications reuse the original ID
    ///   and bump the generation if appropriate.</item>
    ///   <item>An xref table containing entries only for the objects in this
    ///   update (the obj-0 free entry stays in the original xref section
    ///   reached via the new trailer's <c>/Prev</c>).</item>
    ///   <item>A trailer dictionary copying <c>/Root</c> and <c>/ID</c> from
    ///   the original trailer, with <c>/Size</c> auto-computed and
    ///   <c>/Prev</c> set to the original startxref offset. Any entries
    ///   supplied in <paramref name="trailerOverlay"/> are merged on top.</item>
    ///   <item><c>startxref</c> pointing at this update's xref offset, then
    ///   <c>%%EOF</c>.</item>
    /// </list>
    /// <para>
    /// The catalog cannot be replaced via this method (its identity is
    /// established by <c>/Root</c> in the original trailer); to change the
    /// catalog's contents, include a new <see cref="PdfIndirectObject"/> for
    /// the catalog's object ID in <paramref name="updatedObjects"/>.
    /// </para>
    /// </remarks>
    /// <param name="originalPdfBytes">The unmodified source PDF.</param>
    /// <param name="updatedObjects">Objects to add or modify. Each carries its
    /// own ID; reusing an existing ID replaces that object in the document.</param>
    /// <param name="trailerOverlay">Optional trailer entries to add or override
    /// in the new trailer (e.g. updating <c>/Info</c> for modification metadata).
    /// <c>/Size</c> and <c>/Prev</c> are always controlled by the writer.</param>
    public static byte[] WriteIncrementalUpdate(
        byte[] originalPdfBytes,
        IEnumerable<PdfIndirectObject> updatedObjects,
        PdfDictionary? trailerOverlay = null)
    {
        ArgumentNullException.ThrowIfNull(originalPdfBytes);
        ArgumentNullException.ThrowIfNull(updatedObjects);

        // Parse the source so we know its trailer (for /Root, /ID, /Size) and the
        // startxref offset to chain via /Prev.
        long priorStartXref;
        PdfDictionary priorTrailer;
        using (MemoryStream srcStream = new(originalPdfBytes, writable: false))
        using (PdfReader reader = PdfReader.Open(srcStream, leaveOpen: false))
        {
            priorTrailer = reader.Trailer;
            priorStartXref = FindStartXrefInBytes(originalPdfBytes);
        }

        List<PdfIndirectObject> updates = new(updatedObjects);

        MemoryStream output = new();
        // Copy the original verbatim — DO NOT modify any byte.
        output.Write(originalPdfBytes, 0, originalPdfBytes.Length);

        // ISO 32000 says the new section starts on a new line. If the original
        // ends with %%EOF and a newline, fine; otherwise add one. Detect by
        // looking at the last byte.
        if (originalPdfBytes.Length == 0 || originalPdfBytes[^1] != (byte)'\n')
        {
            output.WriteByte((byte)'\n');
        }

        // ── Write each updated object ───────────────────────────────────
        XrefTable xref = new();
        // Per ISO 32000-1 §7.5.6, an update section's xref contains entries only
        // for the objects in this update. XrefTable's constructor seeds the
        // obj-0 free entry (correct for the file's first xref, but wrong here —
        // obj 0 lives in the original xref reached via /Prev). Remove it.
        xref.Remove(0);
        int maxObjectNumber = 0;
        foreach (PdfIndirectObject obj in updates)
        {
            PdfWorkScope.ThrowIfCancellationRequested();
            long offset = output.Position;
            if (obj.Id.ObjectNumber > maxObjectNumber)
            {
                maxObjectNumber = obj.Id.ObjectNumber;
            }
            WriteIndirectObject(output, obj);
            xref.Set(new XrefEntry(obj.Id.ObjectNumber, obj.Id.Generation, offset));
        }

        // ── Xref ────────────────────────────────────────────────────────
        long xrefOffset = xref.Write(output);

        // ── Trailer ─────────────────────────────────────────────────────
        // /Size = max(prior /Size, max-id-in-update + 1)
        int priorSize = 0;
        if (priorTrailer.TryGetValue(PdfName.Size, out PdfPrimitive? sizePrim)
            && sizePrim is PdfInteger sizeInt)
        {
            priorSize = sizeInt.Value;
        }
        int newSize = Math.Max(priorSize, maxObjectNumber + 1);

        PdfDictionary newTrailer = new();
        // Copy through the entries the new trailer should preserve.
        if (priorTrailer.TryGetValue(PdfName.Root, out PdfPrimitive? root))
        {
            newTrailer.Set(PdfName.Root, root);
        }
        if (priorTrailer.TryGetValue(PdfName.Intern("Info"), out PdfPrimitive? info))
        {
            newTrailer.Set(PdfName.Intern("Info"), info);
        }
        if (priorTrailer.TryGetValue(PdfName.Intern("Encrypt"), out PdfPrimitive? encrypt))
        {
            newTrailer.Set(PdfName.Intern("Encrypt"), encrypt);
        }
        if (priorTrailer.TryGetValue(PdfName.Intern("ID"), out PdfPrimitive? id))
        {
            newTrailer.Set(PdfName.Intern("ID"), id);
        }

        // Apply caller's overlay.
        if (trailerOverlay is not null)
        {
            foreach (KeyValuePair<PdfName, PdfPrimitive> kv in trailerOverlay)
            {
                newTrailer.Set(kv.Key, kv.Value);
            }
        }

        // /Size and /Prev are writer-controlled regardless of overlay.
        newTrailer.Set(PdfName.Size, newSize);
        newTrailer.Set(PdfName.Intern("Prev"), (PdfPrimitive)new PdfInteger((int)priorStartXref));

        byte[] trailerLine = Encoding.ASCII.GetBytes("trailer\n");
        output.Write(trailerLine, 0, trailerLine.Length);
        WriteValue(output, newTrailer);
        output.WriteByte((byte)'\n');

        string startxref = $"\nstartxref\n{xrefOffset}\n%%EOF\n";
        byte[] startxrefBytes = Encoding.ASCII.GetBytes(startxref);
        output.Write(startxrefBytes, 0, startxrefBytes.Length);

        return output.ToArray();
    }

    /// <summary>
    /// Scans the tail of a PDF byte array for the <c>startxref</c> keyword
    /// and returns the offset that follows it. Used by
    /// <see cref="WriteIncrementalUpdate"/>.
    /// </summary>
    private static long FindStartXrefInBytes(byte[] bytes)
    {
        const int BackwardScanLimit = 4096;
        int scanStart = Math.Max(0, bytes.Length - BackwardScanLimit);
        int scanLen = bytes.Length - scanStart;
        string tail = Encoding.Latin1.GetString(bytes, scanStart, scanLen);
        int idx = tail.LastIndexOf("startxref", StringComparison.Ordinal);
        if (idx < 0)
        {
            throw new InvalidOperationException(
                "Could not locate 'startxref' keyword near the end of the source PDF.");
        }
        int pos = idx + "startxref".Length;
        // Skip whitespace
        while (pos < tail.Length && (tail[pos] == ' ' || tail[pos] == '\r' || tail[pos] == '\n' || tail[pos] == '\t'))
        {
            pos++;
        }
        long value = 0;
        while (pos < tail.Length && tail[pos] >= '0' && tail[pos] <= '9')
        {
            value = (value * 10) + (tail[pos] - '0');
            pos++;
        }
        return value;
    }

    private static byte[] GetOrCreateFileId(
        PdfDictionary trailer,
        IReadOnlyList<PdfIndirectObject> objects)
    {
        if (trailer.TryGetValue(PdfName.Intern("ID"), out PdfPrimitive? idPrim) &&
            idPrim is PdfArray idArr && idArr.Count >= 1 && idArr[0] is PdfString idStr)
        {
            return idStr.Bytes;
        }

        // Derive a stable 16-byte identifier from the document content so the
        // output is deterministic (e.g. parallel and sequential redaction yield
        // byte-identical files) and §14.4-aligned (a content-based identifier).
        byte[] fid = new byte[16];
        using (IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
        {
            byte[] header = new byte[8];
            foreach (PdfIndirectObject obj in objects)
            {
                BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(0, 4), obj.Id.ObjectNumber);
                BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(4, 4), obj.Id.Generation);
                hash.AppendData(header);

                if (obj.Value is PdfStream stream && stream.RawBytes.Length > 0)
                {
                    hash.AppendData(stream.RawBytes);
                }
            }

            byte[] full = hash.GetHashAndReset();
            Array.Copy(full, fid, fid.Length);
        }

        PdfString idString = new PdfString(fid);
        trailer.Set(PdfName.Intern("ID"), new PdfArray([idString, idString]));
        return fid;
    }

    // ── Object serialisation ──────────────────────────────────────────────

    internal static void WriteIndirectObject(Stream output, PdfIndirectObject obj)
    {
        // Write: "N G obj\n<value>\nendobj\n"
        string header = $"{obj.Id.ObjectNumber} {obj.Id.Generation} obj\n";
        byte[] headerBytes = Encoding.ASCII.GetBytes(header);
        output.Write(headerBytes, 0, headerBytes.Length);
        WriteValue(output, obj.Value);
        byte[] endobj = Encoding.ASCII.GetBytes("\nendobj\n");
        output.Write(endobj, 0, endobj.Length);
    }

    internal static void WriteValue(Stream output, PdfPrimitive value)
    {
        switch (value)
        {
            case PdfNull _:
                WriteAscii(output, "null");
                break;

            case PdfBoolean b:
                WriteAscii(output, b.Value ? "true" : "false");
                break;

            case PdfPaddedInteger pi:
                // Width-preserving padded form, used by signature emitters that
                // need fixed-width /ByteRange slots so subsequent byte positions
                // don't shift when the placeholder is patched.
                WriteAscii(output, pi.ToString());
                break;

            case PdfInteger i:
                WriteAscii(output, i.Value.ToString(CultureInfo.InvariantCulture));
                break;

            case PdfReal r:
                WriteReal(output, r.Value);
                break;

            case PdfName n:
                WriteAscii(output, "/");
                WriteAscii(output, EncodeName(n.Value));
                break;

            case PdfString s:
                WriteString(output, s);
                break;

            case PdfReference rf:
                WriteAscii(output,
                    $"{rf.ObjectId.ObjectNumber} {rf.ObjectId.Generation} R");
                break;

            case PdfStream st:
                WriteStream(output, st);
                break;

            case PdfDictionary d:
                WriteDictionary(output, d);
                break;

            case PdfArray a:
                WriteArray(output, a);
                break;

            default:
                WriteAscii(output, "null");
                break;
        }
    }

    private static void WriteDictionary(Stream output, PdfDictionary dict)
    {
        WriteAscii(output, "<<");

        foreach (KeyValuePair<PdfName, PdfPrimitive> entry in dict)
        {
            WriteAscii(output, "\n/");
            WriteAscii(output, EncodeName(entry.Key.Value));
            WriteAscii(output, " ");
            WriteValue(output, entry.Value);
        }

        WriteAscii(output, "\n>>");
    }

    private static void WriteArray(Stream output, PdfArray array)
    {
        WriteAscii(output, "[");
        bool first = true;

        foreach (PdfPrimitive item in array)
        {
            if (!first)
            {
                WriteAscii(output, " ");
            }

            WriteValue(output, item);
            first = false;
        }

        WriteAscii(output, "]");
    }

    private static void WriteStream(Stream output, PdfStream stream)
    {
        // Update /Length to reflect actual raw bytes.
        PdfDictionary dict = stream.Dictionary;
        dict.Set(PdfName.Length, stream.RawBytes.Length);

        WriteDictionary(output, dict);
        WriteAscii(output, "\nstream\n");
        output.Write(stream.RawBytes, 0, stream.RawBytes.Length);
        WriteAscii(output, "\nendstream");
    }

    // "Chuvadi", hoisted per CA1861. Written as a hex string by WriteString.
    private static readonly byte[] ProducerBytes = Encoding.ASCII.GetBytes("Chuvadi");

    // Adds a deterministic /Info dictionary and an XMP /Metadata stream when the
    // document lacks them, returning the updated maximum object number. Both are
    // appended as indirect objects (so the encryption pass below covers them);
    // /Metadata is attached to a copy of the catalog to avoid mutating caller
    // state. Identifiers derive from the file id, keeping output reproducible.
    private static int AddDocumentMetadata(
        List<PdfIndirectObject> objects,
        PdfDictionary trailer,
        byte[] fileId,
        int maxObjectNumber,
        SynthesizedMetadata synthesized)
    {
        int next = maxObjectNumber;

        if ((synthesized & SynthesizedMetadata.Info) != 0 && !trailer.ContainsKey(PdfName.Intern("Info")))
        {
            next++;
            PdfDictionary info = new PdfDictionary();
            info.Set(PdfName.Intern("Producer"), new PdfString(ProducerBytes));
            info.Set(PdfName.Intern("Creator"), new PdfString(ProducerBytes));
            objects.Add(new PdfIndirectObject(new PdfObjectId(next, 0), info));
            trailer.Set(PdfName.Intern("Info"), new PdfReference(new PdfObjectId(next, 0)));
        }

        // /Metadata lives on the catalog (trailer /Root). Only add it when the
        // catalog is resolvable in this object set and does not already carry one.
        if ((synthesized & SynthesizedMetadata.Metadata) != 0
            && trailer.TryGetValue(PdfName.Root, out PdfPrimitive? rootPrim)
            && rootPrim is PdfReference rootRef)
        {
            int rootNum = rootRef.ObjectId.ObjectNumber;
            for (int i = 0; i < objects.Count; i++)
            {
                if (objects[i].Id.ObjectNumber != rootNum
                    || objects[i].Value is not PdfDictionary catalog
                    || catalog.ContainsKey(PdfName.Intern("Metadata")))
                {
                    continue;
                }

                next++;
                string idHex = Convert.ToHexString(fileId);
                byte[] xmp = BuildXmpPacket(idHex);

                PdfDictionary metaDict = new PdfDictionary();
                metaDict.Set(PdfName.Type, PdfName.Intern("Metadata"));
                metaDict.Set(PdfName.Intern("Subtype"), PdfName.Intern("XML"));
                metaDict.Set(PdfName.Length, xmp.Length);
                objects.Add(new PdfIndirectObject(new PdfObjectId(next, 0), new PdfStream(metaDict, xmp)));

                PdfDictionary catalogCopy = new PdfDictionary();
                foreach (KeyValuePair<PdfName, PdfPrimitive> entry in catalog)
                {
                    catalogCopy.Set(entry.Key, entry.Value);
                }

                catalogCopy.Set(PdfName.Intern("Metadata"), new PdfReference(new PdfObjectId(next, 0)));
                objects[i] = new PdfIndirectObject(objects[i].Id, catalogCopy);
                break;
            }
        }

        return next;
    }

    // Minimal, valid XMP packet. Identifiers come from the file id so the packet
    // is deterministic. No timestamps, for reproducible output.
    private static byte[] BuildXmpPacket(string idHex)
    {
        string xml =
            "<?xpacket begin=\"\" id=\"W5M0MpCehiHzreSzNTczkc9d\"?>\n" +
            "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\">\n" +
            "  <rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\">\n" +
            "    <rdf:Description rdf:about=\"\"\n" +
            "        xmlns:pdf=\"http://ns.adobe.com/pdf/1.3/\"\n" +
            "        xmlns:xmp=\"http://ns.adobe.com/xap/1.0/\"\n" +
            "        xmlns:dc=\"http://purl.org/dc/elements/1.1/\"\n" +
            "        xmlns:xmpMM=\"http://ns.adobe.com/xap/1.0/mm/\">\n" +
            "      <pdf:Producer>Chuvadi</pdf:Producer>\n" +
            "      <xmp:CreatorTool>Chuvadi</xmp:CreatorTool>\n" +
            "      <dc:format>application/pdf</dc:format>\n" +
            "      <xmpMM:DocumentID>uuid:" + idHex + "</xmpMM:DocumentID>\n" +
            "      <xmpMM:InstanceID>uuid:" + idHex + "</xmpMM:InstanceID>\n" +
            "    </rdf:Description>\n" +
            "  </rdf:RDF>\n" +
            "</x:xmpmeta>\n" +
            "<?xpacket end=\"w\"?>";
        return Encoding.UTF8.GetBytes(xml);
    }

    private static void WriteString(Stream output, PdfString s)
    {
        // Write as hex string for simplicity — always unambiguous.
        WriteAscii(output, "<");
        byte[] bytes = s.Bytes;

        foreach (byte b in bytes)
        {
            WriteAscii(output, b.ToString("X2", CultureInfo.InvariantCulture));
        }

        WriteAscii(output, ">");
    }

    private static void WriteReal(Stream output, double value)
    {
        // 3.35.0 (backlog 66, D-385): the fewest significant digits, from 6
        // up to 9, that keep the value to single precision (relative error
        // at most 1e-7). Before, every real kept only 6 digits, so a /BBox
        // of 1.0833334 was written as 1.08333 and a clip edge moved across
        // a pixel centre. Values computed in single precision still write
        // short (0.1f is "0.1", not "0.100000001").
        string formatted = ShortestReal(value);

        // 3.32.0 (D-278): .NET switches to an exponent (1E+06, 4.29496E+09,
        // 1E-05, 1.23E-10) for large and tiny magnitudes, which is not PDF real
        // syntax (ISO 32000-1 §7.3.3). D-525 A-2 (data integrity): expand the
        // exponent into plain digits WITHOUT losing precision — shift the
        // round-trip mantissa's decimal point by the exponent. The earlier path
        // capped six decimals ("0.######"), so 0.00001234 became 0.000012 and
        // 1E-07 collapsed to 0.0; now every digit the value carries is written.
        if (formatted.Contains('E') || formatted.Contains('e'))
        {
            formatted = ExpandExponent(formatted);
        }

        // Ensure a decimal point is present (PDF requires reals to have one).
        if (!formatted.Contains('.'))
        {
            formatted += ".0";
        }

        WriteAscii(output, formatted);
    }

    // Rewrites a decimal string in scientific notation (e.g. "1.234E-05",
    // "1.23E-10", "-1.5E+16") as plain fixed-point digits with no exponent and no
    // loss: the shortest round-trip mantissa is kept whole and its decimal point
    // is shifted by the exponent. PDF reals permit no exponent (ISO 32000-1
    // §7.3.3), so this runs on every value .NET formats with one. Values beyond
    // about 17 significant digits are already held as doubles by the reader, so
    // they carry no more precision than this preserves.
    private static string ExpandExponent(string s)
    {
        int eIndex = s.IndexOf('E');
        if (eIndex < 0)
        {
            eIndex = s.IndexOf('e');
        }

        if (eIndex < 0)
        {
            return s;
        }

        string sign = string.Empty;
        string mantissa = s.Substring(0, eIndex);
        if (mantissa.StartsWith("-", StringComparison.Ordinal))
        {
            sign = "-";
            mantissa = mantissa.Substring(1);
        }
        else if (mantissa.StartsWith("+", StringComparison.Ordinal))
        {
            mantissa = mantissa.Substring(1);
        }

        int exponent = int.Parse(s.Substring(eIndex + 1), CultureInfo.InvariantCulture);
        int dot = mantissa.IndexOf('.');
        string digits = dot < 0 ? mantissa : mantissa.Remove(dot, 1);
        int pointPos = (dot < 0 ? mantissa.Length : dot) + exponent;

        string result;
        if (pointPos <= 0)
        {
            result = "0." + new string('0', -pointPos) + digits;
        }
        else if (pointPos >= digits.Length)
        {
            result = digits + new string('0', pointPos - digits.Length);
        }
        else
        {
            result = digits.Substring(0, pointPos) + "." + digits.Substring(pointPos);
        }

        return sign + result;
    }

    private static string ShortestReal(double value)
    {
        // D-523 A (data integrity): a real must never be written with fewer
        // digits than it carries, or a value read from the source would change
        // on save (e.g. 58.421211 must not become 58.42121). A value that
        // originated in single precision — a clip edge or coordinate computed as
        // a float — is written in its short single-precision form (so 0.1f stays
        // "0.1", not "0.100000001"); every other value is written with full
        // round-trip precision. .NET's default formatting is the shortest string
        // that parses back to the exact value.
        float single = (float)value;
        if ((double)single == value)
        {
            string shortForm = single.ToString(CultureInfo.InvariantCulture);

            // The short single-precision form reads back exactly (e.g. 612.5):
            // shortest and lossless.
            if (double.Parse(shortForm, CultureInfo.InvariantCulture) == value)
            {
                return shortForm;
            }

            // D-525 A-3 (data integrity): a value can equal a float exactly yet
            // have a short float form that reads back as a DIFFERENT double once
            // the magnitude is large (e.g. -1234567.25 → "-1234567.2"). A value
            // that round-trips in 15 significant digits is a clean decimal — most
            // likely read from the source — and is written in full so the save
            // never changes it. Only a value that needs the full double precision
            // to round-trip is genuine single-precision noise (a clip edge
            // computed as a float, e.g. 0.1f) and keeps its short form (D-523).
            if (double.Parse(value.ToString("G15", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture) == value)
            {
                return value.ToString(CultureInfo.InvariantCulture);
            }

            return shortForm;
        }

        return value.ToString(CultureInfo.InvariantCulture);
    }

    private static string EncodeName(string name)
    {
        // Encode every character that is not a regular character with #XX, per
        // PDF 32000-1:2008 §7.3.5: the escape character '#', whitespace and
        // non-ASCII (outside 33..126), AND the delimiters ( ) < > [ ] { } / %.
        // D-523 B: a name whose value contains a delimiter (e.g. the MIME
        // subtype "text/plain" seen in PDF/A-3 and e-invoice attachments) was
        // written verbatim as /text/plain — two names — which shifts the
        // surrounding dictionary's keys and corrupts the file. Escaping the
        // delimiters writes it as /text#2Fplain, which reads back exactly.
        StringBuilder sb = new StringBuilder(name.Length);

        foreach (char c in name)
        {
            if (c == '#' || c < 33 || c > 126 || IsNameDelimiter(c))
            {
                sb.Append('#');
                sb.Append(((int)c).ToString("X2", CultureInfo.InvariantCulture));
            }
            else
            {
                sb.Append(c);
            }
        }

        return sb.ToString();
    }

    // The PDF delimiter characters (§7.2.2) — never regular characters, so they
    // must be #XX-escaped inside a name.
    private static bool IsNameDelimiter(char c) =>
        c is '(' or ')' or '<' or '>' or '[' or ']' or '{' or '}' or '/' or '%';

    private static void WriteAscii(Stream output, string text)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(text);
        output.Write(bytes, 0, bytes.Length);
    }

    // ── Object streams + cross-reference stream (PDF 1.5+, §7.5.7 / §7.5.8) ──

    // Maximum objects packed into a single object stream. Chunking keeps each
    // /ObjStm container a manageable size, matching common producers (Acrobat,
    // qpdf) rather than emitting one monolithic stream.
    private const int MaxObjectsPerObjectStream = 200;

    private static readonly DeflateFilter FlateFilter = new DeflateFilter();

    // Writes the body (objects, object streams, and cross-reference stream) in
    // PDF 1.5+ form. The PDF header has already been written; encryption setup
    // (the /Encrypt object and the encryptor) has already been performed by the
    // caller. Object streams compose with encryption: each container is
    // encrypted as a whole and the objects packed inside it are never encrypted
    // individually; the /Encrypt dictionary and the cross-reference stream are
    // left unencrypted (ISO 32000-1 §7.6).
    private static void WriteObjectStreamBody(
        Stream output,
        List<PdfIndirectObject> sortedObjects,
        PdfDictionary trailer,
        int maxObjectNumber,
        Encryptor? encryptor,
        int encryptObjectNumber,
        bool encryptMetadata)
    {
        // Partition: streams, any non-zero-generation object, and the /Encrypt
        // dictionary must be written as direct indirect objects; everything else
        // (plain dictionaries, arrays, and scalars at generation 0) is eligible
        // to be packed into an object stream (§7.5.7).
        List<PdfIndirectObject> direct = new List<PdfIndirectObject>();
        List<PdfIndirectObject> compressible = new List<PdfIndirectObject>();
        foreach (PdfIndirectObject obj in sortedObjects)
        {
            PdfWorkScope.ThrowIfCancellationRequested();
            if (obj.Id.ObjectNumber == encryptObjectNumber
                || obj.Id.Generation != 0
                || obj.Value is PdfStream)
            {
                direct.Add(obj);
            }
            else
            {
                compressible.Add(obj);
            }
        }

        // Pack compressible objects into chunked /ObjStm containers, each a new
        // direct stream object numbered above the input's maximum. Each packed
        // object records its (container number, index-in-stream) for its type-2
        // cross-reference entry.
        int nextObjectNumber = maxObjectNumber;
        Dictionary<int, CompressedLocation> compressedLocations =
            new Dictionary<int, CompressedLocation>();
        List<PdfIndirectObject> containers = new List<PdfIndirectObject>();

        for (int start = 0; start < compressible.Count; start += MaxObjectsPerObjectStream)
        {
            int count = Math.Min(MaxObjectsPerObjectStream, compressible.Count - start);
            nextObjectNumber++;
            int containerNumber = nextObjectNumber;
            containers.Add(BuildObjectStream(
                compressible, start, count, containerNumber, compressedLocations));
        }

        // The cross-reference stream is itself an indirect object, numbered last.
        nextObjectNumber++;
        int xrefObjectNumber = nextObjectNumber;

        // Write all direct objects plus the containers in ascending object-number
        // order, recording byte offsets. Streams (including containers) are
        // encrypted as whole objects when encryption is active.
        List<PdfIndirectObject> directAndContainers = new List<PdfIndirectObject>(direct);
        directAndContainers.AddRange(containers);
        directAndContainers.Sort((a, b) => a.Id.ObjectNumber.CompareTo(b.Id.ObjectNumber));

        Dictionary<int, long> offsets = new Dictionary<int, long>();
        foreach (PdfIndirectObject obj in directAndContainers)
        {
            PdfWorkScope.ThrowIfCancellationRequested();
            long offset = output.Position;
            PdfIndirectObject toWrite = obj;

            if (encryptor is not null && obj.Id.ObjectNumber != encryptObjectNumber)
            {
                PdfPrimitive encryptedValue = EncryptionVisitor.Transform(
                    obj.Value,
                    obj.Id.ObjectNumber,
                    obj.Id.Generation,
                    encryptor.Encrypt,
                    skipMetadataEncryption: !encryptMetadata);
                toWrite = new PdfIndirectObject(obj.Id, encryptedValue);
            }

            WriteIndirectObject(output, toWrite);
            offsets[obj.Id.ObjectNumber] = offset;
        }

        // The cross-reference stream begins at the current position and is its
        // own in-use entry.
        long xrefOffset = output.Position;
        offsets[xrefObjectNumber] = xrefOffset;

        // Build cross-reference entries in ascending object-number order: object 0
        // is the free-list head, written objects are in-use (type 1), and packed
        // objects are compressed (type 2).
        List<int> presentNumbers = new List<int> { 0 };
        foreach (int number in offsets.Keys)
        {
            presentNumbers.Add(number);
        }

        foreach (int number in compressedLocations.Keys)
        {
            presentNumbers.Add(number);
        }

        presentNumbers.Sort();

        long maxOffset = xrefOffset;
        int maxField2 = 0;
        int maxField3 = 65535; // object 0's generation (free-list head)
        List<XrefEntry> entries = new List<XrefEntry>(presentNumbers.Count);
        foreach (int number in presentNumbers)
        {
            if (number == 0)
            {
                entries.Add(XrefEntry.Free(0, 65535, 0));
                continue;
            }

            if (offsets.TryGetValue(number, out long offset))
            {
                entries.Add(new XrefEntry(number, 0, offset));
                if (offset > maxOffset)
                {
                    maxOffset = offset;
                }
            }
            else
            {
                CompressedLocation location = compressedLocations[number];
                entries.Add(XrefEntry.Compressed(number, location.Container, location.Index));
                if (location.Container > maxField2)
                {
                    maxField2 = location.Container;
                }

                if (location.Index > maxField3)
                {
                    maxField3 = location.Index;
                }
            }
        }

        if (maxOffset > maxField2)
        {
            maxField2 = (int)maxOffset;
        }

        int w2 = ByteWidth(maxField2);
        int w3 = Math.Max(2, ByteWidth(maxField3));

        XrefStreamTable xrefStreamTable = new XrefStreamTable();
        foreach (XrefEntry entry in entries)
        {
            xrefStreamTable.Add(entry);
        }

        byte[] encoded = xrefStreamTable.Encode(1, w2, w3);
        byte[] compressed = FlateEncode(encoded);

        PdfDictionary xrefDict = new PdfDictionary();
        xrefDict.Set(PdfName.Type, PdfName.Intern("XRef"));
        xrefDict.Set(PdfName.Size, xrefObjectNumber + 1);
        xrefDict.Set(PdfName.Intern("W"), new PdfArray(
        [
            new PdfInteger(1),
            new PdfInteger(w2),
            new PdfInteger(w3),
        ]));
        xrefDict.Set(PdfName.Intern("Index"), BuildIndexArray(presentNumbers));
        CopyTrailerEntry(trailer, xrefDict, PdfName.Root);
        CopyTrailerEntry(trailer, xrefDict, PdfName.Intern("Info"));
        CopyTrailerEntry(trailer, xrefDict, PdfName.Intern("ID"));
        CopyTrailerEntry(trailer, xrefDict, PdfName.Intern("Encrypt"));
        xrefDict.Set(PdfName.Filter, PdfName.FlateDecode);
        xrefDict.Set(PdfName.Length, compressed.Length);

        // The cross-reference stream is never encrypted (§7.6): write it directly.
        WriteIndirectObject(
            output,
            new PdfIndirectObject(
                new PdfObjectId(xrefObjectNumber, 0), new PdfStream(xrefDict, compressed)));

        string startxref = $"startxref\n{xrefOffset}\n%%EOF\n";
        byte[] startxrefBytes = Encoding.ASCII.GetBytes(startxref);
        output.Write(startxrefBytes, 0, startxrefBytes.Length);
    }

    // Builds one /ObjStm container holding the objects compressible[start ..
    // start+count). Returns the container as a direct stream object and records
    // each packed object's location in compressedLocations.
    private static PdfIndirectObject BuildObjectStream(
        List<PdfIndirectObject> compressible,
        int start,
        int count,
        int containerNumber,
        Dictionary<int, CompressedLocation> compressedLocations)
    {
        // §7.5.7 content layout: N "objNum offset" header pairs (offsets relative
        // to /First) followed by the bare object values concatenated.
        using MemoryStream payload = new MemoryStream();
        StringBuilder header = new StringBuilder();
        for (int i = 0; i < count; i++)
        {
            PdfIndirectObject inner = compressible[start + i];
            long offsetInPayload = payload.Position;
            header.Append(inner.Id.ObjectNumber.ToString(CultureInfo.InvariantCulture));
            header.Append(' ');
            header.Append(offsetInPayload.ToString(CultureInfo.InvariantCulture));
            header.Append(' ');

            WriteValue(payload, inner.Value);
            payload.WriteByte((byte)'\n');

            compressedLocations[inner.Id.ObjectNumber] =
                new CompressedLocation(containerNumber, i);
        }

        byte[] headerBytes = Encoding.ASCII.GetBytes(header.ToString());
        int first = headerBytes.Length;
        byte[] payloadBytes = payload.ToArray();

        byte[] content = new byte[first + payloadBytes.Length];
        Array.Copy(headerBytes, 0, content, 0, first);
        Array.Copy(payloadBytes, 0, content, first, payloadBytes.Length);

        byte[] compressed = FlateEncode(content);

        PdfDictionary dict = new PdfDictionary();
        dict.Set(PdfName.Type, PdfName.Intern("ObjStm"));
        dict.Set(PdfName.Intern("N"), count);
        dict.Set(PdfName.Intern("First"), first);
        dict.Set(PdfName.Filter, PdfName.FlateDecode);
        dict.Set(PdfName.Length, compressed.Length);

        return new PdfIndirectObject(
            new PdfObjectId(containerNumber, 0), new PdfStream(dict, compressed));
    }

    // Builds the /Index array for a cross-reference stream from the sorted set of
    // present object numbers, grouping consecutive numbers into subsections.
    private static PdfArray BuildIndexArray(List<int> sortedNumbers)
    {
        List<PdfPrimitive> items = new List<PdfPrimitive>();
        int i = 0;
        while (i < sortedNumbers.Count)
        {
            int runStart = sortedNumbers[i];
            int runCount = 1;
            while (i + 1 < sortedNumbers.Count
                && sortedNumbers[i + 1] == sortedNumbers[i] + 1)
            {
                runCount++;
                i++;
            }

            items.Add(new PdfInteger(runStart));
            items.Add(new PdfInteger(runCount));
            i++;
        }

        return new PdfArray(items);
    }

    private static void CopyTrailerEntry(PdfDictionary source, PdfDictionary target, PdfName key)
    {
        if (source.TryGetValue(key, out PdfPrimitive? value))
        {
            target.Set(key, value);
        }
    }

    private static byte[] FlateEncode(byte[] data)
    {
        using MemoryStream input = new MemoryStream(data, writable: false);
        using MemoryStream output = new MemoryStream();
        FlateFilter.Encode(input, output);
        return output.ToArray();
    }

    private static int ByteWidth(int value)
    {
        if (value <= 0xFF)
        {
            return 1;
        }

        if (value <= 0xFFFF)
        {
            return 2;
        }

        if (value <= 0xFFFFFF)
        {
            return 3;
        }

        return 4;
    }

    // The location of an object packed inside an object stream: the container's
    // object number and the zero-based index of the object within it.
    private readonly struct CompressedLocation
    {
        public CompressedLocation(int container, int index)
        {
            Container = container;
            Index = index;
        }

        public int Container { get; }

        public int Index { get; }
    }
}
