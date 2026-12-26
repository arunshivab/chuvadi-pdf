# SourceEncryptionLock

**Class** in `Chuvadi.Pdf.Encryption` (Encryption)

Captures the encryption of a source document so a rewrite can keep it byte-for-byte: the same `/Encrypt` dictionary (and therefore the same owner and user passwords, permissions and key derivation) and the same file identifier. Obtain one from `PdfDocument.CaptureEncryptionLock()` and pass it to a save that preserves encryption.

```csharp
public sealed class SourceEncryptionLock
```

## Remarks

The raw file encryption key is held internally and is never exposed by any public member — the lock can re-apply the encryption but cannot hand the key out. A lock keeps a document's protection; it does not weaken it, so a consumer refuses to write it back with a legacy RC4 key length that is not a standard 128-bit key (see `KeyBits`).

## Properties

### `Algorithm`

```csharp
EncryptionAlgorithm Algorithm
```

Gets the source document's stream encryption algorithm.

### `KeyBits`

```csharp
int KeyBits
```

Gets the source document's file-key length in bits (the `/Length` entry).

## Methods

### `HasSameProtectionAs`

```csharp
bool HasSameProtectionAs(SourceEncryptionLock other)
```

Tests whether this lock protects a document with the same security as `other` (3.37.0, D-421): the same algorithm and key length, the same file key, the same `/ID`, and the same owner/user password hashes in the `/Encrypt` dictionary. Locks captured from two copies of the same encrypted file compare equal; locks from differently encrypted files do not. Used to detect a mismatched-protection join before writing, without ever exposing the file key.

**Parameters**

- `other` — The lock to compare against.

**Returns:** `true` when both locks carry the same protection.

---

_Source: [`src/Chuvadi.Pdf.Encryption/SourceEncryptionLock.cs`](../../../src/Chuvadi.Pdf.Encryption/SourceEncryptionLock.cs)_
_Generated from XML doc comments. Do not edit; regenerate with `python tools/gen_api_docs.py`._
