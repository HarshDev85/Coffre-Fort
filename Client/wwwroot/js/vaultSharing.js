// Copies of an entry sent to another user: only the recipient can open them, and the sender cannot be forged.
import { ensureCrypto, errorCodes, fail, fromBase64, toBase64 } from "./vaultCrypto.js";

const encoder = new TextEncoder();
const curve = "P-256";
const agreement = { name: "ECDH", namedCurve: curve };
const signing = { name: "ECDSA", namedCurve: curve };
const signature = { name: "ECDSA", hash: "SHA-256" };
const domain = "vault-share-v1";
// The length of the file must not tell the one of the password
const paddingLength = 512;
const maximumFileLength = 256 * 1024;
const codeIterations = 600000;
// The same for every device, or the codes could not be compared: not a setting
const codeDigits = 16;

async function createKeyPair(algorithm, usages) {
    const pair = await crypto.subtle.generateKey(algorithm, true, usages);
    return {
        publicKey: toBase64(new Uint8Array(await crypto.subtle.exportKey("raw", pair.publicKey))),
        privateKey: toBase64(new Uint8Array(await crypto.subtle.exportKey("pkcs8", pair.privateKey)))
    };
}

// A point that is not on the curve is refused by the browser
async function importPublicKey(key, algorithm, usages) {
    const bytes = fromBase64(key);
    try {
        return await crypto.subtle.importKey("raw", bytes, algorithm, false, usages);
    } catch {
        throw fail(errorCodes.invalidFile);
    }
}

function importPrivateKey(key, algorithm, usages) {
    return crypto.subtle.importKey("pkcs8", fromBase64(key), algorithm, false, usages);
}

function getSignedBytes(content) {
    return encoder.encode(`${domain}\0${content}`);
}

function getAdditionalData(file) {
    return encoder.encode([domain, file.schemaVersion, file.recipientKey, file.ephemeralKey, file.salt, file.iv].join("|"));
}

async function deriveKey(privateKey, publicKey, file, usage) {
    const secret = await crypto.subtle.deriveBits({ name: "ECDH", public: publicKey }, privateKey, 256);
    return crypto.subtle.deriveKey(
        {
            name: "HKDF",
            hash: "SHA-256",
            salt: fromBase64(file.salt),
            info: encoder.encode([domain, file.ephemeralKey, file.recipientKey].join("|"))
        },
        await crypto.subtle.importKey("raw", secret, "HKDF", false, ["deriveKey"]),
        { name: "AES-GCM", length: 256 },
        false,
        [usage]);
}

/**
 * Create the keys of a user: one pair to receive copies, one to sign the copies sent.
 * @returns {Promise<{ encryptionKey: string, encryptionPrivateKey: string, signingKey: string, signingPrivateKey: string }>} The keys, in Base64.
 */
export async function createKeys() {
    ensureCrypto();
    const [encryption, sign] = await Promise.all([createKeyPair(agreement, ["deriveBits"]), createKeyPair(signing, ["sign", "verify"])]);
    return {
        encryptionKey: encryption.publicKey,
        encryptionPrivateKey: encryption.privateKey,
        signingKey: sign.publicKey,
        signingPrivateKey: sign.privateKey
    };
}

/**
 * Sign a content, then encrypt it for its recipient.
 * @param {string} content The content, as JSON; it names its sender (`sender.signingKey`) and its recipient.
 * @param {string} signingPrivateKey The private key of the sender.
 * @param {string} recipientKey The public encryption key of the recipient.
 * @returns {Promise<string>} The file, as JSON.
 */
export async function seal(content, signingPrivateKey, recipientKey) {
    ensureCrypto();
    const padded = content.padEnd(Math.ceil(content.length / paddingLength) * paddingLength);
    const signer = await importPrivateKey(signingPrivateKey, signing, ["sign"]);
    const signed = JSON.stringify({
        content: padded,
        signature: toBase64(new Uint8Array(await crypto.subtle.sign(signature, signer, getSignedBytes(padded))))
    });

    // A key pair used once: the sender cannot open the file again
    const ephemeral = await crypto.subtle.generateKey(agreement, false, ["deriveBits"]);
    const iv = crypto.getRandomValues(new Uint8Array(12));
    const file = {
        schemaVersion: 1,
        recipientKey,
        ephemeralKey: toBase64(new Uint8Array(await crypto.subtle.exportKey("raw", ephemeral.publicKey))),
        salt: toBase64(crypto.getRandomValues(new Uint8Array(16))),
        iv: toBase64(iv),
        ciphertext: ""
    };
    const key = await deriveKey(ephemeral.privateKey, await importPublicKey(recipientKey, agreement, []), file, "encrypt");
    const ciphertext = await crypto.subtle.encrypt({ name: "AES-GCM", iv, additionalData: getAdditionalData(file), tagLength: 128 }, key, encoder.encode(signed));
    file.ciphertext = toBase64(new Uint8Array(ciphertext));
    return JSON.stringify(file);
}

/**
 * Open a file received from another user and check its signature. The caller still has to check that the sender is known.
 * @param {string} fileJson The file, as JSON.
 * @param {string} encryptionPrivateKey The private key of the recipient.
 * @param {string} encryptionKey The public key of the recipient.
 * @returns {Promise<string>} The content, signed by the sender that it names.
 */
export async function open(fileJson, encryptionPrivateKey, encryptionKey) {
    ensureCrypto();
    if (typeof fileJson !== "string" || fileJson.length > maximumFileLength) {
        throw fail(errorCodes.invalidFile);
    }

    let file;
    try {
        file = JSON.parse(fileJson);
    } catch {
        throw fail(errorCodes.invalidFile);
    }
    if (file?.schemaVersion !== 1) {
        throw fail(errorCodes.unsupportedFormat);
    }

    const [salt, iv, ciphertext] = [file.salt, file.iv, file.ciphertext].map(fromBase64);
    if (file.recipientKey !== encryptionKey || salt.length !== 16 || iv.length !== 12 || ciphertext.length < 16) {
        throw fail(errorCodes.invalidFile);
    }

    const ephemeralKey = await importPublicKey(file.ephemeralKey, agreement, []);
    try {
        const key = await deriveKey(await importPrivateKey(encryptionPrivateKey, agreement, ["deriveBits"]), ephemeralKey, file, "decrypt");
        const plaintext = await crypto.subtle.decrypt({ name: "AES-GCM", iv, additionalData: getAdditionalData(file), tagLength: 128 }, key, ciphertext);
        const signed = JSON.parse(new TextDecoder("utf-8", { fatal: true }).decode(plaintext));
        const verifier = await importPublicKey(JSON.parse(signed.content).sender.signingKey, signing, ["verify"]);
        if (!await crypto.subtle.verify(signature, verifier, fromBase64(signed.signature), getSignedBytes(signed.content))) {
            throw fail(errorCodes.decryptionFailed);
        }
        return signed.content;
    } catch {
        throw fail(errorCodes.decryptionFailed);
    }
}

/**
 * Get the code that two people compare to check the keys of one of them. It is slow to compute on purpose, to
 * slow down the search of other keys with the same code.
 * @param {string} encryptionKey The public encryption key.
 * @param {string} signingKey The public signing key.
 * @returns {Promise<string>} Sixteen digits.
 */
export async function getCode(encryptionKey, signingKey) {
    ensureCrypto();
    const material = await crypto.subtle.importKey("raw", encoder.encode(`${encryptionKey}|${signingKey}`), "PBKDF2", false, ["deriveBits"]);
    const bits = await crypto.subtle.deriveBits(
        { name: "PBKDF2", salt: encoder.encode(`${domain}|code`), iterations: codeIterations, hash: "SHA-256" }, material, 256);
    const number = new Uint8Array(bits).reduce((total, byte) => total * 256n + BigInt(byte), 0n);
    return (number % 10n ** BigInt(codeDigits)).toString().padStart(codeDigits, "0");
}
