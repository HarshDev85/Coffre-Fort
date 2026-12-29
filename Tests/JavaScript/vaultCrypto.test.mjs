import assert from "node:assert/strict";
import { test } from "node:test";

const { encrypt, decrypt, errorCodes } = await import("../../Client/wwwroot/js/vaultCrypto.js");

test("encryption uses the versioned format and fresh salt and IV", async () => {
    const plaintext = JSON.stringify([{ id: "sample", password: "test-only" }]);
    const timestamp = new Date().toISOString();
    const first = JSON.parse(await encrypt(plaintext, "test master phrase", timestamp, 600000));
    const second = JSON.parse(await encrypt(plaintext, "test master phrase", timestamp, 600000));

    assert.equal(first.schemaVersion, 1);
    assert.equal(first.kdf, "PBKDF2-SHA256");
    assert.equal(first.iterations, 600000);
    assert.equal(first.cipher, "AES-256-GCM");
    assert.equal(Buffer.from(first.salt, "base64").length, 16);
    assert.equal(Buffer.from(first.iv, "base64").length, 12);
    assert.notEqual(first.salt, second.salt);
    assert.notEqual(first.iv, second.iv);
    assert.equal(await decrypt(JSON.stringify(first), "test master phrase"), plaintext);
});

test("wrong password and authenticated metadata changes are rejected", async () => {
    const encrypted = JSON.parse(await encrypt("[]", "test master phrase", new Date().toISOString(), 600000));

    await assert.rejects(() => decrypt(JSON.stringify(encrypted), "wrong phrase"), { message: errorCodes.decryptionFailed });

    encrypted.updatedAt = new Date(Date.now() + 1000).toISOString();
    await assert.rejects(() => decrypt(JSON.stringify(encrypted), "test master phrase"), { message: errorCodes.decryptionFailed });
});

test("an altered ciphertext, IV or salt is rejected", async () => {
    const encrypted = JSON.parse(await encrypt("[]", "test master phrase", new Date().toISOString(), 600000));

    for (const field of ["ciphertext", "iv", "salt"]) {
        const bytes = Buffer.from(encrypted[field], "base64");
        bytes[0] ^= 1;
        const altered = JSON.stringify({ ...encrypted, [field]: bytes.toString("base64") });
        await assert.rejects(() => decrypt(altered, "test master phrase"), { message: errorCodes.decryptionFailed }, field);
    }
});

test("the number of iterations is bounded", async () => {
    const timestamp = new Date().toISOString();
    const encrypted = JSON.parse(await encrypt("[]", "test master phrase", timestamp, 600000));

    for (const iterations of [599999, 5000001, 600000.5, "600000"]) {
        await assert.rejects(() => encrypt("[]", "test master phrase", timestamp, iterations), { message: errorCodes.invalidParameters });
        await assert.rejects(() => decrypt(JSON.stringify({ ...encrypted, iterations }), "test master phrase"), { message: errorCodes.unsupportedFormat });
    }
});

test("invalid and unsupported files are reported with stable codes", async () => {
    const encrypted = JSON.parse(await encrypt("[]", "test master phrase", new Date().toISOString(), 600000));

    await assert.rejects(() => decrypt("{ not json", "test master phrase"), { message: errorCodes.invalidFile });
    await assert.rejects(() => decrypt(JSON.stringify({ ...encrypted, iv: "not base64!" }), "test master phrase"), { message: errorCodes.invalidFile });
    await assert.rejects(() => decrypt(JSON.stringify({ ...encrypted, schemaVersion: 2 }), "test master phrase"), { message: errorCodes.unsupportedFormat });
});
