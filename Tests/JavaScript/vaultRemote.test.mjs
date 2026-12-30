import assert from "node:assert/strict";
import { createServer } from "node:http";
import { after, beforeEach, test } from "node:test";

const { list, read, remove, removeEmptyFolder, suggestDeviceName, write } = await import("../../Client/wwwroot/js/vaultRemote.js");

const password = "exemple-é-🔑";
const files = new Map();
const folders = new Set();
const requests = [];
let answer;

/** WebDAV folder relayed by the web server of the router: the addresses of its list are those of the WebDAV server. */
const server = createServer(async (request, response) => {
    let body = "";
    for await (const chunk of request.setEncoding("utf8")) body += chunk;
    requests.push({ method: request.method, url: request.url });
    if (answer) return answer(response);
    if (request.headers.authorization !== `Basic ${Buffer.from(`coffre:${password}`).toString("base64")}`) return response.writeHead(401).end();
    const path = request.url.slice("/sync/".length), folder = path.slice(0, path.indexOf("/") + 1), name = path.slice(folder.length);
    if (request.method === "MKCOL") {
        return response.writeHead(folders.has(folder) ? 405 : folders.add(folder) && 201).end();
    }
    if (folder !== "" && !folders.has(folder)) return response.writeHead(404).end();
    if (request.method === "PROPFIND") {
        const items = ["", ...files.keys()].map(file => `<D:response><D:href>https://192.168.8.1:6008/disk/Data/${folder}${file}</D:href></D:response>`);
        return response.writeHead(207).end(`<?xml version="1.0"?><D:multistatus xmlns:D="DAV:">${items.join("\n")}</D:multistatus>`);
    }
    if (request.method === "PUT") {
        const created = !files.has(name);
        files.set(name, body);
        return response.writeHead(created ? 201 : 204).end();
    }
    if (request.method === "DELETE") {
        return response.writeHead((name === "" ? folders.delete(folder) : files.delete(name)) ? 204 : 404).end();
    }
    return files.has(name) ? response.writeHead(200).end(files.get(name)) : response.writeHead(404).end();
});
await new Promise(resolve => server.listen(0, "127.0.0.1", resolve));
after(() => { server.closeAllConnections(); server.close(); });

beforeEach(() => {
    files.clear();
    folders.clear();
    requests.length = 0;
    answer = undefined;
    globalThis.document = { baseURI: `http://127.0.0.1:${server.address().port}/` };
});

test("a file is written, listed, read and replaced", async () => {
    assert.deepEqual(await list("elodie", "coffre", password), []);
    await write("elodie", "PC-1a2b.enc", "première version, plus longue", "coffre", password);
    await write("elodie", "PC-1a2b.enc", "é🔑", "coffre", password);
    files.set("notes.txt", "ignored");

    assert.deepEqual(await list("elodie", "coffre", password), ["PC-1a2b.enc"]);
    assert.equal(await read("elodie", "PC-1a2b.enc", "coffre", password), "é🔑");
    assert.equal(await read("elodie", "absent.enc", "coffre", password), null);
    assert.ok(requests.every(request => request.url.startsWith("/sync/elodie/")));
});

test("the folder of a user is created once, the main one never", async () => {
    await list("elodie", "coffre", password);
    await list("elodie", "coffre", password);
    await list("", "coffre", password);

    assert.deepEqual(requests.map(({ method, url }) => `${method} ${url}`),
        ["PROPFIND /sync/elodie/", "MKCOL /sync/elodie/", "PROPFIND /sync/elodie/", "PROPFIND /sync/elodie/", "PROPFIND /sync/"]);
});

test("a wrong account is reported even when the folder does not exist yet", async () => {
    // Answers seen on the router
    answer = response => response.writeHead(requests.at(-1).method === "MKCOL" ? 401 : 200).end();

    await assert.rejects(list("elodie", "coffre", "wrong"), { message: "VAULT_REMOTE_UNAUTHORIZED" });
});

test("a folder that cannot be created is an error, not an empty one", async () => {
    answer = response => response.writeHead(requests.at(-1).method === "MKCOL" ? 405 : 404).end();

    await assert.rejects(list("elodie", "coffre", password), { message: "VAULT_REMOTE_FAILED" });
});

test("only the named file is deleted, and a missing one is not an error", async () => {
    folders.add("elodie/");
    files.set("PC-1a2b.enc", "a").set("Old-3c4d.enc", "b");

    await remove("elodie", "Old-3c4d.enc", "coffre", password);
    await remove("elodie", "Old-3c4d.enc", "coffre", password);

    assert.deepEqual([...files.keys()], ["PC-1a2b.enc"]);
});

test("a folder is deleted only when it holds nothing at all", async () => {
    folders.add("elodie/");
    files.set("notes.txt", "not a vault");
    await removeEmptyFolder("elodie", "coffre", password);
    assert.ok(folders.has("elodie/"));

    files.clear();
    await removeEmptyFolder("elodie", "coffre", password);
    await removeEmptyFolder("elodie", "coffre", password);
    assert.ok(!folders.has("elodie/"));
    assert.deepEqual(requests.map(({ method }) => method), ["PROPFIND", "PROPFIND", "DELETE", "PROPFIND"]);
});

test("a router that refuses to delete a folder does not stop the synchronisation", async () => {
    answer = response => requests.at(-1).method === "DELETE" ? response.writeHead(405).end() : response.writeHead(207).end("<D:href>/disk/Data/elodie/</D:href>");

    await removeEmptyFolder("elodie", "coffre", password);
    assert.equal(requests.at(-1).method, "DELETE");
});

test("a wrong password is told apart, without appearing in the error nor in the address", async () => {
    const error = await list("elodie", "coffre", "wrong").catch(caught => caught);

    assert.equal(error.message, "VAULT_REMOTE_UNAUTHORIZED");
    assert.ok(!requests.some(request => /wrong|coffre/.test(request.url)));
});

test("a missing network gives one error, the service worker answers 418 in this case", async () => {
    for (const status of [418, 502, 503, 504]) {
        answer = response => response.writeHead(status).end();
        await assert.rejects(read("elodie", "PC.enc", "coffre", password), { message: "VAULT_REMOTE_UNREACHABLE" });
    }

    answer = response => response.destroy();
    await assert.rejects(list("elodie", "coffre", password), { message: "VAULT_REMOTE_UNREACHABLE" });
});

test("a router that does not answer in time is unreachable", async t => {
    const timeout = AbortSignal.timeout;
    t.mock.method(AbortSignal, "timeout", () => timeout.call(AbortSignal, 50));
    answer = () => { };

    await assert.rejects(list("elodie", "coffre", password), { message: "VAULT_REMOTE_UNREACHABLE" });
});

test("an unexpected answer is an error, not an empty folder nor a success", async () => {
    answer = response => response.writeHead(200).end("<html>");
    await assert.rejects(list("elodie", "coffre", password), { message: "VAULT_REMOTE_FAILED" });

    answer = response => response.writeHead(500).end();
    await assert.rejects(read("elodie", "PC.enc", "coffre", password), { message: "VAULT_REMOTE_FAILED" });
    await assert.rejects(write("elodie", "PC.enc", "x", "coffre", password), { message: "VAULT_REMOTE_FAILED" });
    await assert.rejects(remove("elodie", "PC.enc", "coffre", password), { message: "VAULT_REMOTE_FAILED" });
});

test("the suggested name tells the system and the browser", t => {
    const agents = {
        "Windows-Edge": "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/143.0.0.0 Safari/537.36 Edg/143.0.0.0",
        "Android-Chrome": "Mozilla/5.0 (Linux; Android 10; K) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/143.0.0.0 Mobile Safari/537.36",
        "iPhone-Safari": "Mozilla/5.0 (iPhone; CPU iPhone OS 19_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/19.0 Mobile/15E148 Safari/604.1",
        "Linux-Firefox": "Mozilla/5.0 (X11; Linux x86_64; rv:146.0) Gecko/20100101 Firefox/146.0",
        "": "unknown"
    };
    for (const [name, userAgent] of Object.entries(agents)) {
        Object.defineProperty(globalThis, "navigator", { configurable: true, value: { userAgent } });
        assert.equal(suggestDeviceName(), name);
    }
});

test("another address cannot be reached through the name of a file or of a folder", async () => {
    for (const name of ["../index.html", "https://example.test/a.enc", "a b.enc", ".enc"]) {
        await assert.rejects(write("elodie", name, "x", "coffre", password), { message: "VAULT_REMOTE_FAILED" });
        await assert.rejects(remove("elodie", name, "coffre", password), { message: "VAULT_REMOTE_FAILED" });
    }
    for (const folder of ["..", "a/b", "Elodie", "https:"]) {
        await assert.rejects(list(folder, "coffre", password), { message: "VAULT_REMOTE_FAILED" });
        await assert.rejects(remove(folder, "a.enc", "coffre", password), { message: "VAULT_REMOTE_FAILED" });
    }
    // The main folder holds the ones of everybody
    await assert.rejects(removeEmptyFolder("", "coffre", password), { message: "VAULT_REMOTE_FAILED" });
    await assert.rejects(removeEmptyFolder("..", "coffre", password), { message: "VAULT_REMOTE_FAILED" });
    // The folder itself
    await assert.rejects(remove("elodie", "", "coffre", password), { message: "VAULT_REMOTE_FAILED" });
    assert.equal(requests.length, 0);
});
