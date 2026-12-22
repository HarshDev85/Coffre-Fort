# Vault hardening plan

Status: **Phase 0 done** (except the manual offline check) — created 2026-12-22 from the project review against the initial MVP spec.
Branch: `feature/vault-hardening` (from `develop`).

Baseline at creation: build OK, 4 .NET tests and 2 Node tests passing. The MVP matches the spec
(Core/Web split, `PasswordEntry` model, accent/case-insensitive search excluding `Password`,
PBKDF2-SHA256 600k + AES-256-GCM, versioned `.enc`, IndexedDB, export/import).

Legend: `[ ]` todo · `[x]` done · `[~]` in progress · `[-]` dropped (give the reason).

---

## Phase 0 — Realign the Lagoon PWA standalone foundation (`lgn-pwa`)

Audit of 2026-12-22 against the `lgn-pwa` reference template (`~/.claude/skills/lgn-pwa/templates/project`).
Verified: Release publish is sound (root `index.html` with placeholders replaced, 161 Service Worker
assets, all SHA-256 hashes match). Observed with `dotnet run` + `curl`: Debug mode is broken.

Reference to read first: `lgn-pwa/references/architecture.md`. Load `lgn-toolkit` before editing.

### 0.1 Fix the development mode (Debug)
- [x] Replace the custom `PrepareVaultStaticPwaAssets` target with the template's `LagoonStandaloneDevRoot` (Debug only, copies `_vroot` to `obj/.../standalone-dev`, `Content` with `Link` **and** `ContentRoot`).
- [x] Rename properties to `StandaloneAppName` / `StandaloneBaseHref`; decide base href (`/` as in the template vs current `./`).
- [x] Check: `bin/Debug/net10.0/Vault.Web.staticwebassets.runtime.json` maps `index.html`, `styles.css`, `icons.svg` to `standalone-dev`; `dotnet run` serves `index.html` without `{BASE_HREF}` / `{APP_NAME}` and non-empty `styles.css`.

Symptom before the fix: `index.html` served raw with `{BASE_HREF}` / `{APP_NAME}`; `styles.css`, `icons.svg`, `main.min.js` return 200 with an empty body.

### 0.2 Add the post-publish step
- [x] Copy `Tools/PrepareStaticSite.cs` from the template and add the `LagoonStandaloneSite` target (`AfterTargets="Publish"`).
- [x] Check: publish output ends with the two `PrepareStaticSite` lines; `_vroot` duplicates no longer cached by the Service Worker.

### 0.3 Answer Lagoon server routes in the browser
- [x] Add `Standalone/LocalServerRoutesHandler.cs` (answers `api/-/configuration` and `ping/204`), wired in `Main.OnConfigureHttpClient`.
- [x] Remove `wwwroot/api/-/configuration` and the `OnLoadRemoteConfigurationAsync` override.

Symptom before the fix: `ping/204` is unanswered → 404 or `index.html` (200) on a static host → Lagoon reports a lost session when coming back to the tab without an active Service Worker.

### 0.4 Replace the anonymous authentication by the local user
- [x] Add `Standalone/LocalAuthenticationStateProvider.cs` (fixed local user, also `IAccessTokenProvider`), registered **before** `base.RegisterOpenIdConnectProvider(...)`.
- [x] Remove `AnonymousAuthenticationStateProvider`, `AnonymousAccessTokenProvider` and `[AllowAnonymous]` on `Index`.
- [x] Note: this user is not a security mechanism; the master passphrase protects the vault.

### 0.5 Align configuration files
- [x] `wwwroot/appsettings.json`: add the `App` section (`Name` only — see decisions log), keep `VaultEncryption`.
- [x] `Properties/launchSettings.json`: single `Kestrel.Client` profile (5100/5101, `launchBrowser: false`); update `.vscode/launch.json` accordingly.
- [x] `global.json`: SDK `10.0.400`.
- [x] `Main.cs`: add `OnConfigureBehavior`; fix duplicated `<summary>`.
- [x] `Shared/MenuConfiguration.razor.cs` (code-behind, as in the template).

### 0.6 Validate
- [x] `dotnet build Vault.Web` without error; `dotnet run` checked in the browser.
- [x] Clean `dotnet publish -c Release`: both `PrepareStaticSite` lines printed, 155 assets cached, all hashes match, no `_vroot`/`api` entries; published site served statically starts without error.
- [ ] Offline check-list of `lgn-pwa/references/exploitation.md` in Chrome/Edge (Service Worker active, cache, deep reload offline). **Not done**: the Claude built-in browser does not register Service Workers — to be run manually.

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
- Note: the master passphrase now uses `LgPasswordBox`, which has no `AutoComplete` parameter (the previous `AutoComplete="true"` is gone); check what the browser offers to save.
- [ ] Set `AutoComplete="false"` (or `new-password` / `current-password` as appropriate) on the master passphrase field; decide and document.

### 2.5 Content-Security-Policy
- [ ] Add a strict CSP (`default-src 'self'; script-src 'self' 'wasm-unsafe-eval'; …`) via `<meta>` and document headers for static hosts (Cloudflare `_headers`, Nginx).
- [ ] Verify that Lagoon works under the CSP.

### 2.6 "Zero log" verification
- [x] Check what Lagoon's `ShowException` does: it calls `TraceException` → Lagoon `Logger` (error level, with the exception) before showing the message.
- [x] Replaced by translated messages in `Index` (`ShowVaultError` → `ShowError`); exceptions are neither shown nor traced.
- [x] Hard-coded French decrypt error of `vaultCrypto.js` replaced by the `VAULT_DECRYPTION_FAILED` code + Dico key.
- [ ] Check what the Lagoon client `Logger` does with other traced errors (console, `api/-/log`), and the `HttpClient` info logs seen in the console in Debug.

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

- [x] Fix `"#vaultEntryCount".Translate(...)` in `Index.razor` (key passed with `#` → displays `##vaultEntryCount(fr)`; must be `"vaultEntryCount".Translate(...)`).
- [x] `Index.razor` rebuilt with Lagoon components (2026-12-22): `LgFrame`, `LgToolbar`, `LgSplitContainer` (list / detail), `LgListView` title with `{0}`, `LgEmptyMessage`, `LgPasswordBox` for input, read-only `LgTextBox` fields, `LgHyperlink`; removed `<PageTitle>` (title set by `SetTitleAsync`) and the native `main/header/section/aside/h1/p/label/a` markup. A read-only `LgPasswordBox` renders its value in clear text → hidden password shown as a fixed mask until "Show".
- [x] Remove duplicate keys in `Vault.Web/Dico.xml` (`vaultImportAndUnlock`, `vaultPassphraseRequired`, `vaultImportPassphraseRequired`, `vaultRequired`, `vaultCreated`, `vaultUnlocked`, `vaultImportReadError`); dead key `vaultPageNotFound` removed; keys grouped by screen with comments. Done 2026-12-22.
- [x] User-facing error texts translated (2026-12-22): `Vault.Core` throws `VaultException` with a `VaultErrorCode`; the JS modules throw stable codes (`VAULT_*`) mapped by `VaultErrors.FromJs`; `Index` shows `#vaultError*` keys through `ShowError` instead of `ShowException`. Tests added (.NET + Node).
- [ ] Remove dead code: `Tests/Services/FooServiceTests.cs`, unused `Shared/PageLayout`, empty `resources/main-js/sample.js`, empty Readme placeholders.
- [ ] XML documentation on all public types/members (`Vault.Core`, Web services); fix duplicated `<summary>` in `Main.cs`; consider `GenerateDocumentationFile=true`.
- [ ] Align `LangVersion` across projects.
- [ ] Run `lgn-validate` on `Vault.Web` and replace native HTML where a Lagoon component exists.
- [ ] Extend tests: update/delete/import, rollback on save failure, iteration bounds, duplicate IDs; JS tamper tests on `ciphertext` and `iv`, iteration bounds.

---

## Order of work

0. Phase 0 first: it restores the development loop needed for everything else (one commit per item, `build(...)` / `refactor(...)`).
1. Phase 1 (each item = one commit, `fix(...)` / `feat(...)`).
2. Phase 3.1 before any real data is stored (format change is cheapest now).
3. Phase 2.1 then 2.2 → 2.6.
4. Phase 3.2, then Phase 4.

## Decisions log

- 2026-12-22 — Phase 0: base href set to `/` as in the `lgn-pwa` template (was `./`). For a sub-path host (e.g. GitHub Pages `/repo/`), publish with `-p:StandaloneBaseHref=/repo/`.
- 2026-12-22 — Phase 0: `App.EnvironmentName` / `EnvironmentColor` not set: a personal production app should not show a permanent "DEV" badge.
- 2026-12-22 — Phase 0: `Vault.Web` / `Vault.Core` names kept (template uses `Client`): `Vault.Core` is the UI-agnostic library required by the spec; the solution stays a `.sln`.
- 2026-12-22 — Phase 0: explicit reference to `Microsoft.AspNetCore.Components.WebAssembly.Authentication` 10.0.16 (aligned with the other ASP.NET packages; the template uses 10.0.15).
- 2026-12-22 — Phase 0: `LocalServerRoutesHandler.CreateResponse` takes `HttpContent?` (project has `Nullable` enabled, the template does not).
