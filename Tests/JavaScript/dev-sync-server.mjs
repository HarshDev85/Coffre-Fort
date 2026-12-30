// Development only: the application of "dotnet run" with a synchronisation folder, as on the router (Tools/Router/site.sh).
// The Blazor development server only serves files: it answers 405 under /sync/.
// Everything else is relayed to it. The encrypted files are kept in "Client/obj/dev-sync", ignored by Git.
//
// Usage: node Tests/JavaScript/dev-sync-server.mjs   (PORT and APP_PORT change the ports, 5110 and 5100)
import { mkdir, readdir, readFile, rm, stat, writeFile } from "node:fs/promises";
import { createServer, request as httpRequest } from "node:http";
import { dirname, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";

const port = Number(process.env.PORT ?? 5110);
const appPort = Number(process.env.APP_PORT ?? 5100);
const root = resolve(process.env.SYNC_FOLDER ?? join(dirname(fileURLToPath(import.meta.url)), "../../Client/obj/dev-sync"));
// Test account, only for this local server
const authorization = `Basic ${Buffer.from("dev:dev").toString("base64")}`;
const maximumSize = 20 * 1024 * 1024;
// Same addresses as the router
const filePattern = /^\/sync\/((?:[a-z0-9_-]+\/)?[A-Za-z0-9_-]+\.enc)$/;
const folderPattern = /^\/sync\/((?:[a-z0-9_-]+\/)?)$/;

/** Tell whether a file or a folder exists. */
function exists(path) {
    return stat(path).then(() => true, () => false);
}

/** Read the body of a request; null when it is too large. */
async function readBody(request) {
    const chunks = [];
    let size = 0;
    for await (const chunk of request) {
        size += chunk.length;
        if (size <= maximumSize) chunks.push(chunk);
    }
    return size > maximumSize ? null : Buffer.concat(chunks);
}

/** Answer as the WebDAV server of the router does, behind its relay. */
async function synchronise(request, response, pathname) {
    const body = await readBody(request);
    const answer = (status, content) => response.writeHead(status, { "Cache-Control": "no-store" }).end(content);
    const file = filePattern.exec(pathname)?.[1];
    const folder = folderPattern.exec(pathname)?.[1];
    if (file === undefined && folder === undefined) return answer(404);
    if (!(file === undefined ? ["PROPFIND", "MKCOL"] : ["GET", "HEAD", "PUT", "DELETE"]).includes(request.method)) return answer(405);
    if (request.headers.authorization !== authorization) return answer(401);
    if (body === null) return answer(413);

    const path = join(root, file ?? folder);
    const found = await exists(path);
    switch (request.method) {
        case "MKCOL":
            if (found) return answer(405);
            await mkdir(path);
            return answer(201);
        case "PROPFIND": {
            if (!found) return answer(404);
            const items = ["", ...await readdir(path)].map(name => `<D:response><D:href>/dev-sync/${folder}${name}</D:href></D:response>`);
            return answer(207, `<?xml version="1.0"?><D:multistatus xmlns:D="DAV:">${items.join("")}</D:multistatus>`);
        }
        case "PUT":
            if (!await exists(dirname(path))) return answer(409);
            await writeFile(path, body);
            return answer(found ? 204 : 201);
        case "DELETE":
            if (!found) return answer(404);
            await rm(path);
            return answer(204);
        default:
            return found ? answer(200, await readFile(path)) : answer(404);
    }
}

/** Relay a request to the development server of the application. */
function relay(request, response) {
    const target = httpRequest({ host: "localhost", port: appPort, method: request.method, path: request.url, headers: { ...request.headers, host: `localhost:${appPort}` } }, answer => {
        response.writeHead(answer.statusCode, answer.headers);
        answer.pipe(response);
    });
    target.on("error", () => {
        if (response.headersSent) response.destroy();
        else response.writeHead(502, { "Content-Type": "text/plain; charset=utf-8" }).end(`L'application ne répond pas sur http://localhost:${appPort} : lancer « dotnet run ».`);
    });
    request.pipe(target);
}

await mkdir(root, { recursive: true });
createServer((request, response) => {
    const pathname = request.url.split("?")[0];
    if (!pathname.startsWith("/sync")) return relay(request, response);
    synchronise(request, response, pathname).catch(error => {
        console.error(error.message);
        if (response.headersSent) response.destroy();
        else response.writeHead(500).end();
    });
}).on("error", error => {
    console.error(error.code === "EADDRINUSE"
        ? `Le port ${port} est déjà utilisé : ce serveur est sans doute déjà lancé. Ouvrir http://localhost:${port}/, ou choisir un autre port avec PORT.`
        : error.message);
    process.exitCode = 1;
}).listen(port, "127.0.0.1", () => {
    console.log(`Application et synchronisation : http://localhost:${port}/\nFichiers chiffrés : ${root}`);
});
