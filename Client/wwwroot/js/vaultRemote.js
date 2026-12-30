// Encrypted files of the devices on the home router: a WebDAV folder relayed under the address of the application
// (Tools/Router/site.sh). Only encrypted vaults go through here.

const root = "sync/";
// Simplified name of a user (VaultUser.Id); empty for the main folder, used before the application had users
const folderPattern = /^[a-z0-9_-]*$/;
const filePattern = /^[A-Za-z0-9_-]+\.enc$/;
const requestTimeout = 15000;
// 418: answer of the Lagoon service worker when the network fails; the others: the web server does not reach the WebDAV one
const unreachableStatuses = [418, 502, 503, 504];

/**
 * Stable error codes, mapped to translated messages by the .NET layer (WebDavVaultRemote).
 * Error messages never contain the credentials, the address nor the answer.
 */
export const errorCodes = Object.freeze({
    remoteUnreachable: "VAULT_REMOTE_UNREACHABLE",
    remoteUnauthorized: "VAULT_REMOTE_UNAUTHORIZED",
    remoteFailed: "VAULT_REMOTE_FAILED"
});

function fail(code) {
    const error = new Error(code);
    error.name = "VaultError";
    return error;
}

function getAuthorization(user, password) {
    const bytes = new TextEncoder().encode(`${user}:${password}`);
    return `Basic ${btoa(String.fromCharCode(...bytes))}`;
}

async function send(method, folder, fileName, user, password, body) {
    if (!folderPattern.test(folder) || (fileName !== "" && !filePattern.test(fileName))) {
        throw fail(errorCodes.remoteFailed);
    }

    let status;
    let text;
    try {
        const response = await fetch(new URL(root + (folder === "" ? "" : `${folder}/`) + fileName, document.baseURI), {
            method,
            body,
            headers: { Authorization: getAuthorization(user, password) },
            cache: "no-store",
            credentials: "omit",
            redirect: "error",
            signal: AbortSignal.timeout(requestTimeout)
        });
        status = response.status;
        text = await response.text();
    } catch {
        // No network, another network than the one of the home, or no answer in time
        throw fail(errorCodes.remoteUnreachable);
    }

    if (status === 401 || status === 403) {
        throw fail(errorCodes.remoteUnauthorized);
    }
    if (unreachableStatuses.includes(status)) {
        throw fail(errorCodes.remoteUnreachable);
    }
    return { status, text };
}

/**
 * Suggest a name for this device from its system and its browser: the name of the computer cannot be read.
 * @returns {string} The suggested name, e.g. "Windows-Edge".
 */
export function suggestDeviceName() {
    const find = names => names.find(([, pattern]) => pattern.test(navigator.userAgent))?.[0];
    // The order matters: Android also contains "Linux", Edge and Opera also contain "Chrome", Chrome also contains "Safari"
    const system = find([["Android", /Android/], ["iPhone", /iPhone/], ["iPad", /iPad/], ["Windows", /Windows/], ["Mac", /Macintosh/], ["Linux", /Linux/]]);
    const browser = find([["Edge", /Edg/], ["Opera", /OPR/], ["Samsung", /SamsungBrowser/], ["Firefox", /Firefox|FxiOS/], ["Chrome", /Chrome|CriOS/], ["Safari", /Safari/]]);
    return [system, browser].filter(Boolean).join("-");
}

/**
 * Read the names in the answer of a folder: the folder itself, then what it holds.
 * The addresses are those of the WebDAV server, not the relayed ones: only the last part is used.
 */
function readNames(text) {
    return [...text.matchAll(/<(?:[\w-]+:)?href[^>]*>([^<]*)</gi)].map(match => match[1].trim().split("/").pop());
}

/**
 * List the encrypted files of a folder, created when it does not exist yet; any other file is ignored.
 * @param {string} folder The simplified name of the user, whose folder it is; empty for the main folder.
 * @param {string} user The WebDAV account.
 * @param {string} password The password of the account.
 * @returns {Promise<string[]>} The names of the files.
 */
export async function list(folder, user, password) {
    let { status, text } = await send("PROPFIND", folder, "", user, password);
    // The router answers 200, without content, when the folder is missing and the account is wrong: the creation then refuses it
    if ((status === 404 || status === 200) && folder !== "") {
        // The answer of the creation is not enough: another device may have created the folder at the same time
        await send("MKCOL", folder, "", user, password);
        ({ status, text } = await send("PROPFIND", folder, "", user, password));
    }
    if (status !== 207) {
        throw fail(errorCodes.remoteFailed);
    }

    return [...new Set(readNames(text).filter(name => filePattern.test(name)))];
}

/**
 * Read an encrypted file.
 * @param {string} folder The simplified name of the user, whose folder it is; empty for the main folder.
 * @param {string} fileName The name of the file.
 * @param {string} user The WebDAV account.
 * @param {string} password The password of the account.
 * @returns {Promise<string|null>} The encrypted vault; null when the file is gone.
 */
export async function read(folder, fileName, user, password) {
    const { status, text } = await send("GET", folder, fileName, user, password);
    if (status === 404) {
        return null;
    }
    if (status !== 200) {
        throw fail(errorCodes.remoteFailed);
    }
    return text;
}

/**
 * Delete an encrypted file; nothing happens when it is already gone.
 * @param {string} folder The simplified name of the user, whose folder it is; empty for the main folder.
 * @param {string} fileName The name of the file.
 * @param {string} user The WebDAV account.
 * @param {string} password The password of the account.
 */
export async function remove(folder, fileName, user, password) {
    // An empty name would be the folder itself
    if (!filePattern.test(fileName)) {
        throw fail(errorCodes.remoteFailed);
    }

    const { status } = await send("DELETE", folder, fileName, user, password);
    if (status !== 404 && (status < 200 || status > 299)) {
        throw fail(errorCodes.remoteFailed);
    }
}

/**
 * Delete the folder of a user when it holds nothing at all: deleting a folder also deletes its content.
 * Only tidies up: a folder that the router refuses to delete is left there.
 * @param {string} folder The simplified name of the user, whose folder it is; never the main folder.
 * @param {string} user The WebDAV account.
 * @param {string} password The password of the account.
 */
export async function removeEmptyFolder(folder, user, password) {
    if (folder === "") {
        throw fail(errorCodes.remoteFailed);
    }

    const { status, text } = await send("PROPFIND", folder, "", user, password);
    // A single name is the folder itself; any other file or folder counts, encrypted or not
    if (status === 207 && readNames(text).length === 1) {
        await send("DELETE", folder, "", user, password);
    }
}

/**
 * Write an encrypted file, replacing the previous one.
 * @param {string} folder The simplified name of the user, whose folder it is; empty for the main folder.
 * @param {string} fileName The name of the file.
 * @param {string} encryptedFileJson The encrypted vault.
 * @param {string} user The WebDAV account.
 * @param {string} password The password of the account.
 */
export async function write(folder, fileName, encryptedFileJson, user, password) {
    const { status } = await send("PUT", folder, fileName, user, password, encryptedFileJson);
    if (status < 200 || status > 299) {
        throw fail(errorCodes.remoteFailed);
    }
}
