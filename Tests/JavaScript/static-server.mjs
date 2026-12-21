import { createReadStream, statSync } from "node:fs";
import { createServer } from "node:http";
import { extname, resolve, sep } from "node:path";

const root = resolve(process.argv[2] ?? "Vault.Web/bin/Release/net10.0/publish/wwwroot");
const basePath = normalizeBasePath(process.argv[3] ?? "/");
const port = Number(process.env.PORT ?? 4173);
const contentTypes = new Map([
    [".css", "text/css; charset=utf-8"],
    [".dat", "application/octet-stream"],
    [".dll", "application/octet-stream"],
    [".html", "text/html; charset=utf-8"],
    [".ico", "image/x-icon"],
    [".js", "text/javascript; charset=utf-8"],
    [".json", "application/json; charset=utf-8"],
    [".png", "image/png"],
    [".svg", "image/svg+xml"],
    [".wasm", "application/wasm"],
    [".webmanifest", "application/manifest+json"]
]);

function normalizeBasePath(value) {
    const trimmed = value.replace(/^\/+|\/+$/g, "");
    return trimmed.length === 0 ? "/" : `/${trimmed}/`;
}

function sendFile(request, response, filePath) {
    response.writeHead(200, {
        "Content-Type": contentTypes.get(extname(filePath)) ?? "application/octet-stream",
        "X-Content-Type-Options": "nosniff"
    });
    if (request.method === "HEAD") {
        response.end();
        return;
    }
    createReadStream(filePath).pipe(response);
}

createServer((request, response) => {
    if (request.method !== "GET" && request.method !== "HEAD") {
        response.writeHead(405).end();
        return;
    }

    let pathname;
    try {
        pathname = decodeURIComponent(new URL(request.url, "http://localhost").pathname);
    } catch {
        response.writeHead(400).end();
        return;
    }

    if (!pathname.startsWith(basePath)) {
        response.writeHead(404).end();
        return;
    }

    let relativePath = pathname.slice(basePath.length);
    if (relativePath.length === 0) {
        relativePath = "index.html";
    }

    let filePath = resolve(root, relativePath);
    if (filePath !== root && !filePath.startsWith(`${root}${sep}`)) {
        response.writeHead(400).end();
        return;
    }

    try {
        if (statSync(filePath).isDirectory()) {
            filePath = resolve(filePath, "index.html");
        }
        statSync(filePath);
    } catch {
        if (request.headers.accept?.includes("text/html")) {
            filePath = resolve(root, "index.html");
        } else {
            response.writeHead(404).end();
            return;
        }
    }

    sendFile(request, response, filePath);
}).listen(port, "127.0.0.1", () => {
    process.stdout.write(`Serving ${root} at http://localhost:${port}${basePath}\n`);
});