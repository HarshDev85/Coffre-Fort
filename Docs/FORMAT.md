# Format of the vault files (`.enc`)

This document is enough to write a program that opens a vault backup without the application. `Tools/recover-vault.mjs` is one: it only needs Node.js.

The vault stored in the browser (IndexedDB) and the exported backup have the same format.

## 1. Envelope

A `.enc` file is a JSON object encoded in UTF-8. Only the encryption metadata is readable.

| Field | Type | Value |
|---|---|---|
| `schemaVersion` | integer | `1` |
| `kdf` | string | `PBKDF2-SHA256` |
| `iterations` | integer | From 600,000 to 5,000,000 |
| `salt` | string | Base64, 16 bytes. The same for every save of a vault |
| `cipher` | string | `AES-256-GCM` |
| `iv` | string | Base64, 12 bytes. New for each save |
| `ciphertext` | string | Base64: encrypted content followed by the authentication tag (last 16 bytes) |
| `updatedAt` | string | Date of the save, ISO 8601, UTC |

Base64 is the standard alphabet with padding (RFC 4648, section 4). The order of the fields does not matter.

## 2. Decryption

1. **Key**: PBKDF2 with HMAC-SHA-256, over the passphrase encoded in UTF-8, with the decoded `salt` and `iterations`; 32 bytes.
2. **Additional authenticated data**: these seven values **exactly as written in the file**, joined by `|` and encoded in UTF-8. The Base64 values are not decoded, the date is not reformatted.

   ```text
   schemaVersion|kdf|iterations|salt|cipher|iv|updatedAt
   ```

3. **Content**: AES-256-GCM with this key, the decoded `iv`, the additional data, and a tag of 128 bits. The result is a JSON text in UTF-8.

A failed authentication means a wrong passphrase or an altered file: the two cannot be distinguished.

The application does not normalize the passphrase. An accented letter can be typed as one or two Unicode characters depending on the system: when a passphrase is refused, try its NFC and NFD forms.

## 3. Content

```json
{ "version": 5, "entries": [ ], "deleted": [ ], "user": null, "sharing": null }
```

| Form | Content |
|---|---|
| Version 5 | Current form |
| Version 4 | No `sharing`, no `origin` in the entries |
| Version 3 | No `user` |
| Version 2 | No `previousDates` nor `otherVersions` |
| Version 1 | `{ "version": 1, "entries": [ ] }`: no deleted entries |
| First files | The bare list of entries (`[ ... ]`), without version |

Every form must still be read. The application writes the current one at its next save.

| Field of an entry | Type | Content |
|---|---|---|
| `id` | string | UUID, unique in the vault |
| `label` | string | Name, never blank |
| `username` | string or `null` | User name or e-mail address |
| `password` | string | Password, never blank |
| `url` | string or `null` | Web address |
| `description` | string or `null` | Free text, may have several lines |
| `createdAt` | string | Creation date, ISO 8601, UTC |
| `updatedAt` | string | Date of the last change, ISO 8601, UTC |
| `previousDates` | array of strings | Dates (`updatedAt`) of the versions already replaced, without their content |
| `otherVersions` | array | Versions changed on another device at the same time, the latest first: `label`, `username`, `password`, `url`, `description`, `updatedAt` |
| `origin` | object, optional | Only for an entry received from another user: `senderKey` (public signing key of the sender), `entryId` (entry in the vault of the sender), `shareIds` (copies already taken into account) |

`deleted` holds the trace of each deleted entry, without its content, so that another device does not bring the entry back:

| Field of a deletion | Type | Content |
|---|---|---|
| `id` | string | UUID of the deleted entry |
| `deletedAt` | string | Date of the deletion, ISO 8601, UTC, always after the last change of the entry |
| `previousDates` | array of strings | Dates of every version known when the entry was deleted. Empty in a file of version 2: the deletion then applies to the versions dated before it |

An identifier is used only once in a file: by an entry or by a deletion.

`user` holds the last renaming of the user, so that the other devices follow it; `null` when the user never changed name:

| Field of the user | Type | Content |
|---|---|---|
| `name` | string | The new first name, as typed (40 characters at most) |
| `changedAt` | string | Date of the renaming, ISO 8601, UTC |

`sharing` holds what the user needs to exchange copies of entries (section 6); `null` before the first synchronisation. The keys are in Base64: uncompressed P-256 point (65 bytes) for the public ones, PKCS #8 for the private ones.

| Field of the sharing | Type | Content |
|---|---|---|
| `keys` | object or `null` | `encryptionKey`, `encryptionPrivateKey`, `signingKey`, `signingPrivateKey`, `createdAt` |
| `confirmed` | array | The people already met, or whose code was compared: `identity` (`name`, `encryptionKey`, `signingKey`) and `confirmedAt` |

### Merging two devices

The date of a version identifies it: the application adds a random part (less than 100 ms, in steps of 100 ns) so that two devices never give the same one. For each entry:

1. A version is dropped only when the other device has its date in `previousDates` (replaced or deleted there) and no longer holds it. Every other version is kept.
2. The latest version left becomes the entry, the others go to `otherVersions`. Versions with the same content count once.
3. When no version is left, the entry stays deleted. A change that the deletion did not know brings it back.
4. The previous dates of both devices are joined.

For the name of the user, the latest renaming is kept. For the sharing, the oldest keys and every confirmed person are kept.

Choosing a version is a change like any other: the entry gets a new `updatedAt`, and the dates of the versions shown to the user go to `previousDates`. Different choices made on two devices are therefore both kept.

The clocks only decide which version is shown first: a wrong clock never drops a password.

## 4. Versions

There are two independent version numbers:

- `schemaVersion` (envelope, readable): increase it when the encryption or the envelope changes.
- `version` (content, encrypted): increase it as soon as something is added to the content. An older application would lose it at its next save, so it refuses a higher version instead.

Rules for any change:

- Every version ever written must still be read by the application and by `Tools/recover-vault.mjs`.
- Add a sample file to `Tests/Vectors` for the new version. Never change nor remove the existing ones.
- Update this document in the same commit.

## 5. Sample files

`Tests/Vectors` holds one file per form of the content. `expected.json` gives their passphrase, their entries, their deletions (from version 2) and the whole content of versions 3 to 5, all fictitious. All the files have the same key:

| Step | Value |
|---|---|
| Passphrase | `Exemple public, à ne jamais réutiliser` (NFC) |
| `salt` | `AAECAwQFBgcICQoLDA0ODw==` |
| `iterations` | `600000` |
| Key (hexadecimal) | `e2f68cfe0bdc46fcf63524077f7b044cc82bdec347afdaf54b1dc110d9715f3c` |

Additional authenticated data of `vault-content-v1.enc`:

```text
1|PBKDF2-SHA256|600000|AAECAwQFBgcICQoLDA0ODw==|AES-256-GCM|QEFCQ0RFRkdISUpL|2026-01-04T12:00:00.0000000+00:00
```

The salt and the IV of these files are predictable, for the example only: a real file uses random values.

`share.json` holds the keys of a sender and of a recipient, a content, the code of the recipient, and this content sealed by the application and by the .NET code of the tests. These keys are public: never use them.

## 6. Copies sent to another user

These files are temporary: they are not needed to recover a vault.

| File in the synchronisation folder | Content |
|---|---|
| `share--keys/<user>.enc` | Clear JSON: `name`, `encryptionKey`, `signingKey` of the user |
| `share--<recipient>/<32 hexadecimal digits>.enc` | A sealed copy |

`<user>` is the simplified first name, which never holds two hyphens in a row.

A sealed copy is a JSON object: `schemaVersion` (`1`), `recipientKey`, `ephemeralKey` (public key used once), `salt` (16 bytes), `iv` (12 bytes), `ciphertext` (followed by its tag of 16 bytes), all in Base64.

1. **Content**: JSON text with `version` (`1`), `id`, `sentAt`, `sender` (`name`, `encryptionKey`, `signingKey`), `recipientKey`, `entryId`, `label`, `username`, `password`, `url`, `description`; spaces are added up to a multiple of 512 characters, so that the size does not tell the length of the password.
2. **Signature**: ECDSA P-256 with SHA-256 (64 bytes, `r` then `s`) over `vault-share-v1`, a zero byte, and the content, in UTF-8. The text to encrypt is `{ "content": "...", "signature": "..." }`: the sender cannot be read on the router.
3. **Key**: ECDH P-256 between the key used once and the one of the recipient (32 bytes), then HKDF-SHA-256 with `salt` and the information `vault-share-v1|ephemeralKey|recipientKey`; 32 bytes.
4. **Encryption**: AES-256-GCM with the additional data `vault-share-v1|schemaVersion|recipientKey|ephemeralKey|salt|iv`.

The recipient checks the signature with the key inside the content, that `recipientKey` is their own, then that the sender is not already known with other keys or another name.

**Code of a user**: PBKDF2-SHA-256, 600,000 iterations, over `encryptionKey|signingKey` with the salt `vault-share-v1|code`; the 32 bytes, read as a big-endian integer, modulo 10^16, on 16 digits.
