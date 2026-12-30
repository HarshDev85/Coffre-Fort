// Development only: the application with a synchronisation folder on the same address, as on the router (Tools/Router/site.sh).
// The Blazor development server only serves files: it answers 405 under /sync/. It runs behind this server, on an internal
// port, and everything else is relayed to it. The encrypted files are kept in "Client/obj/dev-sync", ignored by Git.
//
// "dotnet run" starts this server, with the command of the Blazor server as arguments (Client/Vault.Client.csproj).
// The port is the one of Client/Properties/launchSettings.json; PORT changes it.
import { spawn } from "node:child_process";
import { mkdir, readdir, readFile, rm, stat, writeFile } from "node:fs/promises";
import { createServer, request as httpRequest } from "node:http";
import { dirname, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";

const port = Number(process.env.PORT ?? /^http:\/\/[^;]*?:(\d+)/.exec(process.env.ASPNETCORE_URLS ?? "")?.[1] ?? 5100);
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
    if (!(folder === "" ? ["PROPFIND"] : folder ? ["PROPFIND", "MKCOL", "DELETE"] : ["GET", "HEAD", "PUT", "DELETE"]).includes(request.method)) return answer(405);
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
            await rm(path, { recursive: true });
            return answer(204);
        default:
            return found ? answer(200, await readFile(path)) : answer(404);
    }
}

/** Find a free port for the Blazor server. */
function findFreePort() {
    return new Promise((found, failed) => {
        const probe = createServer().on("error", failed).listen(0, "127.0.0.1", () => {
            const { port: freePort } = probe.address();
            probe.close(() => found(freePort));
        });
    });
}

/** Relay a request to the Blazor server. */
function relay(request, response) {
    const target = httpRequest({ host: "127.0.0.1", port: appPort, method: request.method, path: request.url, headers: { ...request.headers, host: `localhost:${appPort}` } }, answer => {
        response.writeHead(answer.statusCode, answer.headers);
        // The application stopped in the middle of its answer
        answer.on("error", () => response.destroy());
        answer.pipe(response);
    });
    target.on("error", () => {
        if (response.headersSent) response.destroy();
        else response.writeHead(502, { "Content-Type": "text/plain; charset=utf-8" }).end("L'application démarre : recharger la page dans quelques secondes.");
    });
    request.pipe(target);
}

/** Start the Blazor server, and stop with it: on Ctrl+C, the console also tells it to stop. */
function startApplication([command, ...parameters]) {
    const application = spawn(command, parameters, {
        stdio: "inherit",
        // Its start messages would show the internal port
        env: { ...process.env, ASPNETCORE_URLS: `http://127.0.0.1:${appPort}`, "Logging__LogLevel__Microsoft.Hosting.Lifetime": "Warning" }
    });
    application.on("error", error => {
        console.error(error.message);
        process.exit(1);
    });
    application.on("exit", code => process.exit(code ?? 0));
    process.on("SIGINT", () => { });
    process.on("SIGTERM", () => application.kill());
}

/** Wait until the Blazor server answers. */
async function waitForApplication() {
    while (!await fetch(`http://127.0.0.1:${appPort}/`, { method: "HEAD" }).then(() => true, () => false)) {
        await new Promise(resume => setTimeout(resume, 200));
    }
}

const applicationCommand = process.argv.slice(2);
if (applicationCommand.length === 0) {
    console.error("Ce serveur est lancé par « dotnet run --project Client --launch-profile Kestrel.Client ».");
    process.exit(1);
}

await mkdir(root, { recursive: true });
const appPort = await findFreePort();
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
        ? `Le port ${port} est déjà utilisé : l'application est sans doute déjà lancée. Ouvrir http://localhost:${port}/, ou l'arrêter avant de relancer.`
        : error.message);
    process.exit(1);
}).listen(port, "127.0.0.1", async () => {
    startApplication(applicationCommand);
    await waitForApplication();
    console.log(`Application et synchronisation : http://localhost:${port}/   (Ctrl+C pour arrêter)\nFichiers chiffrés : ${root}`);
});
