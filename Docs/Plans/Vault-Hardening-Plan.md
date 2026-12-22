# Vault hardening plan

Status: **Not started** — created 2026-12-22 from the project review against the initial MVP spec.
Branch: `feature/vault-hardening` (from `develop`).

Baseline at creation: build OK, 4 .NET tests and 2 Node tests passing. The MVP matches the spec
(Core/Web split, `PasswordEntry` model, accent/case-insensitive search excluding `Password`,
PBKDF2-SHA256 600k + AES-256-GCM, versioned `.enc`, IndexedDB, export/import).

Legend: `[ ]` todo · `[x]` done · `[~]` in progress · `[-]` dropped (give the reason).

---

## Phase 1 — Critical (data-loss risks)

### 1.1 Confirm the master passphrase on vault creation
- [ ] Add a "confirm passphrase" field on the lock screen when no vault exists (`_hasExistingVault == false`).
- [ ] Refuse creation if both values differ.
- [ ] Enforce a minimum length (e.g. 12 characters) in `Vault.Core` (`VaultService.UnlockAsync` when creating), not only in the UI.
- [ ] Optional: simple strength hint (length / character classes), no external library.
- [ ] Dico keys FR/EN for the new labels and messages.
- [ ] Tests: creation rejected under minimum length.

Files: `Vault.Core/VaultService.cs`, `Vault.Web/Pages/Index.razor(.cs)`, `Vault.Web/Dico.xml`.

### 1.2 Confirm import from the locked screen
- [ ] When a local vault already exists, `ImportWhileLockedAsync` must require an explicit confirmation (same pattern as `ArmImport` / `vaultConfirmReplacement`) before overwriting.
- [ ] When no local vault exists, no confirmation is needed.

Files: `Vault.Web/Pages/Index.razor(.cs)`.

### 1.3 Make the master-passphrase change on import explicit
- [ ] Decision: after import, the vault passphrase becomes the imported file's passphrase (current behaviour) — state it clearly in the confirmation message.
- [ ] Alternative to evaluate: offer to re-encrypt the imported entries with the current passphrase.
- [ ] Update `vaultConfirmReplacement` text accordingly.

Files: `Vault.Core/VaultService.cs` (if alternative chosen), `Vault.Web/Dico.xml`.

### 1.4 Prevent lost writes with several tabs open
- [ ] Before each save, reload the stored envelope and compare its `updatedAt` with the one known at unlock/last save; on mismatch, abort and ask the user to reload (no silent overwrite).
- [ ] Track the last known `updatedAt` in `VaultService` (exposed through `ICryptoService`/envelope parsing, Core must stay UI-agnostic).
- [ ] Optional: `BroadcastChannel` in `vaultStorage.js` to lock/refresh other tabs.
- [ ] Tests: concurrent modification detected with an in-memory storage.

Files: `Vault.Core/VaultService.cs`, `Vault.Core/VaultContracts.cs`, `Vault.Web/wwwroot/js/vaultStorage.js`.

### 1.5 Make the PWA installable and verify offline mode
- [ ] Generate icons 192×192 and 512×512 (+ a `maskable` variant) and declare them with `sizes` and `purpose` in `manifest.json`.
- [ ] `dotnet publish -c Release`, serve with `Tests/JavaScript/static-server.mjs`, check: installable, works offline after first load, update flow.
- [ ] Check the `lgn-pwa` skill for the recommended standalone setup (service worker, `LocalServerRoutesHandler`) and decide whether to replace the current workarounds (anonymous auth providers, fake `api/-/configuration`).

Files: `Vault.Web/wwwroot/manifest.json`, `Vault.Web/wwwroot/*.png`, possibly `Vault.Web/Main.cs`.

---

## Phase 2 — Security hardening

### 2.1 Keep a non-extractable key instead of the master passphrase
- [ ] JS: `unlock(envelope, password)` derives a non-extractable `CryptoKey` and keeps it in a module-level map behind an opaque handle; `encryptWithKey(handle, …)` / `forget(handle)`.
- [ ] Salt becomes fixed per vault (generated at creation / passphrase change); IV stays fresh on every save → no 600k PBKDF2 on every save.
- [ ] `ICryptoService` contract updated accordingly; `VaultService` no longer stores `_masterPassword`.
- [ ] Node tests: same salt across saves, fresh IV, decrypt round trip.

### 2.2 Auto-lock
- [ ] Lock after N minutes of inactivity (configurable in `appsettings.json`, default 5 min).
- [ ] Lock when the page is hidden for more than X seconds (`visibilitychange`), important on mobile.

### 2.3 Clipboard clearing
- [ ] After copying a password, clear the clipboard after 30 s (only if it still contains the copied value, when readable).

### 2.4 Master passphrase autocomplete
- [ ] Set `AutoComplete="false"` (or `new-password` / `current-password` as appropriate) on the master passphrase field; decide and document.

### 2.5 Content-Security-Policy
- [ ] Add a strict CSP (`default-src 'self'; script-src 'self' 'wasm-unsafe-eval'; …`) via `<meta>` and document headers for static hosts (Cloudflare `_headers`, Nginx).
- [ ] Verify that Lagoon works under the CSP.

### 2.6 "Zero log" verification
- [ ] Check what Lagoon's `ShowException` does (console output, remote log endpoint).
- [ ] If needed, replace with a translated, generic message for vault errors.
- [ ] Move the hard-coded French decrypt error from `vaultCrypto.js` to a Dico key.

---

## Phase 3 — Long-term durability (10+ years)

### 3.1 Versioned plaintext payload
- [ ] Wrap the encrypted payload: `{ "version": 1, "entries": [...] }` (accept the legacy bare array on read, write the new form).
- [ ] Tests for both forms.

### 3.2 Document the `.enc` format
- [ ] `Docs/FORMAT.md`: envelope fields, KDF/cipher parameters, exact AAD construction (`schemaVersion|kdf|iterations|salt|cipher|iv|updatedAt`), payload schema, versioning rules.
- [ ] Standalone recovery script (Node or Python, no dependency beyond the standard library) able to decrypt a `.enc` without the app, plus a test vector.

---

## Phase 4 — Code quality / DESIRADE standards

- [ ] Remove duplicate keys in `Vault.Web/Dico.xml` (`vaultImportAndUnlock`, `vaultPassphraseRequired`, `vaultImportPassphraseRequired`, `vaultRequired`, `vaultCreated`, `vaultUnlocked`, `vaultImportReadError`).
- [ ] Remove dead code: `Tests/Services/FooServiceTests.cs`, unused `Shared/PageLayout`, empty `resources/main-js/sample.js`, empty Readme placeholders.
- [ ] XML documentation on all public types/members (`Vault.Core`, Web services); fix duplicated `<summary>` in `Main.cs`; consider `GenerateDocumentationFile=true`.
- [ ] Align `LangVersion` across projects.
- [ ] Run `lgn-validate` on `Vault.Web` and replace native HTML where a Lagoon component exists.
- [ ] Extend tests: update/delete/import, rollback on save failure, iteration bounds, duplicate IDs; JS tamper tests on `ciphertext` and `iv`, iteration bounds.

---

## Order of work

1. Phase 1 (each item = one commit, `fix(...)` / `feat(...)`).
2. Phase 3.1 before any real data is stored (format change is cheapest now).
3. Phase 2.1 then 2.2 → 2.6.
4. Phase 3.2, then Phase 4.

## Decisions log

_(record decisions and deviations here as work progresses)_
