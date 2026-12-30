// Checks the published PWA in an isolated headless Chrome (temporary profile) through the DevTools protocol:
// service worker and offline cache, installability, offline start, vault creation offline, and optionally the
// update flow (new version published while the page is open, "Recharger" banner, old cache removed).
//
// Usage, from the repository root, with the published site served (see Readme):
//   node Tests/JavaScript/pwa-check.mjs http://127.0.0.1:4173/
//   node Tests/JavaScript/pwa-check.mjs http://127.0.0.1:4173/ "dotnet publish Client -c Release -o publish -p:Version=9.9.9" .
// The second form republishes the site with another version during the check: publish again afterwards.
import { execSync, spawn } from "node:child_process";
import { mkdtempSync, rmSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";

const chrome = "C:/Program Files/Google/Chrome/Application/chrome.exe";
const site = process.argv[2] ?? "http://127.0.0.1:4173/";
const profile = mkdtempSync(join(tmpdir(), "pwa-check-"));
const port = 9333;
const proc = spawn(chrome, ["--headless=new", `--remote-debugging-port=${port}`, `--user-data-dir=${profile}`, "--no-first-run", "about:blank"], { stdio: "ignore" });
const sleep = ms => new Promise(r => setTimeout(r, ms));
let ws, id = 0; const pending = new Map(); const events = [];
async function connect() {
  for (let i = 0; i < 50; i++) {
    try {
      const list = await (await fetch(`http://127.0.0.1:${port}/json/list`)).json();
      const page = list.find(t => t.type === "page");
      if (page) { ws = new WebSocket(page.webSocketDebuggerUrl); await new Promise(r => ws.onopen = r); break; }
    } catch { }
    await sleep(200);
  }
  ws.onmessage = m => { const d = JSON.parse(m.data); if (d.id && pending.has(d.id)) { pending.get(d.id)(d); pending.delete(d.id); } else if (d.method) events.push(d); };
}
const send = (method, params = {}) => new Promise(r => { const i = ++id; pending.set(i, r); ws.send(JSON.stringify({ id: i, method, params })); });
const evaluate = async expr => (await send("Runtime.evaluate", { expression: expr, awaitPromise: true, returnByValue: true })).result?.result?.value;
async function waitFor(expr, ms = 60000) { const end = Date.now() + ms; while (Date.now() < end) { if (await evaluate(expr)) return true; await sleep(500); } return false; }
const appReady = "document.body && /Ouvrir votre coffre|Créer votre coffre/.test(document.body.innerText)";
const result = {};
try {
  await connect();
  await send("Page.enable"); await send("Runtime.enable"); await send("Network.enable"); await send("Log.enable");
  await send("Page.navigate", { url: site });
  result.firstLoad = await waitFor(appReady);
  result.swActivated = await waitFor("navigator.serviceWorker.ready.then(r => r.active?.state === 'activated')", 60000);
  // Let the service worker finish caching, then reload so that it controls the page
  await sleep(5000);
  await send("Page.reload", { ignoreCache: false });
  result.reloadLoad = await waitFor(appReady);
  result.controlled = await evaluate("!!navigator.serviceWorker.controller");
  result.cacheEntries = await evaluate("(async () => { let n = 0; for (const k of await caches.keys()) n += (await (await caches.open(k)).keys()).length; return n; })()");
  result.manifest = (await send("Page.getAppManifest")).result?.errors ?? null;
  result.installabilityErrors = (await send("Page.getInstallabilityErrors")).result?.installabilityErrors ?? null;
  // Offline
  result.cacheNamesV1 = await evaluate("caches.keys()");
  // Offline: create a throwaway vault, reload, the unlock form must come back
  await send("Network.emulateNetworkConditions", { offline: true, latency: 0, downloadThroughput: -1, uploadThroughput: -1 });
  const before = events.length;
  await send("Page.reload", { ignoreCache: false });
  result.offlineLoad = await waitFor(appReady, 60000);
  result.offlineSecureContext = await evaluate("isSecureContext && !!crypto.subtle");
  const click = async selectorExpr => {
    const r = await evaluate(`(() => { const e = ${selectorExpr}; e.scrollIntoView({ block: 'center' }); const b = e.getBoundingClientRect(); return { x: b.x + b.width / 2, y: b.y + b.height / 2 }; })()`);
    for (const type of ["mousePressed", "mouseReleased"]) await send("Input.dispatchMouseEvent", { type, x: r.x, y: r.y, button: "left", clickCount: 1 });
  };
  const type = async (index, text, inputs = "input[type=password]") => {
    await click(`document.querySelectorAll('${inputs}')[${index}]`);
    await send("Input.insertText", { text });
    await send("Input.dispatchKeyEvent", { type: "keyDown", key: "Tab", code: "Tab", windowsVirtualKeyCode: 9 });
    await send("Input.dispatchKeyEvent", { type: "keyUp", key: "Tab", code: "Tab", windowsVirtualKeyCode: 9 });
    await sleep(300);
  };
  // The first name; the versions before 1.3.0 do not ask for it
  const nameInput = ".vault-lock input:not([type=password]):not([type=file])";
  if (await evaluate(`!!document.querySelector('${nameInput}')`)) await type(0, "Test", nameInput);
  await type(0, "Offline-Test-Phrase-1");
  await type(1, "Offline-Test-Phrase-1");
  await click("[...document.querySelectorAll('button')].find(b => b.textContent.includes('Créer le coffre'))");
  result.offlineCreated = await waitFor("document.body.innerText.includes('Nouvelle fiche')", 30000);
  await send("Page.reload", { ignoreCache: false });
  result.offlineReloadShowsUnlock = await waitFor("document.body.innerText.includes('Ouvrir votre coffre')", 60000);
  await type(0, "Offline-Test-Phrase-1");
  await click("[...document.querySelectorAll('button')].find(b => b.textContent.includes('Déverrouiller'))");
  result.offlineUnlocked = await waitFor("document.body.innerText.includes('Nouvelle fiche')", 30000);
  await sleep(1500);
  result.offlineConsoleErrors = events.slice(before)
    .filter(e => (e.method === "Runtime.exceptionThrown") || (e.method === "Log.entryAdded" && e.params.entry.level === "error") || (e.method === "Runtime.consoleAPICalled" && e.params.type === "error"))
    .map(e => e.params.exceptionDetails?.exception?.description ?? e.params.entry?.text ?? e.params.args?.map(a => a.value ?? a.description).join(" ")).slice(0, 10);
  await send("Network.emulateNetworkConditions", { offline: false, latency: 0, downloadThroughput: -1, uploadThroughput: -1 });
  if (process.argv[3]) {
    // Update: publish a new version on the server, then reload twice (install in background, then activate)
    execSync(process.argv[3], { stdio: "ignore", cwd: process.argv[4] });
    await send("Page.reload", { ignoreCache: false });
    await waitFor(appReady, 60000);
    await sleep(15000);
    await send("Page.reload", { ignoreCache: false });
    result.updateLoad = await waitFor(appReady, 60000);
    await sleep(3000);
    result.cacheNamesV2 = await evaluate("caches.keys()");
    result.workerVersion = await evaluate("fetch('service-worker.js', { cache: 'no-store' }).then(r => r.text()).then(t => t.split('\\n')[0])");
    result.registrationBefore = await evaluate("navigator.serviceWorker.getRegistration().then(r => ({ active: r.active?.state, waiting: r.waiting?.state ?? null }))");
    result.banner = await evaluate("document.getElementById('appNewVersion')?.innerText ?? null");
    // Click "Recharger" in the banner: the waiting version is activated and the page reloads
    await click("document.querySelector('#appNewVersion a')");
    await sleep(3000);
    result.afterUpdateLoad = await waitFor(appReady, 60000);
    await sleep(3000);
    result.registrationAfter = await evaluate("navigator.serviceWorker.getRegistration().then(r => ({ active: r.active?.state, waiting: r.waiting?.state ?? null }))");
    result.cacheNamesAfter = await evaluate("caches.keys()");
    result.bannerAfter = await evaluate("document.getElementById('appNewVersion')?.innerText ?? null");
    result.vaultKeptAfterUpdate = await evaluate("document.body.innerText.includes('Ouvrir votre coffre')");
  }
} finally {
  try { ws?.close(); } catch { }
  proc.kill();
  await sleep(1000);
  try { rmSync(profile, { recursive: true, force: true }); } catch { }
}
console.log(JSON.stringify(result, null, 2));
