const encoder = new TextEncoder();
const minimumIterations = 600000;
const maximumIterations = 5000000;
const maximumEnvelopeLength = 20 * 1024 * 1024;

/**
 * Keys of the open vaults, by handle. A key is not extractable and never leaves this module: the callers only get its handle.
 * @type {Map<string, { key: CryptoKey, salt: string, iterations: number }>}
 */
const keys = new Map();

/**
 * Stable error codes, mapped to translated messages by the .NET layer (WebCryptoService).
 * Error messages never contain sensitive data.
 */
export const errorCodes = Object.freeze({
    invalidFile: "VAULT_INVALID_FILE",
    unsupportedFormat: "VAULT_UNSUPPORTED_FORMAT",
    invalidParameters: "VAULT_INVALID_PARAMETERS",
    decryptionFailed: "VAULT_DECRYPTION_FAILED",
    locked: "VAULT_LOCKED",
    cryptoUnavailable: "VAULT_CRYPTO_UNAVAILABLE"
});

/**
 * Create the error of a stable code.
 * @param {string} code One of `errorCodes`.
 * @returns {Error} The error to throw.
 */
export function fail(code) {
    const error = new Error(code);
    error.name = "VaultError";
    return error;
}

/**
 * Check that the browser gives its encryption functions (HTTPS only).
 */
export function ensureCrypto() {
    if (!globalThis.crypto?.subtle || typeof globalThis.crypto.getRandomValues !== "function") {
        throw fail(errorCodes.cryptoUnavailable);
    }
}

/**
 * Write bytes in Base64.
 * @param {Uint8Array} bytes The bytes.
 * @returns {string} The text.
 */
export function toBase64(bytes) {
    let binary = "";
    for (let offset = 0; offset < bytes.length; offset += 0x8000) {
        binary += String.fromCharCode(...bytes.subarray(offset, offset + 0x8000));
    }
    return btoa(binary);
}

/**
 * Read a Base64 text; an invalid one is refused.
 * @param {string} value The text.
 * @returns {Uint8Array} The bytes.
 */
export function fromBase64(value) {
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

async function deriveKey(password, salt, iterations, extractable = false) {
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
        extractable,
        ["encrypt", "decrypt"]);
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

function parseEnvelope(encryptedFileJson) {
    if (typeof encryptedFileJson !== "string" || encryptedFileJson.length > maximumEnvelopeLength) {
        throw fail(errorCodes.invalidFile);
    }

    let envelope;
    try {
        envelope = JSON.parse(encryptedFileJson);
    } catch {
        throw fail(errorCodes.invalidFile);
    }
    return { envelope, ...validateEnvelope(envelope) };
}

function validateKeyParameters(password, iterations) {
    if (typeof password !== "string" || password.length === 0 ||
        !Number.isInteger(iterations) || iterations < minimumIterations || iterations > maximumIterations) {
        throw fail(errorCodes.invalidParameters);
    }
}

async function decryptEnvelope(key, { envelope, iv, ciphertext }) {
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

function keepKey(key, salt, iterations) {
    const keyHandle = crypto.randomUUID();
    keys.set(keyHandle, { key, salt, iterations });
    return keyHandle;
}

function getKey(keyHandle) {
    const entry = keys.get(keyHandle);
    if (!entry) {
        throw fail(errorCodes.locked);
    }
    return entry;
}

/**
 * Create the key of a new vault, with a new salt. The salt is then the same for every encryption with this key.
 * @param {string} password The passphrase.
 * @param {number} iterations The number of PBKDF2 iterations.
 * @returns {Promise<string>} The handle of the key, to release with `forget`.
 */
export async function createKey(password, iterations) {
    validateKeyParameters(password, iterations);
    ensureCrypto();

    const salt = crypto.getRandomValues(new Uint8Array(16));
    return keepKey(await deriveKey(password, salt, iterations), toBase64(salt), iterations);
}

/**
 * Open a file with its passphrase and keep its key. When the file uses fewer iterations than asked, the kept key
 * uses the higher number: the vault is upgraded by its next encryption.
 * @param {string} encryptedFileJson The encrypted file, as JSON.
 * @param {string} password The passphrase of the file.
 * @param {number} iterations The number of PBKDF2 iterations wanted for the next encryptions.
 * @returns {Promise<{ keyHandle: string, plaintextJson: string }>} The handle of the key, to release with `forget`, and the decrypted text.
 */
export async function open(encryptedFileJson, password, iterations) {
    validateKeyParameters(password, iterations);
    ensureCrypto();

    const file = parseEnvelope(encryptedFileJson);
    const { envelope, salt } = file;
    let key = await deriveKey(password, salt, envelope.iterations);
    const plaintextJson = await decryptEnvelope(key, file);
    const keyIterations = Math.max(envelope.iterations, iterations);
    if (keyIterations !== envelope.iterations) {
        key = await deriveKey(password, salt, keyIterations);
    }
    return { keyHandle: keepKey(key, envelope.salt, keyIterations), plaintextJson };
}

/**
 * Check the passphrase of a file and get its key in a form that can be encrypted (see `vaultBiometrics.js`).
 * For the other modules only: this key must never be given to the .NET layer, nor kept.
 * @param {string} encryptedFileJson The encrypted file, as JSON.
 * @param {string} password The passphrase of the file.
 * @returns {Promise<{ key: CryptoKey, salt: string, iterations: number }>} The key and its parameters.
 */
export async function getExtractableKey(encryptedFileJson, password) {
    ensureCrypto();
    const file = parseEnvelope(encryptedFileJson);
    const { salt, iterations } = file.envelope;
    validateKeyParameters(password, iterations);
    const key = await deriveKey(password, file.salt, iterations, true);
    await decryptEnvelope(key, file);
    return { key, salt, iterations };
}

/**
 * Open a file with its key instead of its passphrase, and keep this key.
 * @param {string} encryptedFileJson The encrypted file, as JSON.
 * @param {CryptoKey} key The key, not extractable.
 * @returns {Promise<{ keyHandle: string, plaintextJson: string }>} Same as `open`.
 */
export async function openWithKey(encryptedFileJson, key) {
    ensureCrypto();
    const file = parseEnvelope(encryptedFileJson);
    const plaintextJson = await decryptEnvelope(key, file);
    return { keyHandle: keepKey(key, file.envelope.salt, file.envelope.iterations), plaintextJson };
}

/**
 * Encrypt a text with a kept key, with a new IV.
 * @param {string} keyHandle The handle of the key.
 * @param {string} plaintextJson The text to encrypt.
 * @param {string} updatedAt The date written in the file (ISO 8601, UTC).
 * @returns {Promise<string>} The encrypted file, as JSON.
 */
export async function encrypt(keyHandle, plaintextJson, updatedAt) {
    if (typeof plaintextJson !== "string") {
        throw fail(errorCodes.invalidParameters);
    }

    const { key, salt, iterations } = getKey(keyHandle);
    const iv = crypto.getRandomValues(new Uint8Array(12));
    const envelope = {
        schemaVersion: 1,
        kdf: "PBKDF2-SHA256",
        iterations,
        salt,
        cipher: "AES-256-GCM",
        iv: toBase64(iv),
        ciphertext: "",
        updatedAt
    };
    const ciphertext = await crypto.subtle.encrypt(
        { name: "AES-GCM", iv, additionalData: additionalData(envelope), tagLength: 128 },
        key,
        encoder.encode(plaintextJson));
    envelope.ciphertext = toBase64(new Uint8Array(ciphertext));
    return JSON.stringify(envelope);
}

/**
 * Decrypt a file with a kept key; it fails when the file was encrypted with another passphrase or another salt.
 * @param {string} keyHandle The handle of the key.
 * @param {string} encryptedFileJson The encrypted file, as JSON.
 * @returns {Promise<string>} The decrypted text.
 */
export async function decrypt(keyHandle, encryptedFileJson) {
    const { key } = getKey(keyHandle);
    return decryptEnvelope(key, parseEnvelope(encryptedFileJson));
}

/**
 * Release a kept key: it can no longer be used. Nothing happens when it is already released.
 * @param {string} keyHandle The handle of the key.
 */
export function forget(keyHandle) {
    keys.delete(keyHandle);
}
