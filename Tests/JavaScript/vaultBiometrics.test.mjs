import assert from "node:assert/strict";
import { createHmac, randomBytes } from "node:crypto";
import { beforeEach, test } from "node:test";

const { createKey, decrypt, encrypt, forget, errorCodes: cryptoErrors } = await import("../../Client/wwwroot/js/vaultCrypto.js");
const { errorCodes, isAvailable, open, protectKey, release } = await import("../../Client/wwwroot/js/vaultBiometrics.js");

const passphrase = "test master phrase";
const now = () => new Date().toISOString();

/** A device that keeps a secret for each passkey, as the "prf" extension does. */
let device;

function answer(id, salt) {
    const first = salt && new Uint8Array(createHmac("sha256", device.passkeys.get(id)).update(salt).digest());
    return { rawId: Uint8Array.from(Buffer.from(id, "hex")).buffer, getClientExtensionResults: () => ({ prf: { enabled: device.prf, results: first && { first } } }) };
}

function refuse(name) {
    throw Object.assign(new Error("refused"), { name });
}

beforeEach(() => {
    device = { passkeys: new Map(), requests: [], released: [], prf: true, secretAtCreation: false, error: null, capabilities: { "extension:prf": true }, ready: true };
    globalThis.isSecureContext = true;
    globalThis.location = { hostname: "vault.example" };
    globalThis.PublicKeyCredential = {
        isUserVerifyingPlatformAuthenticatorAvailable: async () => device.ready,
        getClientCapabilities: async () => device.capabilities,
        signalUnknownCredential: async request => device.released.push(request)
    };
    Object.defineProperty(globalThis, "navigator", { configurable: true, value: { credentials: {
        async create({ publicKey }) {
            device.requests.push(publicKey);
            if (device.error) refuse(device.error);
            const id = randomBytes(16).toString("hex");
            device.passkeys.set(id, randomBytes(32));
            return answer(id, device.secretAtCreation ? publicKey.extensions.prf.eval.first : undefined);
        },
        async get({ publicKey }) {
            device.requests.push(publicKey);
            if (device.error) refuse(device.error);
            const id = Buffer.from(publicKey.allowCredentials[0].id).toString("hex");
            return device.passkeys.has(id) ? answer(id, publicKey.extensions.prf.eval.first) : refuse("NotAllowedError");
        }
    } } });
});

async function createVault(plaintext = "[1]") {
    const keyHandle = await createKey(passphrase, 600000);
    return { keyHandle, file: await encrypt(keyHandle, plaintext, now()) };
}

const protect = file => protectKey(file, passphrase, "Vault", "Alex");

for (const secretAtCreation of [false, true]) {
    test(`biometrics open the vault, secret ${secretAtCreation ? "given with the passkey" : "asked after the passkey"}`, async () => {
        device.secretAtCreation = secretAtCreation;
        const { keyHandle, file } = await createVault();
        const key = await protect(file);
        assert.equal(device.requests.length, secretAtCreation ? 1 : 2);

        // Changed since: the key stays the same
        const changed = await encrypt(keyHandle, "[2]", now());
        const opened = await open(changed, structuredClone(key));

        assert.equal(opened.plaintextJson, "[2]");
        assert.equal(await decrypt(keyHandle, await encrypt(opened.keyHandle, "[3]", now())), "[3]");
        forget(opened.keyHandle);
        await assert.rejects(() => encrypt(opened.keyHandle, "[]", now()), { message: cryptoErrors.locked });
    });
}

test("every request asks the device to check the user", async () => {
    const { file } = await createVault();
    await open(file, await protect(file));

    assert.equal(device.requests[0].authenticatorSelection.userVerification, "required");
    assert.equal(device.requests[0].authenticatorSelection.authenticatorAttachment, "platform");
    assert.ok(device.requests.slice(1).every(request => request.userVerification === "required"));
});

test("the stored key reveals neither the passphrase nor the key", async () => {
    const { file } = await createVault();
    const key = await protect(file);

    assert.deepEqual(Object.keys(key).sort(), ["credentialId", "iterations", "iv", "keySalt", "secretSalt", "wrappedKey"]);
    assert.equal(Buffer.from(key.wrappedKey, "base64").length, 48);
    assert.ok(!JSON.stringify(key).includes(passphrase));
    assert.notEqual((await protect(file)).wrappedKey, key.wrappedKey);
});

test("a wrong passphrase creates no passkey", async () => {
    const { file } = await createVault();

    await assert.rejects(() => protectKey(file, "another phrase", "Vault", "Alex"), { message: cryptoErrors.decryptionFailed });
    assert.equal(device.requests.length, 0);
});

test("a device without secret is refused, and its passkey released", async () => {
    device.prf = false;
    const { file } = await createVault();

    await assert.rejects(() => protect(file), { message: errorCodes.unavailable });
    assert.equal(device.released.length, 1);
    assert.equal(device.released[0].rpId, "vault.example");
});

test("a refused check is told apart from an impossible one", async () => {
    const { file } = await createVault();
    const key = await protect(file);

    device.error = "NotAllowedError";
    await assert.rejects(() => open(file, key), { message: errorCodes.cancelled });
    device.error = "SecurityError";
    await assert.rejects(() => open(file, key), { message: errorCodes.unavailable });
});

test("an altered key, or the one of another passkey, opens nothing", async () => {
    const { file } = await createVault();
    const key = await protect(file), other = await protect(file);

    for (const change of [{ wrappedKey: other.wrappedKey }, { iv: other.iv }, { credentialId: other.credentialId }, { secretSalt: other.secretSalt }, { iterations: 700000 }, { keySalt: other.iv }]) {
        await assert.rejects(() => open(file, { ...key, ...change }), { message: errorCodes.unavailable });
    }
    // The key of a former passphrase does not open the vault either
    await assert.rejects(async () => open((await createVault()).file, key), { message: cryptoErrors.decryptionFailed });
});

test("biometrics are offered on compatible devices only", async () => {
    assert.equal(await isAvailable(), true);
    device.capabilities = {};
    assert.equal(await isAvailable(), true);
    device.capabilities = { "extension:prf": false };
    assert.equal(await isAvailable(), false);
    device.capabilities = { "extension:prf": true };
    device.ready = false;
    assert.equal(await isAvailable(), false);
    device.ready = true;
    globalThis.isSecureContext = false;
    assert.equal(await isAvailable(), false);
    globalThis.isSecureContext = true;
    delete globalThis.PublicKeyCredential;
    assert.equal(await isAvailable(), false);
    await release("AAAA");
});
