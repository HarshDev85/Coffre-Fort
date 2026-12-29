const encoder = new TextEncoder();
const minimumIterations = 600000;
const maximumIterations = 5000000;
const maximumEnvelopeLength = 20 * 1024 * 1024;

/**
 * Stable error codes, mapped to translated messages by the .NET layer (WebCryptoService).
 * Error messages never contain sensitive data.
 */
export const errorCodes = Object.freeze({
    invalidFile: "VAULT_INVALID_FILE",
    unsupportedFormat: "VAULT_UNSUPPORTED_FORMAT",
    invalidParameters: "VAULT_INVALID_PARAMETERS",
    decryptionFailed: "VAULT_DECRYPTION_FAILED",
    cryptoUnavailable: "VAULT_CRYPTO_UNAVAILABLE"
});

function fail(code) {
    const error = new Error(code);
    error.name = "VaultError";
    return error;
}

function ensureCrypto() {
    if (!globalThis.crypto?.subtle || typeof globalThis.crypto.getRandomValues !== "function") {
        throw fail(errorCodes.cryptoUnavailable);
    }
}

function toBase64(bytes) {
    let binary = "";
    for (let offset = 0; offset < bytes.length; offset += 0x8000) {
        binary += String.fromCharCode(...bytes.subarray(offset, offset + 0x8000));
    }
    return btoa(binary);
}

function fromBase64(value) {
    if (typeof value !== "string" || value.length === 0 || value.length > maximumEnvelopeLength) {
        throw fail(errorCodes.invalidFile);
    }
    let binary;
    try {
        binary = atob(value);
    } catch {
        throw fail(errorCodes.invalidFile);
    }
    return Uint8Array.from(binary, character => character.charCodeAt(0));
}

function validateEnvelope(envelope) {
    if (envelope?.schemaVersion !== 1 ||
        envelope.kdf !== "PBKDF2-SHA256" ||
        envelope.cipher !== "AES-256-GCM" ||
        !Number.isInteger(envelope.iterations) ||
        envelope.iterations < minimumIterations ||
        envelope.iterations > maximumIterations ||
        typeof envelope.updatedAt !== "string" ||
        !Number.isFinite(Date.parse(envelope.updatedAt))) {
        throw fail(errorCodes.unsupportedFormat);
    }

    const salt = fromBase64(envelope.salt);
    const iv = fromBase64(envelope.iv);
    const ciphertext = fromBase64(envelope.ciphertext);
    if (salt.length !== 16 || iv.length !== 12 || ciphertext.length < 16) {
        throw fail(errorCodes.invalidFile);
    }
    return { salt, iv, ciphertext };
}

async function deriveKey(password, salt, iterations, usage) {
    const material = await crypto.subtle.importKey(
        "raw",
        encoder.encode(password),
        "PBKDF2",
        false,
        ["deriveKey"]);
    return crypto.subtle.deriveKey(
        { name: "PBKDF2", salt, iterations, hash: "SHA-256" },
        material,
        { name: "AES-GCM", length: 256 },
        false,
        [usage]);
}

function additionalData(envelope) {
    return encoder.encode([
        envelope.schemaVersion,
        envelope.kdf,
        envelope.iterations,
        envelope.salt,
        envelope.cipher,
        envelope.iv,
        envelope.updatedAt
    ].join("|"));
}

/**
 * Encrypt a text with a key derived from the passphrase, with a new salt and a new IV.
 * @param {string} plaintextJson The text to encrypt.
 * @param {string} password The passphrase.
 * @param {string} updatedAt The date written in the file (ISO 8601, UTC).
 * @param {number} iterations The number of PBKDF2 iterations.
 * @returns {Promise<string>} The encrypted file, as JSON.
 */
export async function encrypt(plaintextJson, password, updatedAt, iterations) {
    if (typeof plaintextJson !== "string" || typeof password !== "string" || password.length === 0 ||
        !Number.isInteger(iterations) || iterations < minimumIterations || iterations > maximumIterations) {
        throw fail(errorCodes.invalidParameters);
    }
    ensureCrypto();

    const salt = crypto.getRandomValues(new Uint8Array(16));
    const iv = crypto.getRandomValues(new Uint8Array(12));
    const envelope = {
        schemaVersion: 1,
        kdf: "PBKDF2-SHA256",
        iterations,
        salt: toBase64(salt),
        cipher: "AES-256-GCM",
        iv: toBase64(iv),
        ciphertext: "",
        updatedAt
    };
    const key = await deriveKey(password, salt, iterations, "encrypt");
    const ciphertext = await crypto.subtle.encrypt(
        { name: "AES-GCM", iv, additionalData: additionalData(envelope), tagLength: 128 },
        key,
        encoder.encode(plaintextJson));
    envelope.ciphertext = toBase64(new Uint8Array(ciphertext));
    return JSON.stringify(envelope);
}

/**
 * Decrypt a file; its metadata is authenticated with its content.
 * @param {string} encryptedFileJson The encrypted file, as JSON.
 * @param {string} password The passphrase of the file.
 * @returns {Promise<string>} The decrypted text.
 */
export async function decrypt(encryptedFileJson, password) {
    if (typeof encryptedFileJson !== "string" || encryptedFileJson.length > maximumEnvelopeLength ||
        typeof password !== "string" || password.length === 0) {
        throw fail(errorCodes.invalidFile);
    }
    ensureCrypto();

    let envelope;
    try {
        envelope = JSON.parse(encryptedFileJson);
    } catch {
        throw fail(errorCodes.invalidFile);
    }

    const { salt, iv, ciphertext } = validateEnvelope(envelope);
    const key = await deriveKey(password, salt, envelope.iterations, "decrypt");
    try {
        const plaintext = await crypto.subtle.decrypt(
            { name: "AES-GCM", iv, additionalData: additionalData(envelope), tagLength: 128 },
            key,
            ciphertext);
        return new TextDecoder("utf-8", { fatal: true }).decode(plaintext);
    } catch {
        throw fail(errorCodes.decryptionFailed);
    }
}