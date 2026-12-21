const cacheName = "coffre-shell-v1";
const scopeUrl = new URL(self.registration.scope);
const shellFiles = [
    "./",
    "index.html",
    "manifest.webmanifest",
    "appsettings.json",
    "css/app.css",
    "js/vaultCrypto.js",
    "js/vaultStorage.js",
    "icons/vault.svg",
    "_framework/blazor.webassembly.js"
].map(path => new URL(path, scopeUrl).href);

async function cacheApplication() {
    const cache = await caches.open(cacheName);
    await cache.addAll(shellFiles);

    const frameworkUrl = new URL("_framework/", scopeUrl);
    const bootUrl = new URL("blazor.boot.json", frameworkUrl);
    const bootResponse = await fetch(bootUrl);
    if (!bootResponse.ok) {
        throw new Error("Blazor boot manifest is unavailable.");
    }
    await cache.put(bootUrl, bootResponse.clone());

    const bootManifest = await bootResponse.json();
    const frameworkAssets = Object.values(bootManifest.resources ?? {})
        .filter(resourceGroup => resourceGroup !== null && typeof resourceGroup === "object")
        .flatMap(resourceGroup => Object.keys(resourceGroup ?? {}))
        .map(resource => new URL(resource, frameworkUrl).href);
    await cache.addAll([...new Set(frameworkAssets)]);
}

self.addEventListener("install", event => {
    event.waitUntil(cacheApplication());
    self.skipWaiting();
});

self.addEventListener("activate", event => {
    event.waitUntil(
        caches.keys()
            .then(keys => Promise.all(keys.filter(key => key.startsWith("coffre-shell-") && key !== cacheName)
                .map(key => caches.delete(key))))
            .then(() => self.clients.claim()));
});

self.addEventListener("fetch", event => {
    const request = event.request;
    const requestUrl = new URL(request.url);
    if (request.method !== "GET" || requestUrl.origin !== scopeUrl.origin || !requestUrl.href.startsWith(scopeUrl.href)) {
        return;
    }

    if (request.mode === "navigate") {
        event.respondWith(
            fetch(request).then(response => {
                if (response.ok) {
                    const copy = response.clone();
                    caches.open(cacheName).then(cache => cache.put(new URL("index.html", scopeUrl).href, copy));
                }
                return response;
            }).catch(async () => await caches.match(new URL("index.html", scopeUrl).href)));
        return;
    }

    const relativePath = requestUrl.pathname.slice(new URL(scopeUrl).pathname.length);
    const isFrameworkAsset = relativePath.startsWith("_framework/");
    const isStaticAsset = /\.(css|js|svg|webmanifest|json|wasm|dll|dat|br|gz)$/i.test(relativePath);
    if (!isFrameworkAsset && !isStaticAsset) {
        return;
    }

    event.respondWith((async () => {
        const cached = await caches.match(request);
        if (cached) {
            return cached;
        }
        const response = await fetch(request);
        if (response.ok && response.type === "basic") {
            const cache = await caches.open(cacheName);
            await cache.put(request, response.clone());
        }
        return response;
    })());
});