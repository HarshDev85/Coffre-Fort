// Checks the synchronisation folder of the router with the WebDAV account, as the application uses it.
// Optionally checks that this account cannot change the application itself, which could capture the passphrase.
// Only works on new files of its own, removed at the end. The password is neither shown nor kept.
//
// Usage:
//   node check-sync.mjs <address ending with /sync/ or /sync/<user>/> <account>
// The folder of a user is created when it does not exist; it is then deleted at the end, once empty.
//   node check-sync.mjs <address> <account> <application folder through WebDAV> <SHA-256 fingerprint of the router's certificate> <same folder through the Windows share>
import { randomBytes } from "node:crypto";
import { existsSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import http from "node:http";
import { join } from "node:path";
import { createInterface } from "node:readline";
import { Writable } from "node:stream";
import tls from "node:tls";

const [folder, user, direct, fingerprint, share] = process.argv.slice(2);
if (!user || (direct && !share)) {
  console.error("Utilisation : node check-sync.mjs <adresse /sync/> <utilisateur> [<dossier de l'application en WebDAV> <empreinte du certificat du routeur> <même dossier par le partage Windows>]");
  process.exit(1);
}
const base = new URL(folder.replace(/\/*$/, "/"));
const run = randomBytes(4).toString("hex");
const names = [`essai-PC-bureau-${run}.enc`, `essai-Android-Chrome-${run}.enc`];

function askPassword() {
  if (!process.stdin.isTTY) return new Promise(r => { let t = ""; process.stdin.on("data", d => t += d).on("end", () => r(t.trim())); });
  return new Promise((resolve, reject) => {
    process.stderr.write(`Mot de passe WebDAV de « ${user} » (rien ne s'affiche) : `);
    const reader = createInterface({ input: process.stdin, output: new Writable({ write: (c, e, d) => d() }), terminal: true, historySize: 0 });
    const end = f => { reader.close(); process.stderr.write("\n"); f(); };
    reader.once("SIGINT", () => end(() => reject(new Error("Annulé."))));
    reader.question("", a => end(() => resolve(a)));
  });
}

// The final address has a real certificate, checked as a browser does. The router's own address has a
// self-signed one: its fingerprint is checked. In both cases, before the password is sent.
function connect(url) {
  const pinned = url.host !== base.host;
  return new Promise((resolve, reject) => {
    const socket = tls.connect({ host: url.hostname, port: url.port || 443, servername: pinned ? "" : url.hostname, rejectUnauthorized: !pinned, timeout: 10000 }, () => {
      if (pinned && socket.getPeerCertificate().fingerprint256 !== fingerprint) { socket.destroy(); reject(new Error("Le certificat n'est pas celui attendu : rien n'a été envoyé.")); } else resolve(socket);
    });
    socket.on("error", reject).on("timeout", () => socket.destroy(new Error("Le routeur ne répond pas.")));
  });
}

let authorization;
async function send(method, name, headers = {}, body) {
  const url = new URL(name, base);
  const socket = await connect(url);
  return new Promise((resolve, reject) => {
    const request = http.request({ method, path: url.pathname, createConnection: () => socket, headers: { Host: url.host, Authorization: authorization, Connection: "close", ...(body === undefined ? {} : { "Content-Length": Buffer.byteLength(body) }), ...headers } }, response => {
      let text = ""; response.setEncoding("utf8").on("data", d => text += d).on("end", () => resolve({ status: response.statusCode, etag: response.headers.etag, text })).on("error", reject);
    });
    request.on("error", reject); request.end(body);
  });
}

const ok = s => s >= 200 && s < 300;
const results = [];
const report = (name, passed, detail) => { results.push(passed); console.log(`${passed ? "OK    " : "ÉCHEC "} ${name} (${detail})`); };
async function list() {
  const answer = await send("PROPFIND", "", { Depth: "1" });
  const paths = [...answer.text.matchAll(/<(?:[\w-]+:)?href[^>]*>([^<]*)</gi)].map(m => decodeURIComponent(new URL(m[1].replace(/&amp;/g, "&"), base).pathname));
  return { status: answer.status, files: paths.map(p => p.split("/").pop()).filter(n => n.endsWith(".enc")) };
}

// Puts a file there through the Windows share, then tries to change it with the WebDAV account
async function checkApplicationFolder() {
  const site = direct.replace(/\/*$/, "/");
  const probe = `essai-acces-${run}.txt`;
  const local = join(share, probe);
  try {
    const add = await send("PUT", site + probe, {}, "ajout");
    report("Ce compte ne peut pas ajouter un fichier à l'application", !existsSync(local), `réponse ${add.status}`);
    writeFileSync(local, "origine");
    const replace = await send("PUT", site + probe, {}, "remplacement");
    report("Ce compte ne peut pas remplacer un fichier de l'application", existsSync(local) && readFileSync(local, "utf8") === "origine", `réponse ${replace.status}`);
    const remove = await send("DELETE", site + probe);
    report("Ce compte ne peut pas supprimer un fichier de l'application", existsSync(local), `réponse ${remove.status}`);
  } finally {
    rmSync(local, { force: true });
  }
}

const created = [];
let isFolderCreated = false;
try {
  authorization = "Basic " + Buffer.from(`${user}:${await askPassword()}`, "utf8").toString("base64");
  if ((await send("PROPFIND", "", { Depth: "1" })).status === 404) isFolderCreated = ok((await send("MKCOL", "")).status);
  const contents = [randomBytes(150000).toString("base64"), randomBytes(3000).toString("base64")];
  for (const [i, name] of names.entries()) {
    const put = await send("PUT", name, {}, contents[i]);
    if (put.status === 401) throw new Error("Nom d'utilisateur ou mot de passe refusé.");
    if (!ok(put.status)) throw new Error(`Le fichier d'essai n'a pas pu être créé (réponse ${put.status}).`);
    created.push(name);
  }
  const first = await list();
  report("Liste les fichiers du dossier", first.status === 207 && names.every(n => first.files.includes(n)), `réponse ${first.status}, ${first.files.filter(n => names.includes(n)).length} fichiers d'essai sur 2`);
  const read = await Promise.all(names.map(n => send("GET", n)));
  report("Relit chaque fichier sans différence", read.every((r, i) => r.text === contents[i]), "200 Ko et 4 Ko");
  await send("PUT", names[0], {}, "court");
  report("Remplace un grand fichier par un petit, sans reste", (await send("GET", names[0])).text === "court", "relu aussitôt");
  report("Ne touche pas au fichier de l'autre appareil", (await send("GET", names[1])).text === contents[1], "identique");
  const gone = await send("DELETE", names[0]);
  if (ok(gone.status)) created.splice(created.indexOf(names[0]), 1);
  const last = await list();
  report("Un fichier supprimé quitte la liste", ok(gone.status) && !last.files.includes(names[0]) && last.files.includes(names[1]), `réponse ${gone.status}`);
  if (direct) await checkApplicationFolder();
} catch (error) {
  console.error("Arrêt : " + error.message); results.push(false);
} finally {
  for (const name of created) { const d = await send("DELETE", name).catch(() => ({ status: 0 })); console.log(ok(d.status) ? "Fichier d'essai supprimé." : `À supprimer à la main : ${name}`); }
  if (isFolderCreated) {
    const content = await send("PROPFIND", "", { Depth: "1" }).catch(() => ({ text: "" }));
    // A single address is the folder itself
    if ([...content.text.matchAll(/<(?:[\w-]+:)?href[^>]*>/gi)].length === 1) {
      const d = await send("DELETE", "", { Depth: "infinity" }).catch(() => ({ status: 0 }));
      report("Supprime le dossier d'essai, vide", ok(d.status) && (await send("PROPFIND", "", { Depth: "1" })).status === 404, `réponse ${d.status}`);
    }
  }
}
console.log(`\nRésultat : ${results.filter(Boolean).length} sur ${results.length}.`);
process.exitCode = results.every(Boolean) ? 0 : 1;
