import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import test from "node:test";
import { createKeys, getCode, open, seal } from "../../Client/wwwroot/js/vaultSharing.js";

const fixture = JSON.parse(readFileSync(new URL("../Vectors/share.json", import.meta.url), "utf8"));
const [sender, recipient] = await Promise.all([createKeys(), createKeys()]);
const content = JSON.stringify({ sender: { signingKey: sender.signingKey }, label: "Élodie", password: "throwaway" });
const file = await seal(content, sender.signingPrivateKey, recipient.encryptionKey);
const openCopy = json => open(json, recipient.encryptionPrivateKey, recipient.encryptionKey);
const change = changes => JSON.stringify({ ...JSON.parse(file), ...changes });

test("the recipient reads what was sent", async () => {
    assert.equal((await openCopy(file)).trimEnd(), content);
});

test("nothing readable is in the file, and its length does not tell the one of the password", async () => {
    assert.ok(!file.includes("throwaway") && !file.includes(sender.signingKey));
    const longer = await seal(content.replace("throwaway", "a-much-longer-throwaway-password"), sender.signingPrivateKey, recipient.encryptionKey);
    assert.equal(JSON.parse(longer).ciphertext.length, JSON.parse(file).ciphertext.length);
});

test("another person cannot open it", async () => {
    await assert.rejects(open(file, sender.encryptionPrivateKey, sender.encryptionKey), /VAULT_INVALID_FILE/);
    await assert.rejects(open(file, sender.encryptionPrivateKey, recipient.encryptionKey), /VAULT_DECRYPTION_FAILED/);
});

test("an altered file is refused", async () => {
    const { ciphertext } = JSON.parse(file);
    const altered = (ciphertext[0] === "A" ? "B" : "A") + ciphertext.slice(1);
    await assert.rejects(openCopy(change({ ciphertext: altered })), /VAULT_DECRYPTION_FAILED/);
    await assert.rejects(openCopy(change({ ephemeralKey: sender.encryptionKey })), /VAULT_DECRYPTION_FAILED/);
    await assert.rejects(openCopy(change({ salt: btoa("0123456789abcdef") })), /VAULT_DECRYPTION_FAILED/);
    await assert.rejects(openCopy(change({ iv: btoa("0123456789") })), /VAULT_INVALID_FILE/);
    await assert.rejects(openCopy(change({ ephemeralKey: btoa("\x04" + "a".repeat(64)) })), /VAULT_INVALID_FILE/);
});

test("a signature made by somebody else is refused", async () => {
    const forger = await createKeys();
    await assert.rejects(openCopy(await seal(content, forger.signingPrivateKey, recipient.encryptionKey)), /VAULT_DECRYPTION_FAILED/);
});

test("an unknown form is refused", async () => {
    await assert.rejects(openCopy(change({ schemaVersion: 2 })), /VAULT_UNSUPPORTED_FORMAT/);
    await assert.rejects(openCopy("not json"), /VAULT_INVALID_FILE/);
    await assert.rejects(openCopy("null"), /VAULT_UNSUPPORTED_FORMAT/);
    await assert.rejects(openCopy("a".repeat(300 * 1024)), /VAULT_INVALID_FILE/);
});

// The same fixture is read by VaultSharingTests.cs
test("the files of the .NET implementation are opened, and the codes are the same", async () => {
    for (const name of ["sealedByBrowser", "sealedByDotnet"]) {
        const opened = await open(fixture[name], fixture.recipient.encryptionPrivateKey, fixture.recipient.encryptionKey);
        assert.equal(opened.trimEnd(), fixture.content);
    }
    assert.equal(await getCode(fixture.recipient.encryptionKey, fixture.recipient.signingKey), fixture.code);
    assert.match(fixture.code, /^\d{16}$/);
});
