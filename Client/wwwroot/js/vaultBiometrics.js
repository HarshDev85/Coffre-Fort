// Opening of a vault with the biometrics of the device: a passkey gives a secret (WebAuthn "prf" extension) that encrypts the key of the vault.
import { ensureCrypto, fail, fromBase64, getExtractableKey, openWithKey, toBase64 } from "./vaultCrypto.js";

const encoder = new TextEncoder();
const domain = "vault-biometrics-v1";

/**
 * Stable error codes, mapped to translated messages by the .NET layer (WebBiometricCrypto).
 */
export const errorCodes = Object.freeze({
    cancelled: "VAULT_BIOMETRICS_CANCELLED",
    unavailable: "VAULT_BIOMETRICS_UNAVAILABLE"
});

/**
 * Tell whether the device and the browser can be asked. A browser that does not list its extensions is accepted:
 * it then answers when biometrics are enabled.
 * @returns {Promise<boolean>} true when they can.
 */
export async function isAvailable() {
    const api = globalThis.PublicKeyCredential;
    if (!globalThis.isSecureContext || !api?.isUserVerifyingPlatformAuthenticatorAvailable) {
        return false;
    }
    try {
        const capabilities = await api.getClientCapabilities?.();
        return capabilities?.["extension:prf"] !== false && await api.isUserVerifyingPlatformAuthenticatorAvailable();
    } catch {
        return false;
    }
}

/** Ask the device, with stable error codes. */
async function ask(request) {
    try {
        return await request();
    } catch (error) {
        // The browser gives the same error when the user refuses and when nothing answers in time
        throw fail(error?.name === "NotAllowedError" || error?.name === "AbortError" ? errorCodes.cancelled : errorCodes.unavailable);
    }
}

/** Get the secret of a passkey; the device checks the user first. */
async function getSecret(credentialId, secretSalt) {
    const assertion = await ask(() => navigator.credentials.get({
        publicKey: {
            // Nobody checks the answer: only the secret matters
            challenge: crypto.getRandomValues(new Uint8Array(32)),
            allowCredentials: [{ type: "public-key", id: credentialId, transports: ["internal"] }],
            userVerification: "required",
            extensions: { prf: { eval: { first: secretSalt } } }
        }
    }));
    const secret = assertion?.getClientExtensionResults().prf?.results?.first;
    if (!secret) {
        throw fail(errorCodes.unavailable);
    }
    return secret;
}

async function getWrappingKey(secret, usage) {
    const material = await crypto.subtle.importKey("raw", secret, "HKDF", false, ["deriveKey"]);
    return crypto.subtle.deriveKey(
        { name: "HKDF", hash: "SHA-256", salt: new Uint8Array(32), info: encoder.encode(domain) },
        material,
        { name: "AES-GCM", length: 256 },
        false,
        [usage]);
}

// The encrypted key cannot be used for another vault key or with another passkey
function getWrapping(iv, { credentialId, keySalt, iterations }) {
    return { name: "AES-GCM", iv, additionalData: encoder.encode([domain, credentialId, keySalt, iterations].join("|")), tagLength: 128 };
}

/**
 * Check the passphrase, create a passkey on this device and encrypt the key of the vault with its secret.
 * @param {string} encryptedFileJson The stored vault.
 * @param {string} password The passphrase of the vault.
 * @param {string} applicationName The name of the application, shown by the device.
 * @param {string} userName The name of the user, shown by the device.
 * @returns {Promise<object>} The encrypted key and its parameters (BiometricKey).
 */
export async function protectKey(encryptedFileJson, password, applicationName, userName) {
    // Before anything is created on the device: the passphrase may be wrong
    const { key, salt, iterations } = await getExtractableKey(encryptedFileJson, password);
    const secretSalt = crypto.getRandomValues(new Uint8Array(32));
    const credential = await ask(() => navigator.credentials.create({
        publicKey: {
            challenge: crypto.getRandomValues(new Uint8Array(32)),
            rp: { name: applicationName },
            user: { id: crypto.getRandomValues(new Uint8Array(16)), name: userName, displayName: userName },
            pubKeyCredParams: [{ type: "public-key", alg: -7 }, { type: "public-key", alg: -257 }],
            authenticatorSelection: { authenticatorAttachment: "platform", residentKey: "required", userVerification: "required" },
            extensions: { prf: { eval: { first: secretSalt } } }
        }
    }));
    const credentialId = toBase64(new Uint8Array(credential.rawId));
    try {
        const prf = credential.getClientExtensionResults().prf;
        if (!prf?.enabled) {
            throw fail(errorCodes.unavailable);
        }
        // Many devices only give the secret with a second check
        const secret = prf.results?.first ?? await getSecret(credential.rawId, secretSalt);
        const iv = crypto.getRandomValues(new Uint8Array(12));
        const result = { credentialId, secretSalt: toBase64(secretSalt), keySalt: salt, iterations, iv: toBase64(iv) };
        const wrappedKey = await crypto.subtle.wrapKey("raw", key, await getWrappingKey(secret, "wrapKey"), getWrapping(iv, result));
        return { ...result, wrappedKey: toBase64(new Uint8Array(wrappedKey)) };
    } catch (error) {
        await release(credentialId);
        throw error;
    }
}

/**
 * Open the stored vault after a biometric check.
 * @param {string} encryptedFileJson The stored vault.
 * @param {object} protectedKey The answer of `protectKey`.
 * @returns {Promise<{ keyHandle: string, plaintextJson: string }>} Same as `open` of `vaultCrypto.js`.
 */
export async function open(encryptedFileJson, protectedKey) {
    ensureCrypto();
    const secret = await getSecret(fromBase64(protectedKey.credentialId), fromBase64(protectedKey.secretSalt));
    let key;
    try {
        key = await crypto.subtle.unwrapKey(
            "raw",
            fromBase64(protectedKey.wrappedKey),
            await getWrappingKey(secret, "unwrapKey"),
            getWrapping(fromBase64(protectedKey.iv), protectedKey),
            { name: "AES-GCM" },
            false,
            ["encrypt", "decrypt"]);
    } catch {
        throw fail(errorCodes.unavailable);
    }
    return openWithKey(encryptedFileJson, key);
}

/**
 * Tell the device that a passkey is no longer used; nothing happens in the browsers that cannot.
 * @param {string} credentialId The identifier of the passkey, in Base64.
 */
export async function release(credentialId) {
    try {
        await globalThis.PublicKeyCredential?.signalUnknownCredential?.({
            rpId: location.hostname,
            credentialId: credentialId.replaceAll("+", "-").replaceAll("/", "_").replace(/=+$/, "")
        });
    } catch {
        // The passkey stays in the settings of the device: it opens nothing any more
    }
}
