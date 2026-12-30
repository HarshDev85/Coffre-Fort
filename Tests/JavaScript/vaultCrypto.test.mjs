import assert from "node:assert/strict";
import { test } from "node:test";

const { createKey, open, encrypt, decrypt, forget, errorCodes } = await import("../../Client/wwwroot/js/vaultCrypto.js");

const passphrase = "test master phrase";
const iterations = 600000;
const now = () => new Date().toISOString();

/** Creates a vault and returns the handle of its key and its first file. */
async function createVault(plaintext = "[]") {
    const keyHandle = await createKey(passphrase, iterations);
    return { keyHandle, file: JSON.parse(await encrypt(keyHandle, plaintext, now())) };
}

test("a file uses the versioned format and is opened with its passphrase", async () => {
    const plaintext = JSON.stringify([{ id: "sample", password: "test-only" }]);
    const { file } = await createVault(plaintext);

    assert.equal(file.schemaVersion, 1);
    assert.equal(file.kdf, "PBKDF2-SHA256");
    assert.equal(file.iterations, iterations);
    assert.equal(file.cipher, "AES-256-GCM");
    assert.equal(Buffer.from(file.salt, "base64").length, 16);
    assert.equal(Buffer.from(file.iv, "base64").length, 12);
    assert.equal((await open(JSON.stringify(file), passphrase, iterations)).plaintextJson, plaintext);
});

test("a vault keeps its salt and gets a fresh IV on each save", async () => {
    const { keyHandle, file } = await createVault();
    const opened = await open(JSON.stringify(file), passphrase, iterations);
    const saves = [file];
    for (const handle of [keyHandle, opened.keyHandle, opened.keyHandle]) {
        saves.push(JSON.parse(await encrypt(handle, "[1]", now())));
    }

    assert.equal(new Set(saves.map(save => save.salt)).size, 1);
    assert.equal(new Set(saves.map(save => save.iv)).size, saves.length);
    // Either key reads the files of the other one (two tabs), and the passphrase still opens the last one
    assert.equal(await decrypt(keyHandle, JSON.stringify(saves.at(-1))), "[1]");
    assert.equal((await open(JSON.stringify(saves.at(-1)), passphrase, iterations)).plaintextJson, "[1]");
    assert.notEqual((await createVault()).file.salt, file.salt);
});

test("a key only reads the files of its own vault", async () => {
    const { keyHandle } = await createVault();
    const other = await createVault();

    await assert.rejects(() => decrypt(keyHandle, JSON.stringify(other.file)), { message: errorCodes.decryptionFailed });
});

test("a released key can no longer be used", async () => {
    const { keyHandle, file } = await createVault();
    forget(keyHandle);
    forget(keyHandle);

    await assert.rejects(() => encrypt(keyHandle, "[]", now()), { message: errorCodes.locked });
    await assert.rejects(() => decrypt(keyHandle, JSON.stringify(file)), { message: errorCodes.locked });
});

test("a key is never extractable", async t => {
    const created = [];
    const deriveKey = crypto.subtle.deriveKey.bind(crypto.subtle);
    t.mock.method(crypto.subtle, "deriveKey", async (...args) => {
        const key = await deriveKey(...args);
        created.push(key);
        return key;
    });
    const { file } = await createVault();
    await open(JSON.stringify(file), passphrase, iterations);

    assert.equal(created.length, 2);
    for (const key of created) {
        assert.equal(key.extractable, false);
        await assert.rejects(() => crypto.subtle.exportKey("raw", key), { name: "InvalidAccessError" });
    }
});

test("a file with fewer iterations is upgraded by the next save, never downgraded", async () => {
    const { file } = await createVault();
    const upgraded = await open(JSON.stringify(file), passphrase, 700000);
    const save = JSON.parse(await encrypt(upgraded.keyHandle, "[2]", now()));
    assert.equal(save.iterations, 700000);

    const reopened = await open(JSON.stringify(save), passphrase, iterations);
    assert.equal(reopened.plaintextJson, "[2]");
    assert.equal(JSON.parse(await encrypt(reopened.keyHandle, "[2]", now())).iterations, 700000);
});

test("wrong password and authenticated metadata changes are rejected", async () => {
    const { file } = await createVault();

    await assert.rejects(() => open(JSON.stringify(file), "wrong phrase", iterations), { message: errorCodes.decryptionFailed });

    file.updatedAt = new Date(Date.now() + 1000).toISOString();
    await assert.rejects(() => open(JSON.stringify(file), passphrase, iterations), { message: errorCodes.decryptionFailed });
});

test("an altered ciphertext, IV or salt is rejected", async () => {
    const { keyHandle, file } = await createVault();

    for (const field of ["ciphertext", "iv", "salt"]) {
        const bytes = Buffer.from(file[field], "base64");
        bytes[0] ^= 1;
        const altered = JSON.stringify({ ...file, [field]: bytes.toString("base64") });
        await assert.rejects(() => open(altered, passphrase, iterations), { message: errorCodes.decryptionFailed }, field);
        await assert.rejects(() => decrypt(keyHandle, altered), { message: errorCodes.decryptionFailed }, field);
    }
});

test("the number of iterations is bounded", async () => {
    const { file } = await createVault();

    for (const invalid of [599999, 5000001, 600000.5, "600000"]) {
        await assert.rejects(() => createKey(passphrase, invalid), { message: errorCodes.invalidParameters });
        await assert.rejects(() => open(JSON.stringify({ ...file, iterations: invalid }), passphrase, iterations), { message: errorCodes.unsupportedFormat });
    }
});

test("invalid and unsupported files are reported with stable codes", async () => {
    const { file } = await createVault();

    await assert.rejects(() => open("{ not json", passphrase, iterations), { message: errorCodes.invalidFile });
    await assert.rejects(() => open(JSON.stringify({ ...file, iv: "not base64!" }), passphrase, iterations), { message: errorCodes.invalidFile });
    await assert.rejects(() => open(JSON.stringify({ ...file, schemaVersion: 2 }), passphrase, iterations), { message: errorCodes.unsupportedFormat });
});
