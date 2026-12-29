// Opens a vault backup (.enc) without the application: only Node.js is needed (18 or later), nothing to install.
// The format is described in Docs/FORMAT.md. This file does not use the code of the application, on purpose.
//
// Usage: node recover-vault.mjs <backup.enc> [--output <entries.json>]
//   Without --output, the entries are shown on the screen, passwords included.
//   With --output, they are written UNENCRYPTED to a new file.
// The passphrase is asked, never given as an argument: the history of the terminal would keep it.

import { createDecipheriv, pbkdf2Sync } from "node:crypto";
import { readFileSync, writeFileSync } from "node:fs";
import { createInterface } from "node:readline";
import { Writable } from "node:stream";

const supportedContentVersion = 3;
const tagLength = 16;

/** An expected error, whose message is shown to the user. */
class RecoveryError extends Error { }

/**
 * Read and check the encrypted file.
 * @param {string} path The path of the file.
 * @returns {object} The envelope.
 */
function readEnvelope(path) {
    let text;
    try {
        text = readFileSync(path, "utf8");
    } catch (error) {
        throw new RecoveryError(`Impossible de lire le fichier « ${path} » (${error.code}).`);
    }

    let envelope;
    try {
        envelope = JSON.parse(text.replace(/^\uFEFF/, ""));
    } catch {
        throw new RecoveryError("Ce fichier n'est pas une sauvegarde du coffre, ou il est incomplet.");
    }

    if (envelope?.schemaVersion !== 1 || envelope.kdf !== "PBKDF2-SHA256" || envelope.cipher !== "AES-256-GCM" ||
        !Number.isInteger(envelope.iterations) || envelope.iterations < 1 ||
        ["salt", "iv", "ciphertext", "updatedAt"].some(name => typeof envelope[name] !== "string")) {
        throw new RecoveryError("Le format de ce fichier n'est pas pris en charge par ce script (voir Docs/FORMAT.md).");
    }
    return envelope;
}

/**
 * Decrypt the content of the file.
 * @param {object} envelope The envelope.
 * @param {string} passphrase The passphrase.
 * @returns {string | null} The decrypted text; null when the passphrase is wrong or the file altered.
 */
function decrypt(envelope, passphrase) {
    const encrypted = Buffer.from(envelope.ciphertext, "base64");
    const key = pbkdf2Sync(Buffer.from(passphrase, "utf8"), Buffer.from(envelope.salt, "base64"), envelope.iterations, 32, "sha256");
    const additionalData = [envelope.schemaVersion, envelope.kdf, envelope.iterations, envelope.salt, envelope.cipher, envelope.iv, envelope.updatedAt].join("|");
    try {
        const decipher = createDecipheriv("aes-256-gcm", key, Buffer.from(envelope.iv, "base64"), { authTagLength: tagLength });
        decipher.setAAD(Buffer.from(additionalData, "utf8"));
        decipher.setAuthTag(encrypted.subarray(-tagLength));
        return Buffer.concat([decipher.update(encrypted.subarray(0, -tagLength)), decipher.final()]).toString("utf8");
    } catch {
        return null;
    }
}

/**
 * Open the file; an accent can be typed in two ways (one or two characters) depending on the system: both are tried.
 * @param {object} envelope The envelope.
 * @param {string} passphrase The passphrase.
 * @returns {string} The decrypted text.
 */
function open(envelope, passphrase) {
    for (const form of new Set([passphrase, passphrase.normalize("NFC"), passphrase.normalize("NFD")])) {
        const text = decrypt(envelope, form);
        if (text !== null) {
            return text;
        }
    }
    throw new RecoveryError("Phrase secrète incorrecte, ou fichier modifié ou abîmé.");
}

/**
 * Get the entries of the decrypted content: a bare list (first files) or `{ version, entries, ... }`.
 * @param {string} text The decrypted text.
 * @returns {object[]} The entries.
 */
function getEntries(text) {
    const content = JSON.parse(text);
    if (content?.version > supportedContentVersion) {
        console.error(`Attention : contenu de version ${content.version}, plus récente que ce script. Des informations peuvent manquer à l'écran ; --output écrit tout.`);
    }
    const entries = Array.isArray(content) ? content : content?.entries;
    if (!Array.isArray(entries)) {
        throw new RecoveryError("Le fichier est déchiffré, mais son contenu est inconnu de ce script. --output permet de l'enregistrer tel quel.");
    }
    return entries;
}

/** Show the entries; control characters are replaced, they could change what the terminal displays. */
function show(entries) {
    const clean = value => String(value).replace(/\r\n?/g, "\n").replace(/[\u0000-\u0009\u000B-\u001F\u007F-\u009F]/g, "\uFFFD").replaceAll("\n", "\n                 ");
    const fields = [["Adresse web", "url"], ["Identifiant", "username"], ["Mot de passe", "password"], ["Description", "description"], ["Modifiée", "updatedAt"]];
    const showFields = item => {
        for (const [title, name] of fields) {
            if (item[name]) {
                console.log(`  ${title.padEnd(12)} : ${clean(item[name])}`);
            }
        }
    };
    for (const entry of entries) {
        console.log(`\n${clean(entry.label)}`);
        showFields(entry);
        // Changed on another device at the same time
        for (const version of entry.otherVersions ?? []) {
            console.log(`  Autre version : ${clean(version.label)}`);
            showFields(version);
        }
    }
    console.log(`\n${entries.length} fiche(s).`);
}

/**
 * Ask for the passphrase without showing it; it is read from the standard input when it is not a terminal.
 * @returns {Promise<string>} The passphrase.
 */
function askPassphrase() {
    if (!process.stdin.isTTY) {
        return Promise.resolve(readFileSync(0, "utf8").replace(/^\uFEFF/, "").replace(/\r?\n$/, ""));
    }
    return new Promise((resolve, reject) => {
        process.stderr.write("Phrase secrète (rien ne s'affiche pendant la saisie) : ");
        const hidden = new Writable({ write: (chunk, encoding, done) => done() });
        const reader = createInterface({ input: process.stdin, output: hidden, terminal: true, historySize: 0 });
        const finish = action => {
            reader.close();
            process.stderr.write("\n");
            action();
        };
        reader.once("SIGINT", () => finish(() => reject(new RecoveryError("Annulé."))));
        reader.question("", answer => finish(() => resolve(answer)));
    });
}

async function main(args) {
    const [path, option, output] = args;
    if (!path || path.startsWith("--") || args.length > 3 || (args.length > 1 && (option !== "--output" || !output))) {
        throw new RecoveryError("Utilisation : node recover-vault.mjs <sauvegarde.enc> [--output <fiches.json>]");
    }

    const envelope = readEnvelope(path);
    const text = open(envelope, await askPassphrase());
    if (!output) {
        show(getEntries(text));
        return;
    }

    try {
        // "wx": an existing file is never replaced
        writeFileSync(output, JSON.stringify(JSON.parse(text), null, 2), { flag: "wx", mode: 0o600 });
    } catch (error) {
        throw new RecoveryError(error.code === "EEXIST" ? `Le fichier « ${output} » existe déjà : rien n'a été écrit.` : `Impossible d'écrire « ${output} » (${error.code}).`);
    }
    console.log(`Fiches écrites dans « ${output} ». Ce fichier n'est PAS chiffré : supprimez-le dès que possible.`);
}

try {
    await main(process.argv.slice(2));
} catch (error) {
    // Only the message: the details could hold decrypted data
    console.error(error instanceof RecoveryError ? error.message : "Le contenu déchiffré est illisible.");
    process.exitCode = 1;
}
