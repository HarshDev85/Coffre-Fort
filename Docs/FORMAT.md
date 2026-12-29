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
{ "version": 2, "entries": [ ], "deleted": [ ] }
```

| Form | Content |
|---|---|
| Version 2 | Current form |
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

`deleted` holds the trace of each deleted entry, without its content, so that another device does not bring the entry back:

| Field of a deletion | Type | Content |
|---|---|---|
| `id` | string | UUID of the deleted entry |
| `deletedAt` | string | Date of the deletion, ISO 8601, UTC, always after the last change of the entry |

An identifier is used only once in a file: by an entry or by a deletion.

## 4. Versions

There are two independent version numbers:

- `schemaVersion` (envelope, readable): increase it when the encryption or the envelope changes.
- `version` (content, encrypted): increase it as soon as something is added to the content. An older application would lose it at its next save, so it refuses a higher version instead.

Rules for any change:

- Every version ever written must still be read by the application and by `Tools/recover-vault.mjs`.
- Add a sample file to `Tests/Vectors` for the new version. Never change nor remove the existing ones.
- Update this document in the same commit.

## 5. Sample files

`Tests/Vectors` holds one file per form of the content. `expected.json` gives their passphrase, their entries and their deletions (version 2 only), all fictitious. All the files have the same key:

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
