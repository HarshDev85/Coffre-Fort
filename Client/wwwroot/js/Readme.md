Place in this folder the JavaScript files that must stay separate: they are published as they are, neither bundled nor minified.

* ES modules (files using `export`), loaded on demand from C# with `import()`:

	_module ??= await jsRuntime.InvokeAsync<IJSObjectReference>("import", "./js/vaultCrypto.js");

  - vaultCrypto.js: encryption of the vault, used by Services/WebCryptoService.cs
  - vaultStorage.js: storage of the encrypted vault (IndexedDB), used by Services/IndexedDbVaultStorage.cs
  - vaultRemote.js: encrypted files of the devices on the home router, used by Services/WebDavVaultRemote.cs
  - vaultActivity.js: user activity and page visibility for the automatic lock, used by Services/VaultActivityMonitor.cs
  - vaultClipboard.js: clearing of the clipboard after the copy of a password, used by Services/VaultClipboard.cs

* Third-party libraries already minified, referenced in "index.html":

	<script src="js/elevator.js"></script>

Do not move the ES modules to "resources/main-js": that folder is for classic scripts with global functions,
bundled into "main.min.js" and loaded at startup. `export` is a syntax error there.
