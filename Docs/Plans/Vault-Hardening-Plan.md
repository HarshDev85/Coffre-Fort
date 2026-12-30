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
- [x] Add a "confirm passphrase" field on the lock screen when no vault exists (`_hasExistingVault == false`).
- [x] Refuse creation if both values differ (`#vaultPassphraseMismatch`).
- [x] Enforce a minimum length in `Vault.Core` (`VaultPassphrasePolicy.MinimumLength`, currently 6; counted in text elements; `VaultService.UnlockAsync` throws `VaultErrorCode.PassphraseTooShort` when creating), also checked by the UI before submitting. Unlocking an existing vault or importing a file is not affected.
- [x] Strength hint (`VaultPassphrasePolicy.Evaluate`: too short / fair / good / strong, from length and kinds of characters, no library; length thresholds `GoodLength` / `MixedStrongLength` / `StrongLength` derived from `MinimumLength` (+2 / +4 / +8), kinds thresholds `GoodKinds` = 2 / `StrongKinds` = 3): thin `LgProgress` gauge with a coloured text below the first field.
- [x] Dico keys FR/EN: `vaultConfirmMasterPassword`, `vaultPassphraseMismatch`, `vaultErrorPassphraseTooShort`, `vaultStrength*`; the minimum is a `{0}` parameter filled from `MinimumLength` (`Translate(args)`, `VaultErrors.GetMessage`), never written in the Dico; `vaultCreateDescription` states it and that a forgotten passphrase cannot be recovered.
- [x] Tests (written against `MinimumLength`, not a fixed value): creation rejected under the minimum length, new vault stored at creation, strength levels and length of an emoji (`VaultPassphrasePolicyTests`).
- [x] Also (2026-12-22): a new vault is stored as soon as it is created (empty), so the confirmed passphrase is kept and the next visit shows the unlock form; the lock screen waits for the storage check before rendering (no flash of the creation form). Checked in the browser on a throwaway vault (127.0.0.1): too short refused, mismatch refused, creation, reload → unlock form, unlock.

Files: `Core/VaultService.cs`, `Client/Pages/Index.razor(.cs)`, `Client/Dico.xml`.

### 1.2 Confirm import from the locked screen
- [x] When a local vault already exists, `ImportWhileLockedAsync` requires an explicit confirmation (same pattern as the unlocked import: "Remplacer le coffre par cet import" → `vaultConfirmReplacement` + Annuler / "Confirmer le remplacement"); the method itself refuses to run without it.
- [x] When no local vault exists, no confirmation is needed ("Déverrouiller et importer" as before).
- [x] Checked in the browser on a throwaway vault (127.0.0.1, 2026-12-22): stored vault → only the replace button; cancel keeps the stored vault; confirm replaces it and opens the imported entries; no stored vault → direct import button.

Files: `Client/Pages/Index.razor(.cs)`.

### 1.3 Make the master-passphrase change on import explicit
- [x] Decision: after import, the vault passphrase becomes the imported file's passphrase (current behaviour) — stated under the passphrase field (`vaultImportPassphraseHint`) and in the confirmation message.
- [x] Alternative evaluated and not kept: re-encrypting the imported entries with the current passphrase is only possible while unlocked (the lock screen does not know the current passphrase); the explicit message is enough.
- [x] `vaultConfirmReplacement` now gives the number of entries of the file and says the passphrase changes.
- [x] The import frame has its own fields on both screens (file, then "Phrase secrète du fichier à importer"): the lock screen no longer reuses the unlock field. Shared component `Client/Components/VaultImportPanel` (user request, 2026-12-22).
- [x] The file is opened with the typed passphrase before the confirmation is shown (`VaultService.VerifyImportAsync`, no side effect, unit-tested): a wrong passphrase is reported at once; the passphrase field is frozen while confirming.
- [x] Checked in the browser on a throwaway vault (127.0.0.1, 2026-12-22): no stored vault → direct import, wrong passphrase refused with nothing stored; stored vault locked and unlocked → wrong passphrase refused without confirmation, right passphrase → "2 fiche(s)" confirmation, cancel keeps the vault, confirm replaces it.
- [x] Fixes (2026-12-29): the name of the selected file is readable (light row instead of dark text on navy, full width); the file input is emptied after an import or a cancel; removing the file no longer shows a read error. Checked in headless Chrome.

Files: `Core/VaultService.cs`, `Tests/Core/VaultServiceTests.cs`, `Client/Components/VaultImportPanel.razor(.cs)`, `Client/Pages/Index.razor(.cs)`, `Client/_Imports.razor`, `Client/Dico.xml`.

### 1.4 Prevent lost writes with several tabs open
- [x] Each save is a compare-and-swap: `IVaultStorage.ReplaceAsync(expected, new)` writes only if the stored vault is still the one this tab last read or wrote. In `vaultStorage.js` (`replace`) the read and the write share one IndexedDB read-write transaction, so two tabs cannot interleave.
- [x] Deviation: `VaultService` keeps the whole stored envelope (`_storedFile`), not its `updatedAt`: exact comparison, no envelope parsing in Core.
- [x] On conflict (`VaultErrorCode.ModifiedElsewhere`) nothing is written; the tab reloads the stored vault with its passphrase (or locks itself when it can no longer open it: vault cleared, or replaced by an import with another passphrase). The entry form keeps the typed change: saving again applies it on top of the other tab's change.
- [x] Messages: `vaultErrorModifiedElsewhere` (reloaded) and `vaultErrorModifiedElsewhereLocked` (locked).
- [x] Tests: two `VaultService` instances on one in-memory storage (change refused then applied again, both entries kept); vault replaced with another passphrase → locked, storage untouched.
- [x] Checked in the browser with two tabs on a throwaway vault (127.0.0.1, 2026-12-22): second tab's save refused with the message, list reloaded, form kept, second save stored, both entries present after reopening.
- [ ] Optional, not done: `BroadcastChannel` in `vaultStorage.js` to refresh the other tabs as soon as one saves (today a tab sees the change at its next save).

Files: `Core/VaultService.cs`, `Core/VaultContracts.cs`, `Core/VaultException.cs`, `Client/wwwroot/js/vaultStorage.js`, `Client/Services/IndexedDbVaultStorage.cs`, `Client/Services/VaultErrors.cs`, `Client/Pages/Index.razor.cs`, `Client/Dico.xml`, `Tests/Core/VaultServiceTests.cs`.

### 1.5 Make the PWA installable and verify offline mode
- [x] Icons 192×192 and 512×512 declared with `sizes` and `purpose: "any maskable"` in `manifest.json` (done with the branding).
- [x] `dotnet publish Client -c Release -o publish`: 159 files cached offline (out of 160), about 30 MB. Served with `Tests/JavaScript/static-server.mjs`.
- [x] Checked in an isolated headless Chrome (temporary profile) with the new `Tests/JavaScript/pwa-check.mjs` (2026-12-22): service worker activated and controlling the page, 159 cache entries, no manifest error, **no installability error**; offline: the app starts, Web Crypto available, a vault can be created and the unlock form comes back after a reload, no console error.
- [x] Update flow: with a new version published while the page is open, the new service worker is downloaded and waits; Lagoon shows "Une nouvelle version de l'application est disponible. Recharger"; the click activates it, reloads the page, removes the old cache and keeps the stored vault. To deliver a version: increment `<Version>` and replace all the hosted files.
- [x] Standalone setup: already aligned with the `lgn-pwa` template (`Client/Standalone`, `Tools/PrepareStaticSite.cs`, targets of the `.csproj`); the old workarounds are gone.
- [x] Readme: publish command, `StandaloneBaseHref` (was the obsolete `VaultStaticBaseHref`), test commands, new version delivery.
- [x] Installation checked by the user in their own browser on the published site (http://127.0.0.1:4173/, 2026-12-22): the app installs.

Files: `Tests/JavaScript/pwa-check.mjs`, `Readme.md`.

---

## Phase 2 — Security hardening

### 2.1 Keep a non-extractable key instead of the master passphrase
Done 2026-12-29.
- [x] JS: `createKey` (new vault) and `open` (existing file) derive a non-extractable `CryptoKey`, kept in a module-level map behind a random handle; `encrypt(handle, …)`, `decrypt(handle, …)`, `forget(handle)`.
- [x] Salt fixed per vault (generated at creation); fresh IV on every save → no PBKDF2 on save (157 ms → less than 1 ms, measured in Node). File format unchanged: files of the previous version open, and the previous version opens the new ones.
- [x] When `VaultEncryption:Iterations` is raised, the vault is upgraded by its first save after unlocking (same salt); a file with more iterations keeps its own number.
- [x] `ICryptoService` contract updated accordingly; `VaultService` only keeps the key handle, released on lock, on import and when an opening fails. `ForgetKey` is synchronous: the key is gone when the vault is shown as locked.
- [x] A vault replaced in another tab by one with another salt locks this tab, even with the same passphrase (the passphrase is no longer there to derive the new key).
- [x] A failed delete or a reload that ends after a lock no longer brings entries back in memory (needed by 2.2).
- [x] Tests: 10 Node tests (same salt, fresh IV, round trip, released key, non-extractable key, upgrade), 34 .NET tests (passphrase used once, keys released). Checked in headless Chrome: two-tab conflict, vault replaced in another tab, unlock offline on the published site (`pwa-check.mjs`).
- Limits: decrypted entries stay in memory while unlocked, a script running in the page could still use the key, and .NET cannot erase the typed passphrase string at once.

Files: `Client/wwwroot/js/vaultCrypto.js`, `Client/Services/WebCryptoService.cs`, `Client/Services/VaultErrors.cs`, `Core/VaultContracts.cs`, `Core/VaultService.cs`, `Tests/Core/VaultServiceTests.cs`, `Tests/JavaScript/vaultCrypto.test.mjs`, `Tests/JavaScript/pwa-check.mjs`, `Readme.md`.

### 2.2 Auto-lock
Done 2026-12-29.
- [x] Lock after N minutes of inactivity (configurable in `appsettings.json`, default 5 min). + a button "hold/unhold", near the lock button (in the menu toolbar) enable or disable the timer.
- [x] Lock when the page is hidden for more than X seconds (`visibilitychange`), important on mobile. Default 60 s.
- [x] Settings: `VaultAutoLock:InactivityMinutes` and `VaultAutoLock:HiddenSeconds`; `0` disables a rule, a missing or invalid value gives the default.
- [x] Decision: the hold suspends both rules, and ends when the vault is locked (it is never remembered).
- [x] `Core/VaultAutoLock` compares the delays with the clock (browsers slow down or suspend timers): after a sleep, the first event locks the expired vault before anything else.
- [x] The lock screen says that the vault was locked automatically. A save already started ends normally when the vault is locked meanwhile.
- [x] Tests: 8 .NET tests on the rules and 1 on the save in progress (43 in total); scenario with a fake clock in headless Chrome, on the development and the published sites. Not checked on a real phone.
- Limit: an entry being edited and not saved is lost when the vault is locked.

Files: `Core/VaultAutoLock.cs`, `Core/VaultService.cs`, `Client/Services/VaultActivityMonitor.cs`, `Client/Services/Registry.cs`, `Client/wwwroot/js/vaultActivity.js`, `Client/wwwroot/appsettings.json`, `Client/Shared/MenuConfiguration.razor(.cs)`, `Client/Pages/Index.razor(.cs)`, `Client/Dico.xml`, `Tests/Core/VaultAutoLockTests.cs`, `Tests/Core/TestDoubles.cs`, `Readme.md`.

### 2.3 Clipboard clearing
Done 2026-12-29.
- [x] After copying a password, clear the clipboard after 30 s (only if it still contains the copied value, when readable).
- [x] Setting: `VaultClipboard:ClearSeconds`; `0` never clears, a missing or invalid value gives the default.
- [x] The copied value is not kept: the module compares a salted digest. Copying the user name cancels the clearing.
- [x] Decision: when the clipboard cannot be read, it is cleared anyway, even if something else was copied. Chrome and Edge ask for the permission to read at the first copy.
- [x] When the browser refuses the access at the end of the delay (page not focused, or no permission and no recent click), it is tried again when the user comes back, clicks or types. Measured in Chrome: without the permission, the timer alone is refused and the next click clears.
- [x] Tests: 10 Node tests; scenario in headless Chrome with a simulated clipboard, on the development and the published sites. Not checked in Firefox, Safari or on a phone.
- Limits: nothing is cleared once the page is closed or reloaded; the clipboard history of the system (Windows + V) is out of reach of a web page.

Files: `Client/wwwroot/js/vaultClipboard.js`, `Client/Services/VaultClipboard.cs`, `Client/Services/Registry.cs`, `Client/wwwroot/appsettings.json`, `Client/Pages/Index.razor(.cs)`, `Client/Dico.xml`, `Tests/JavaScript/vaultClipboard.test.mjs`, `Readme.md`.

### 2.4 Master passphrase autocomplete
- Note: the master passphrase now uses `LgPasswordBox`, which has no `AutoComplete` parameter (the previous `AutoComplete="true"` is gone); check what the browser offers to save.

Done 2026-12-29.
- [x] Set `AutoComplete="false"` (or `new-password` / `current-password` as appropriate) on the master passphrase field; decide and document.
- [x] Measured with `chrome://password-manager-internals`: `LgPasswordBox` already writes `autocomplete="off"`, but Chrome still recognizes the passphrase and the password of the entries, as with `new-password` and `one-time-code`. The question itself was not seen: a policy of the test computer (`PasswordManagerEnabled`) disables the saving for every site.
- [x] Decision: keep the real password fields and advise the user, on the creation and unlock screens, to refuse the saving ("never" also covers the entries, it applies to the site).
- Rejected: a text field masked by CSS (`-webkit-text-security`). Chrome no longer sees a password, but phone keyboards may learn the passphrase and screen readers may read it aloud.

Files: `Client/Pages/Index.razor`, `Client/Dico.xml`, `Readme.md`.

### 2.5 Content-Security-Policy

Done 2026-12-29.
- [x] Add a strict CSP (`default-src 'self'; script-src 'self' 'wasm-unsafe-eval'; …`) via `<meta>` and document headers for static hosts (Cloudflare `_headers`, Nginx).
- [x] Verify that Lagoon works under the CSP.
- [x] Decision: stricter than the default policy of the Lagoon server: `default-src 'none'`, no `blob:`, no frame, no form target, inline styles only as `style` attributes (`style-src-attr`), needed by Blazor and Lagoon.
- [x] Same policy in development, extended to `localhost` for the debugging tools (`LagoonStandaloneDevRoot` target).
- [x] Checked in headless Chrome, on the development and the published sites: create, add, copy, reveal, search, export, about, import file, unlock, offline. Only violation: `new Function` in `AuthenticationService.js` (Lagoon), which falls back to `window`. Requests, images and beacons to another site and inline scripts are blocked.
- Limits: a CSP does not prevent a script from navigating to another site; `'self'` covers the whole origin, so do not host the vault with untrusted applications. A Lagoon component that adds a `<style>` or a frame (HTML editor, clock picker, document viewer) would need a wider policy. Headers not tested on a real Nginx or Cloudflare host, nor the debugging tools of Visual Studio.

Files: `Client/wwwroot/index.html`, `Client/Vault.Client.csproj`, `Readme.md`.

### 2.6 "Zero log" verification
- [x] Check what Lagoon's `ShowException` does: it calls `TraceException` → Lagoon `Logger` (error level, with the exception) before showing the message.
- [x] Replaced by translated messages in `Index` (`ShowVaultError` → `ShowError`); exceptions are neither shown nor traced.
- [x] Hard-coded French decrypt error of `vaultCrypto.js` replaced by the `VAULT_DECRYPTION_FAILED` code + Dico key.
- [x] Check what the Lagoon client `Logger` does with other traced errors (console, `api/-/log`), and the `HttpClient` info logs seen in the console in Debug.

Done 2026-12-29.
- [x] Found: every unexpected error (message and stack) was posted to `api/-/log/log-add`, then kept unencrypted in the local storage (`Vault/ErrorsContainer`, up to 200) because there is no server. It was sent again every 30 minutes, with a redirection to the log page after more than 10 failures. No error holding vault data is known, but nothing prevented it.
- [x] `Main.GetDefaultLoggerProvider` returns no provider: nothing is sent nor stored. The errors stored by the previous versions are removed at startup.
- [x] `HttpClient` traces limited to warnings (also written in Release before); only the two lines of the local configuration request at startup remain.
- [x] Decision: unexpected errors are still written to the browser console, needed for diagnosis; it is neither sent nor stored by the application.
- Side effect: the Lagoon log page (`-/log`) has nothing to read any more and shows an error; it already needed the server.
- [x] Checked in headless Chrome with a provoked error, before and after, on the development and the published sites.

Files: `Client/Main.cs`, `Readme.md`.

---

## Phase 3 — Long-term durability (10+ years)

### 3.1 Versioned plaintext payload

Done 2026-12-29.
- [x] Wrap the encrypted payload: `{ "version": 1, "entries": [...] }` (accept the legacy bare array on read, write the new form).
- [x] Tests for both forms.
- [x] A legacy vault or backup is converted at its first save (an export saves first); the envelope is unchanged.
- [x] A content of a higher version is refused with its own error (`NewerContent`, "update the application") and left untouched.
- Rule: increase `VaultPayload.CurrentVersion` as soon as something is added to the content, otherwise an older application would silently lose it at its next save.
- Limit: an application older than this change reports the new form as invalid content; it does not modify it.
- [x] Checked in headless Chrome with a real encrypted legacy vault, on the development and the published sites.

Files: `Core/VaultPayload.cs`, `Core/VaultService.cs`, `Core/VaultException.cs`, `Client/Services/VaultErrors.cs`, `Client/Dico.xml`, `Tests/Core/VaultPayloadTests.cs`, `Tests/Core/TestDoubles.cs`, `Readme.md`.

### 3.2 Document the `.enc` format

Done 2026-12-29.
- [x] `Docs/FORMAT.md`: envelope fields, KDF/cipher parameters, exact AAD construction (`schemaVersion|kdf|iterations|salt|cipher|iv|updatedAt`), payload schema, versioning rules.
- [x] Standalone recovery script (Node or Python, no dependency beyond the standard library) able to decrypt a `.enc` without the app, plus a test vector.
- [x] Decision: Node, because the Python standard library has no AES. The script shares no code with the application.
- [x] The passphrase is asked without being shown, never given as an argument. The entries are only written to a file (unencrypted, never replacing one) with `--output`.
- [x] Two sample files (current content and first form), opened by the application module and by the script in the tests. They must never be changed.
- [x] Tests: 7 Node tests; a real export of the application recovered, and the hidden typing checked in a Windows console. Not checked on macOS or Linux, nor with an older Node than 26.

Files: `Docs/FORMAT.md`, `Tools/recover-vault.mjs`, `Tests/Vectors/`, `Tests/JavaScript/recoverVault.test.mjs`, `Readme.md`.

---

## Phase 4 — Code quality / DESIRADE standards

- [x] Fix `"#vaultEntryCount".Translate(...)` in `Index.razor` (key passed with `#` → displays `##vaultEntryCount(fr)`; must be `"vaultEntryCount".Translate(...)`).
- [x] `Index.razor` rebuilt with Lagoon components (2026-12-22): `LgFrame`, `LgToolbar`, `LgSplitContainer` (list / detail), `LgListView` title with `{0}`, `LgEmptyMessage`, `LgPasswordBox` for input, read-only `LgTextBox` fields, `LgHyperlink`; removed `<PageTitle>` (title set by `SetTitleAsync`) and the native `main/header/section/aside/h1/p/label/a` markup. A read-only `LgPasswordBox` renders its value in clear text → hidden password shown as a fixed mask until "Show".
- [x] Index page layout pass (2026-12-22): page toolbar aligned right (primary "New entry"), lock screen centered (640px), list panel 340px with ellipsis on cards and a smaller empty-list icon (its 300px icon overflowed the panel), detail actions under each field (copy username, show/copy password, open website), form actions aligned right (Cancel then Save). Page styles live in `resources/styles/main.scss` under `vault-*` classes.
- [x] Enter in the master passphrase field unlocks (2026-12-22): lock fields wrapped in an `LgEditForm` (`UnlockForm` model, submit button), repeated submits ignored while busy; search box `AriaLabel` translated (it read "#vaultSearch").
- [x] Mobile layout (2026-12-22): below 768px the list and the detail are shown one at a time, full width (`vault-show-detail` class driven by `_detailRequested`), with a "Back to the list" button; the backup frame stays under the list. No entry is preselected on unlock/import (tapping an already active list card raises no event, so it could not be opened on mobile). Checked at 375px, 768px and desktop width. Mobile edges aligned on the page padding (Lagoon's negative split margins and main frame offset neutralized; backup header export shows its icon only, text kept for screen readers). On mobile too, the list (or the detail) fills the screen height and the backup frame sits at the bottom; no page scroll. Not checked on a real phone (touch keyboard, safe areas).
- [x] Lock state fixed (2026-12-22): the Lagoon tab "Reload" recreated the page, which showed the lock screen while `VaultService` (scoped = app lifetime in WASM) still held the decrypted entries and master passphrase. `VaultService` is now the single source of truth (`IsUnlocked` + `StateChanged` event); page and header follow it. "Lock" moved to the header toolbar (`MenuConfiguration`, shown only while unlocked). Tab navigation disabled (`IsTabbed="false"`): one page only. Browser F5 restarts the app, so memory is cleared.
- [x] Page toolbar removed (2026-12-22): "New entry" sits on the search line above the list (`vault-list-actions`), the split container takes the full height under the header.
- [x] Backup frame moved below the list / detail split, full width (2026-12-22): "Export" in the frame toolbar, drop zone full width, aligned with the list and the detail (no extra side margin); on small screens it stays under the list and is hidden in the detail view (`vault-unlocked` / `vault-show-detail` wrapper classes).
- [x] No page scroll on wide screens (2026-12-22): `vault-unlocked` is a full-height flex column; the split takes the remaining height, the backup frame keeps its natural height (max 50%, scrolls inside itself).
- [x] Entry detail (2026-12-22): fields are `Disabled` (not `ReadOnly`) to keep their frame; copy / show / open actions are icon buttons grouped with their field in a single frame (`vault-field`), with translated tooltip and aria label. Field part is grey (disabled), buttons keep their white background (active). The entry frame (detail or edit form) fills the remaining height of the panel. Detail toolbar: Delete then Edit, grouped in an `LgToolbarGroup`. All frames with a header (list views excepted) get a .5rem gap above their content (Lagoon sets that padding to 0), and every frame header has a .5rem vertical padding so toolbar buttons no longer touch the top edge. The "no selection" message is vertically centered in the main panel. Field order (detail and edit form): Name, Web address / Username, Password / Description / Created, Updated (detail only); the detail now shows the Name field. Lagoon's -15px left shift of the main-panel frame is removed on all screens, so the fields have the same gap on both sides of the frame. List cards show the username line only when there is one (`vaultNoUsername` key removed). In the detail and the create / edit form, the description fills the remaining height of the frame (200px minimum; the panel scrolls below that). The unlock form groups the passphrase field and the Unlock button (text kept) in one frame: `vault-field` is now a global class (grey only for a disabled field, focus ring on the group). The search box and the New entry button use the same group. After unlocking, the search box has the focus; Enter in it opens a new entry with the Name prefilled from the search text (the list still filters while typing). The form then focuses the password; opened from the New entry button (or Edit), it focuses the name. After a successful save or a cancel, the focus goes back to the search box (`JS.FocusAsync` in `OnAfterRenderAsync`).
- [x] Branding (2026-12-22): vault icon (`wwwroot/icons/icon.svg` source, 192/512 PNG declared in `manifest.json` as any maskable, `icon.png` 180px, `favicon.ico` as a 16x16 pixel-art vault made with `lgn-favicon`) and "HarshDev" header logo (`images/header-logo.png`, 250x74 transparent), and a dark-text variant (`images/about-logo.png`, shown 36px high) listed before Desirade in the About window (`DevelopedByLogoUri`) to make the app installable. Not yet checked: install prompt in Chrome / Edge (Debug serves a stub service worker; offline needs the Release publish).
- [x] Styles split (2026-12-22): `main.scss` only sets `$custom-rgaa` and imports `layout.scss` (navy palette over Lagoon.UI.Custom, logos, header gradient) then `vault.scss` (frame fixes and vault page styles; field focus colour now follows `$primary`). Icon, favicon and HarshDev logos recoloured to the navy palette. Loading screen: navy gradient (`$auth-step-container-bg`) and the application name kept on one line on phones; manifest `theme_color` / `background_color` set to navy.
- [x] Lock menu item is icon only (2026-12-22): `HideRootLevelText="false"` removed, the text stays as tooltip. Checked: reloading the page locks the vault (key and decrypted entries only live in memory).
- Note (solved by 1.1): a new vault was only stored once its first entry was saved; it is now stored at creation.
- [x] Remove duplicate keys in `Client/Dico.xml` (`vaultImportAndUnlock`, `vaultPassphraseRequired`, `vaultImportPassphraseRequired`, `vaultRequired`, `vaultCreated`, `vaultUnlocked`, `vaultImportReadError`); dead key `vaultPageNotFound` removed; keys grouped by screen with comments. Done 2026-12-22.
- [x] User-facing error texts translated (2026-12-22): `Vault.Core` throws `VaultException` with a `VaultErrorCode`; the JS modules throw stable codes (`VAULT_*`) mapped by `VaultErrors.FromJs`; `Index` shows `#vaultError*` keys through `ShowError` instead of `ShowException`. Tests added (.NET + Node).
- [x] Remove dead code (2026-12-29): `Tests/Services/FooServiceTests.cs`, unused `Shared/PageLayout`, `resources/main-js/sample.js`. The Lagoon `Readme.md` notes in the folders of `Client` are kept (user decision): they document the expected content of these folders.
- [x] XML documentation on all public types/members of `Vault.Core` and `Vault.Client`, JSDoc on the exported functions of the two JS modules (2026-12-29). `GenerateDocumentationFile=true` in both projects: a public member without documentation now raises CS1591. The XML files are not published.
- [x] Align `LangVersion` across projects (2026-12-29): 12.0 pins removed, the three projects use the default of `net10.0` (C# 14).
- [x] Code aligned with `.editorconfig` (2026-12-29): private fields in `_camelCase` (`static readonly` included), block bodies for methods (`=>` only for properties), UTF-8 with BOM and final newline, sorted `using`. Left as is: `var`, and test names written as sentences (the `Async` suffix rule is disabled for `Tests/` in `.editorconfig`, user decision).
- [x] Check `Vault.Client` against the `lgn-validate` rules (2026-12-29): no violation (icons, native HTML, component parameters, inheritance, translations, navigation). Checked with a script covering the rules that apply to a client without server, not with the sub-agents of the skill.
- [x] Extend tests (2026-12-29): update, delete, import (success and wrong passphrase), rollback of add / update / delete when the storage fails, iteration bounds, duplicate ID; JS: altered `ciphertext`, `iv` and `salt`, iteration bounds. 30 .NET tests, 5 Node tests.

---

## Phase 5 — Multi-device synchronisation through the NAS (WebDAV)

The app stays a static site; the NAS also exposes a WebDAV folder holding one encrypted `.enc` file per device. Each device keeps its local IndexedDB copy (offline use), writes only its own file, reads the others and merges the entries locally. The NAS only ever stores encrypted envelopes. Decided 2026-12-22 (user request); export / import stays available.

Revised 2026-12-29 (user decisions): the "NAS" is the home router, a GL.iNet GL-AXT1800 (firmware 4.8.5) with an SD card. Synchronisation at home only; away from home the app works offline and synchronises on return. Nothing is opened to the Internet.

Measured on its built-in WebDAV server: `If-Match` and `If-None-Match` are ignored (200 instead of 412) and the `ETag` stayed the same after a content change. A single shared file with conditional writes would lose data, hence one file per device. A database on the router was considered and rejected (needs a program in front of it, solves neither HTTPS nor merging).

### 5.1 NAS setup and documentation
- [x] Enable WebDAV on a test folder of the router, HTTPS, WAN access off, dedicated account (done by the user 2026-12-29).
- [x] Check that the folder can be listed (`PROPFIND`), with one file per device (2026-12-29: list, read, replace by a shorter file and delete all work, 5 of 5).
- [x] Trusted HTTPS (2026-12-29): DuckDNS name resolving to the router's local address, Let's Encrypt wildcard certificate through DNS-01 with `acme.sh` 3.1.8 in its own folder (`/etc/coffre`), renewal checked every night. One sub-name per application, so that browsers keep their storage separate; the vault has its own and it must not change (the local vaults are tied to the origin). Checked on the PC.
- [x] Check the same page on the Android phone (2026-12-29).
- [x] Check that a renewal really replaces the certificate in use (forced 2026-12-29: new certificate served, site and router page still answer).
- [x] The nightly task ran on 2026-12-30 at 3:17 and skipped the certificate, too recent; next renewal planned from 2027-02-26. Its log also holds a `sed: write error`, without visible effect: the task went on to its end.
- [ ] Check the first real renewal (log and expiry date of the certificate), from 2027-02-27; the current certificate expires on 2027-03-29.
- [x] Serve the application from the router (2026-12-29): files on the SD card (user decision; survives a firmware update), at the root of the vault's own sub-name, only for the home network, security headers and `gzip_static`. Checked in an isolated Chrome: all files identical, install, offline start, vault created and unlocked offline.
- [x] Only the user's own account may write in the folder of the application: anyone able to change it could capture the passphrase. The WebDAV account must not reach it. Anonymous access off, one account with write access, WebDAV account limited to its own data folder (settings checked by the user 2026-12-29). Tested with the WebDAV account: it can read the folder of the application (not secret) but cannot add, replace or delete a file there (405).
- [x] Keep the router scripts in the repository (`Tools/Router`, 2026-12-29), with the personal settings in an ignored file and a Readme section. They were regrouped (certificate, site, check): all cases tried with stand-in programs, and the web server configuration they produce is identical to the installed one. Not run on the router in this regrouped form.
- [x] One command to install everything again, for instance on a reset router (2026-12-30, user request): `Tools/Router/deploy.ps1` publishes in `publish`, then runs `certificate.sh`, `application.sh` (new, replaces the application on the SD card) and `site.sh`. It publishes the last commit that changed `<Version>`, never the files being edited, so that an unfinished phase is not delivered. All cases tried with a stand-in router.
- [x] Run `deploy.ps1` on the real router (2026-12-30, version 1.3.1).
- Decided 2026-12-30: the solution stays on the router as it is. A Docker kit for other environments and a WebDAV address typed in the application were considered and set aside.
- Router web server limits: reduced Nginx 1.26.1 without `allow`/`deny`, basic authentication, compression on the fly or Brotli; `proxy_pass`, `gzip_static` and `rewrite` are available. Its service has no working reload: use `nginx -s reload`. Our file is `conf.d/zz-coffre.conf`, so that the router's own site stays the default one.
- [x] Relay the WebDAV folder under the origin of the application (`/sync/`, router Nginx, 2026-12-29): the WebDAV server answers 401 to an unauthenticated `OPTIONS`, so a cross-origin call would fail. Only `name.enc` files (20 MB at most) and GET, HEAD, PUT, DELETE, PROPFIND pass; `Depth` is forced to 1 and `WWW-Authenticate` is hidden so that the browser does not open its own password window. Checked with the real account: list, read, replace, delete.
- [x] Readme section (2026-12-29): setup and account, how to enable the synchronisation, special cases, lost device, what the router can and cannot see. Stated limit: the router also serves the application and receives the WebDAV password, so it must be trusted.

### 5.2 Remote storage, one file per device
- [x] Exchange with the folder (2026-12-29): `Core/VaultSynchronizer.cs` reads every `.enc`, merges it and writes only the file of this device, when it differs from the stored vault. `Client/Services/WebDavVaultRemote.cs` and `vaultRemote.js` do the requests. No reliance on `ETag`. An unreadable file is reported and left as it is; the unreadable file of this device is written again, except when a newer application wrote it.
- [x] The file of this device is merged too: a vault restored from an old backup gets back its later changes. Consequence: with the synchronisation enabled, an old backup cannot undo recent changes.
- [x] The service worker answers 418 when the network fails: handled as "router unreachable". Checked in the published application, with the router stopped; the encrypted files never enter the offline cache.
- [x] `VaultService` makes its changes one at a time, so that a merge and a save never overlap.
- [x] A version received while the same entry is being edited is kept in its other versions.
- [x] An entry deleted elsewhere while it is being edited (2026-12-29): the form says so as soon as the deletion is received, keeps what was typed and offers to add it again, as a new entry (the identifier of a deleted entry is not used again). Checked between two isolated browsers, with the addition and with the cancellation.
- [x] File name: device name suggested from the browser (e.g. `Windows-Edge`; the computer name is not readable), editable once, plus a short random code (`PC-bureau-7f3a.enc`). The name is visible on the NAS.
- [x] Keep IndexedDB as the local copy: unlock and work offline from it; push the local changes and pull the remote ones when the NAS is reachable (on unlock, after each save, on "Synchroniser").
- [x] Not needed: whether the file of this device is up to date is found by comparing it with the stored vault at each exchange.
- [x] Network errors never block local work: the sync state is shown. Entries with several versions are counted in the synchronisation window (see 5.4).

### 5.3 Settings and credentials
- [x] Sync settings window (2026-12-29), opened from the cloud icon of the header while the vault is unlocked: device name (suggested from the browser, e.g. `Windows-Edge`, followed by a random code and never changed afterwards), account and password checked before they are stored, change of account, disable. No address: it is always `/sync/`, the security policy (CSP) forbids any other one.
- [x] Settings stored in IndexedDB next to the vault (`sync-settings`), never in the vault, its backups or the remote folder.
- [x] WebDAV password encrypted with the key of the vault (idea of the user, 2026-12-29; replaces "asked at each session / stored in clear"): it is only needed once the vault is open. Decrypted for the time of an exchange. When the vault gets another key (import with another passphrase), it must be typed again.
- [x] Exchange when the vault is unlocked, after each save and on demand (`VaultSyncManager`); the state is shown by the icon and in the window, with the files that could not be merged. A failure never blocks the vault: the next save or unlocking tries again.
- [x] Changes received from another device no longer count as an activity of the user for the automatic lock.
- [x] Never log URLs with credentials or response bodies: the exchange logs nothing, the password only travels in the `Authorization` header.

### 5.4 Conflict handling
- [x] Deletion tombstones in the payload (2026-12-29): content version 2, `deleted` holds the identifier and the date only. Versions without them are still read; an application that only knows version 1 refuses the new files, so every device must be updated. The identifier of a deleted entry is not used again.
- [x] A change or a deletion is always dated after the previous change of the entry, even when the clock of this device is behind.
- [x] Merge in memory (`Core/VaultMerge.cs`, `VaultService.MergeAsync`, 2026-12-29), content version 3: an entry keeps the dates of its replaced versions, without their content. They tell an old version from a simultaneous change, which a single `UpdatedAt` cannot do. Rules in `Docs/FORMAT.md`. Tested with 300 random scenarios on three devices (same final content, no password lost) and by checking that deliberate errors in the rules fail the tests.
- [x] Correction (2026-12-29): the random part of the dates was less than 1 ms, so two devices whose clocks are behind could rarely date two changes identically, and one was then lost. Found by the random scenarios (1 failure in 12,000); now 100 ms (a hundred times more values), 0 in 12,000.
- [x] Deviation: an entry deleted on a device and changed on another one is kept even when the change was made just before the deletion, since the deletion did not know it.
- [x] Do not deploy content version 3 before the synchronisation is complete: only one update for the devices. Delivered with version 1.2.0 (2026-12-29); the 162 files served by the router are identical to the published ones.
- [x] Merge and local changes do not run at the same time (see 5.2).
- [x] Show the versions of an entry and let the user choose the one to keep (2026-12-29, `VaultVersionsPanel`, `VaultService.KeepVersionAsync`): only the fields that differ are shown, the entries to compare come first in the list and are counted in the synchronisation window. The choice is a new change: different choices on two devices are both kept, and so is a version received after the display. No separate removal: choosing a version removes the others.
- [x] Device clocks may differ: the clocks only decide which simultaneous version is shown first, the other one is kept.
- [x] A device no longer used (2026-12-29): the synchronisation window lists the other devices with the date of their last save, and removes the file of one of them after a confirmation. The file is read and merged a last time first; an unreadable one is only removed when the user accepts the loss. A device still in use comes back with its next exchange.
- [x] Decision: the tombstones are kept for good. Removing one too early would bring a deleted entry back from a device that was away, and each one only holds an identifier and dates.
- [x] Correction (2026-12-29): the confirmations opened behind the synchronisation window (same `z-index`), so "Désactiver" could not be confirmed.
- [x] Passphrase changed on another device (2026-12-29, `VaultSyncManager.AdoptPassphraseAsync`): its file is reported, and its passphrase can be typed in the synchronisation window. The entries of both are merged and stored at once with the new key; a wrong passphrase or a failure changes nothing. The WebDAV password is encrypted again without being asked. The files of the other devices are never overwritten. Also joins two vaults created separately.
- [x] Change my passphrase (2026-12-29, `VaultPassphraseDialog`, `VaultSyncManager.ChangePassphraseAsync`, `VaultService.ChangePassphraseAsync`), whether the synchronisation is enabled or not. The current passphrase is asked again; the vault is stored at once with a new salt and key, and the WebDAV password is encrypted again. A failure changes nothing; once the vault is stored, a later incident (vault locked, settings not written) is not reported as a failure, since only the new passphrase opens the vault. The other devices take the new one as described above. Checked with two isolated browsers and a stand-in router. Not delivered yet (version 1.2.0 does not have it).
- [x] One window for the two ways to move the vault (2026-12-29, user request): `VaultSyncDialog` has a tab "Manuel (.enc)" (`VaultBackupPanel`: export and import) and a tab "WebDAV" (synchronisation), opened first when it is enabled. Tabs rather than an option: both can be used at the same time. The frame at the bottom of the page is removed; the lock screen keeps its import. Not delivered yet.

### 5.5 Tests and checks
- [x] Unit tests with an in-memory remote folder: two devices, offline changes, same entry changed twice, deletion, damaged file, unreadable passphrase, vault locked meanwhile, change in another tab. `vaultRemote.js` is tested against a small HTTP server.
- [x] Two isolated Chrome contexts with the published application and a stand-in folder (2026-12-29): wrong password refused, a deletion received by the other device, exchange after lock and unlock without typing the password, folder stopped, same entry changed on both and version chosen on one.
- [x] Manual check on the router (2026-12-29, reported by the user): the synchronisation is enabled on the PC and on the phone, and the phone has all the entries.
- [ ] Manual check on the router, remaining: change made away from home then synchronised, same entry changed on both devices, router unreachable. Already checked with two isolated browsers and a stand-in router.

Files: `Core/VaultContracts.cs`, `Core/VaultService.cs`, new `Client/Services/WebDavVaultStorage.cs`, sync settings page / component, `Client/Dico.xml`, `Readme.md`, `Tests/Core`.

---

## Phase 6 — One vault per user

Asked by the user on 2026-12-29. Storage, lock screen, synchronisation per user and renaming done and delivered on 2026-12-30 (version 1.3.1). Several people can use the same application, each one with their own vault, their own passphrase and their own folder on the router.

Decided by the user:
- A user is a first name, typed on the lock screen with the passphrase. It is kept in clear in the browser so that it is not typed again, and can be changed.
- The synchronisation only concerns the devices of one user: nothing is exchanged between users.
- The files of a user are in a sub-folder that has their name.
- Another name typed on the lock screen opens the vault of another user. The window that changes the passphrase also changes the name of the user (renaming); the sub-folder on the router follows by itself.

Consequences:
- The name selects a vault, it is not an account: no server checks it, and only the passphrase protects the vault. The name is visible in the browser and on the router.
- Names are compared without case, accents nor surrounding spaces (`Élodie` = `elodie`); the simplified name is the one of the folder, the typed one is displayed. Two people with the same first name must choose two different ones.
- One WebDAV account shared by all the users (user decision, after considering one account per user): the files are encrypted. Accepted limit: anyone who has the account can copy, delete or replace the files of the others on the router, without being able to read their content. The vaults stored on the devices are not affected. The application itself only uses the folder of the open user.
- The folder has the simplified first name; the application creates it, and a renaming moves to another folder without any action on the router (6.5).

### 6.1 Router
- [x] Check with the real account, directly on the WebDAV server of the router (2026-12-30, 9 of 9): a sub-folder can be created (`MKCOL` 201), listed, written, read and emptied. Creating it again answers 405 and keeps its content; a missing folder answers 404. The application can therefore create the folders.
- [x] Relay (`Tools/Router/site.sh`, 2026-12-30): files (`GET`, `HEAD`, `PUT`, `DELETE`) in the main folder or in the one of a user; folders (`PROPFIND`, `MKCOL`), without `DELETE`, which would also delete their files (allowed later for the folder of a user, see 6.5). Checked by the script itself on the router, which puts the previous configuration back otherwise. Installed on the router with version 1.3.1.
- For a folder that does not exist, the WebDAV server of the router answers 200 without content nor password request (404 with the right account). Nothing is revealed, but the first installation (1.3.0) was refused by a check that expected 401; the application now creates the folder in this case too, so that a wrong account is reported as such.
- [x] `check-sync.mjs` also accepts the address of the folder of a user, created if needed.

### 6.2 Storage in the browser
- [x] One vault and one set of synchronisation settings per user (2026-12-30): records `vault/<user>` and `sync-settings/<user>`, and the last name typed in `last-user`. `VaultUser` compares the names.
- [x] The existing vault, and its synchronisation settings, are given to the first user without vault who opens it with its passphrase, in one transaction; nothing changes with a wrong passphrase. No creation is offered meanwhile. An import on the lock screen replaces it, after the confirmation (forgotten passphrase). An older version of the application no longer finds the vault afterwards.
- [x] The detection of a change made in another tab works per user.
- [x] Every read and write names its user. An exchange or a save started for a user never goes on with the vault of another one opened meanwhile, even when both vaults have the same key (one created from a backup of the other).

### 6.3 Lock screen
- [x] First name (filled with the last one) and passphrase; the passphrase has the focus when the name is known (2026-12-30).
- [x] A name without vault on this device never opens an empty one by mistake: the screen says so, then offers to create a vault or to import a backup. On a device without any vault, the creation is shown directly.
- [x] The name of the open vault is shown above the list, and its simplified form is in the name of the exported file.
- [x] An import replaces the vault of the typed user only; the confirmation is asked again when another name is typed.
- Checked in an isolated Chrome: vault created and synchronised by version 1.2.0, then opened with this one at the same address (wrong passphrase, right one, second user, return to the first one, reload). The previous scenarios (devices, versions, passphrase, export and import) still pass.

### 6.4 Synchronisation
- [x] `vaultRemote.js` and `VaultSynchronizer` only list, read, write and delete in the folder of the user, created at the first exchange (2026-12-30).
- [x] Update from version 1.2.0: `FormerFolders` in the settings says that the file of this device is still in the main folder. Once written in the folder of the user, it is merged a last time and deleted there. Files of devices never updated stay in the main folder, to be deleted by hand.
- [x] The upgrade screen and the synchronisation window ask for the same first name on every device: with two different ones they would silently no longer synchronise.
- Checked with two isolated browsers created by version 1.2.0 and updated one after the other, then a second user on one of them. The stand-in router applies the rules read from `site.sh`.

### 6.5 Renaming a user
- [x] The window of the key changes the name, the passphrase or both, always with the current passphrase. Vault, settings and last name are changed in one transaction (2026-12-30).
- [x] Refused when the name already has a vault on this device or files on the router. With the synchronisation enabled, the router must answer: the name cannot be checked otherwise. A folder this device already used is accepted, so that a former name can be taken back.
- [x] The other devices follow. Moving the folder (`MOVE`) would not be enough: they would find nothing and create it again. The name and the date of its change are therefore kept in the encrypted content.
- [x] The renamed device writes its file in the new folder, and also in the former one while another device has its only file there. Each other device reads the new name there, takes it, writes its file in the new folder and removes its former one. The former folder ends up empty.
- [x] The former folder is deleted (2026-12-30, user request; it was left there at first). The last device that leaves it deletes it, only after listing it again and finding nothing at all, any kind of file included. Never the main folder: the application and the relay both refuse it. Accepted limits: a file written between the two requests would be lost on the router, not on its device; the holder of the WebDAV account can delete the folder of a user at once. A refusal of the router does not stop the synchronisation. Tested with two isolated browsers.
- [x] Delivered with version 1.3.2 (2026-12-30), application and relay together. The WebDAV server of the router deletes an empty folder (`check-sync.mjs` on a new folder, run by the user). The relay sends `Depth: infinity`, required by the standard to delete a folder.
- [x] `FormerFolders` is a list: a second renaming may come before every device followed the first one. A device that also has a file in a later folder is not late any more, otherwise two devices would wait for each other.
- [x] Renamed on two devices at the same time: the latest change is kept. Name and passphrase changed together: the other devices ask for the new passphrase first, then follow the name.
- [x] Content version 4 (`user`, described in `Docs/FORMAT.md`): version 1.2.0 refuses it instead of losing the name. The recovery script reads it.
- [x] A backup that holds the name of another user does not rename the one who imports it; a backup older than a renaming does not cancel it.
- Known limits: a device whose vault cannot take the new name (somebody else has it there) says so and stays in the former folder, until another name is chosen. A device renamed while its synchronisation is disabled is not followed by the others. The former name must not be given to somebody else before every device followed.
- Checked with two isolated browsers created by version 1.2.0: refusals, renaming while the phone is locked, late device shown, phone that follows at its next opening, former name unknown afterwards.

### 6.6 Tests and delivery
- [x] Two users on one browser and two devices per user: no entry, setting nor file passes from one to the other. Renaming with a device that was away. Update from version 1.2.0 with its real storage (2026-12-30, isolated browsers).
- [x] Readme.
- [x] Site and relay installed together with `deploy.ps1` (2026-12-30, version 1.3.1), with the passphrase change and the new window. The served files are the published ones.
- [x] PC and phone of the user updated and synchronised (2026-12-30, confirmed by the user).

---

## Phase 7 — Entry form

Asked by the user on 2026-12-30.

- [x] Generate a password (`Core/PasswordGenerator.cs`): icon button next to the password, on a new entry only. Rules in `VaultPasswordGenerator` of `appsettings.json`; the length chosen by the user is respected, from 4 to 128; a missing or unreadable rule takes its default.
- [x] New entry from another one: "Nouvelle" button after "Modifier", every field copied except the password. Cancelling shows the first entry again.
- [x] List sorted by name (case ignored), then by date of the last change, the latest first; the entries with several versions to compare stay before them.
- [x] Checked on a computer and a phone screen (isolated browsers, development build).
- [x] Delivered with version 1.4.0 (2026-12-30): the 162 files served by the router are the published ones; update from 1.3.2 checked in an isolated browser, vault kept.

---

## Phase 8 — Share an entry with another user

Asked by the user on 2026-12-30, who chose to send a copy rather than to keep a common entry up to date. Design validated by the user on the same day.

Principle: the "Partager" button of an entry encrypts a copy that only the chosen user can open, and leaves it on the router. The recipient accepts it into their vault or refuses it. No passphrase is exchanged. An accepted copy cannot be taken back.

### 8.1 Keys of a user

- [x] Two P-256 key pairs per user, created with the Web Crypto API: ECDH to receive, ECDSA to sign. Created after a successful exchange, so that a second device takes the existing ones.
- [x] Private keys in the encrypted content of the vault: they follow the user on every device. Content version 5 (`VaultPayload`); an older application refuses it instead of losing the keys, so every device must be updated. Update `Tools/recover-vault.mjs` and the format document.
- [x] Two devices that created keys at the same time keep the oldest ones, whatever the order of the merge; the other device publishes them again.
- [x] Public keys and displayed first name in `share--keys/<name>.enc`, in clear (the names of the folders already are).

### 8.2 Trust

The WebDAV account is common: anyone who has it could replace a public key and receive the copies meant for somebody else.

- [x] Code of a user: 16 digits derived from both public keys (PBKDF2, to slow down a search of similar keys). It is shown to its owner in the synchronisation window as a disabled field.
- [x] First exchange with a person: nothing is asked, their keys are kept in the vault (choice of the user on 2026-12-30, instead of a comparison of the codes). Accepted limit: keys replaced on the router before the first exchange are not noticed.
- [x] Keys different from the known ones: clear warning, and comparison of the code before sending or accepting. The same comparison is asked when known keys come back under another first name: otherwise, somebody known could pass for somebody else.

### 8.3 Send

- [x] "Partager" button in the toolbar of the entry, shown when the synchronisation is enabled. Window: recipient, chosen among the published keys, and "Inclure la description", unticked (notes may be personal).
- [x] An entry with several versions to compare must be settled first.
- [x] Encryption: one-time ECDH key, HKDF-SHA-256, AES-256-GCM, random salt and IV. The sender signs the content first (sender, recipient, identifier, date and entry), then everything is encrypted: the sender cannot be read on the router. The content is padded to hide the length of the password.
- [x] File `share--<recipient>/<random identifier>.enc`. The simplified first names never hold two hyphens in a row: these folders cannot be the one of a user, and the relay of the router already accepts them.
- [x] The router must answer: nothing is sent later without the user knowing.

### 8.4 Receive

- [x] After each exchange, read `share--<user>/` (and the one of the former names). Files too large, damaged, badly signed or meant for somebody else are never opened as an entry.
- [x] Notice above the list: who shares, and the name of the entry. "Voir" opens the copy without its password, with "Ajouter à mon coffre" and "Refuser". Unreadable files are counted and can be deleted.
- [x] Accept: the entry is stored first, then the file deleted. The entry takes the identifier of the copy: an interruption, a second device or an old file put back never adds it twice, even once deleted.
- [x] Refuse: the file is deleted. The sender is not told, in either case.
- [x] The entry keeps its origin (sender and source entry). When the same entry is shared again, for example after a change of password, the application offers "Mettre à jour ma fiche" (its name is kept, and its description when none was sent) or "Garder les deux". Of several waiting copies of the same entry, only the latest is shown.

### 8.5 Renaming

- [x] The renamed user publishes the keys under the new name and removes the former ones; the copies waiting under the former name are moved to the new folder.

### 8.6 Tests and delivery

- [x] Unit tests: keys merged between devices, content version 4 to 5, wrong recipient, forged signature, altered file, copy accepted twice, copy put back after a deletion, renaming.
- [x] JavaScript tests of the encryption, with an independent implementation as for the vault file.
- [x] Two users in isolated browsers, computer and phone screens.
- [x] Readme and format document.
- [x] Delivered with version 1.5.0 (2026-12-30): the 163 files served by the router are the published ones; update from 1.4.0, offline start and a complete sharing checked on the published site.
- [x] On the real router: one sharing between two test names, checked by the user on 2026-12-30. Every device must be updated: an older application refuses the vaults saved by this one.

A failure of the sharing does not make the synchronisation of the vault fail; it is shown in its window.

Not included: common entry kept up to date, list and cancellation of the copies sent, sending to somebody who has no vault on this router.

---

## Order of work

0. Phase 0 first: it restores the development loop needed for everything else (one commit per item, `build(...)` / `refactor(...)`).
1. Phase 1 (each item = one commit, `fix(...)` / `feat(...)`).
2. Phase 3.1 before any real data is stored (format change is cheapest now).
3. Phase 2.1 then 2.2 → 2.6.
4. Phase 3.2, then Phase 4.
5. Phase 5 (synchronisation) once 3.1 is done (the payload version is needed for tombstones) and 2.1 is settled (how the key is kept in memory also drives re-encryption for the upload).

## Phase 9 — Open the vault with biometrics

Asked by the user on 2026-12-30. Branch: `feature/biometric-unlock` (from `develop`). Tried first with a page apart: Windows Hello and Firefox give the needed secret on the PC of the user.

Principle: a passkey of the device (WebAuthn, `prf` extension) gives a secret after a fingerprint, a face or the code of the device. This secret encrypts a copy of the key of the vault, kept on this device only. The passphrase is not stored, and still opens the vault.

### 9.1 Encryption and storage

- [x] `vaultBiometrics.js`: create the passkey, get its secret, wrap and unwrap the key of the vault (HKDF-SHA-256, AES-256-GCM). The passphrase is checked before the passkey is created.
- [x] Record `biometrics/<user>` in IndexedDB: neither in the vault, nor in its backups, nor on the router. It follows a renaming.
- [x] A new passphrase (changed here or taken from another device) makes the record useless: it is deleted, biometrics must be enabled again.

### 9.2 Rules (`Core/VaultBiometrics.cs`)

- [x] Off by default, for each device and each user; the passphrase is asked to enable it.
- [x] The passphrase is asked again after 14 days (`VaultBiometrics:PassphraseDays`, `0` to never ask), so that it is not forgotten.

### 9.3 Screens

- [x] Header button, shown on a compatible device: window to enable or disable.
- [x] Button on the lock screen when it is enabled for the typed name: a large fingerprint (`fingerprint.svg`, drawn for the application: Lagoon has none).
- [x] Header, asked by the user: the settings of the vault are beside the page name (in the menu button on a narrow screen, with their text). On the right: exchange now (when the synchronisation is enabled), hold of the automatic lock, and the lock as the last icon.

### 9.4 Tests and delivery

- [x] Unit tests and JavaScript tests with a simulated authenticator.
- [x] Isolated browser with a virtual authenticator, computer and phone screens: enabling, opening, refusal, 14 days, renaming, new passphrase, disabling, device without `prf`.
- [x] Readme.
- [x] Real phone, with version 1.6.0 on the router (confirmed by the user on 2026-12-30).
- [x] PC with Windows Hello and Firefox, also in airplane mode (confirmed by the user on 2026-12-30).

Accepted limit: the code of the device can replace the fingerprint, so whoever knows it can open the vault.

---

## Decisions log

- 2026-12-30 — Version 1.6.1: the search row shrank (40 px to about 21 px) above a list long enough to scroll; it now keeps its height (the 165 files served by the router are the published ones). Checked on the published site at 3 sizes, with the update from 1.6.0 and the use without network.
- 2026-12-30 — Opening with biometrics (phase 9), version 1.6.0 (same vault format as 1.5.1; the 165 files served by the router are the published ones). Checked on the published site: update from 1.5.1, and biometrics without network with a simulated reader.
- 2026-12-30 — Lock screen, version 1.5.1 (same vault format as 1.5.0; the 164 files served by the router are the published ones): the vault is drawn on a blue panel (left half on a computer, above the form under 992 px) with `images/vault.svg`, the application icon without its background. The Web Crypto note is removed and the backup advice moves next to the export.
- 2026-12-30 — Sharing: a copy sent to another user (Phase 8), rather than a common entry (simultaneous changes, deletions and removal of a person to handle). A common vault with its own first name and passphrase already covers the few passwords used by everybody.
- 2026-12-22 — Phase 0: base href set to `/` as in the `lgn-pwa` template (was `./`). For a sub-path host (e.g. GitHub Pages `/repo/`), publish with `-p:StandaloneBaseHref=/repo/`.
- 2026-12-22 — Phase 0: `App.EnvironmentName` / `EnvironmentColor` not set: a personal production app should not show a permanent "DEV" badge.
- 2026-12-22 — Phase 0: `Vault.Web` / `Vault.Core` names kept (template uses `Client`): `Vault.Core` is the UI-agnostic library required by the spec; the solution stays a `.sln`.
- 2026-12-22 — Projects renamed to the Lagoon convention: `Vault.Web` → `Vault.Client` in `Client/` (namespace `Vault.Client`), `Vault.Core` moved to `Core/` (name and namespace unchanged). Build: `dotnet build Client`. Stored vaults are unaffected (IndexedDB is tied to the origin).
- 2026-12-22 — French only: the `Dico.xml` schema declares only `fr` (the `en` attribute was removed from the schema and the 79 keys), `index.html` uses `lang="fr"`. New keys need only a French text; re-adding English means declaring `en` again and translating every key.
- 2026-12-22 — Entry web address: "Ouvrir le site" calls `window.open(url, "_blank", "noopener,noreferrer")` instead of `LgButton Uri`/`Target` (Lagoon's `window.open` keeps `window.opener`, so the opened site could reach the vault tab). Chrome/Edge open a new tab; the Claude desktop browser pane loads any new-tab link in the current tab, so check this behaviour in a real browser.
- 2026-12-22 — Phase 0: explicit reference to `Microsoft.AspNetCore.Components.WebAssembly.Authentication` 10.0.16 (aligned with the other ASP.NET packages; the template uses 10.0.15).
- 2026-12-22 — Phase 0: `LocalServerRoutesHandler.CreateResponse` takes `HttpContent?` (project has `Nullable` enabled, the template does not).
