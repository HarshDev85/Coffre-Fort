import assert from "node:assert/strict";
import { spawn } from "node:child_process";
import { mkdtempSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { after, test } from "node:test";
import { fileURLToPath } from "node:url";

const { open } = await import("../../Client/wwwroot/js/vaultCrypto.js");

const script = fileURLToPath(new URL("../../Tools/recover-vault.mjs", import.meta.url));
const vector = name => fileURLToPath(new URL(`../Vectors/${name}`, import.meta.url));
const { passphrase, entries, deleted, version3, version4, version5 } = JSON.parse(readFileSync(vector("expected.json"), "utf8"));
const files = ["vault-content-v2.enc", "vault-content-v1.enc", "vault-content-legacy.enc"];
const folder = mkdtempSync(join(tmpdir(), "recover-"));
after(() => rmSync(folder, { recursive: true, force: true }));

/** Runs the script as a user would do, with the passphrase on the standard input. */
function recover(args, input = passphrase) {
    return new Promise(resolve => {
        const child = spawn(process.execPath, [script, ...args]);
        let output = "", errors = "";
        child.stdout.setEncoding("utf8").on("data", data => output += data);
        child.stderr.setEncoding("utf8").on("data", data => errors += data);
        child.on("close", code => resolve({ code, output, errors }));
        child.stdin.on("error", () => { });
        child.stdin.end(input);
    });
}

for (const file of files) {
    test(`the application still opens ${file}`, async () => {
        const content = JSON.parse((await open(readFileSync(vector(file), "utf8"), passphrase, 600000)).plaintextJson);
        assert.deepEqual(Array.isArray(content) ? content : content.entries, entries);
    });

    test(`the script writes the entries of ${file}, without replacing a file`, async () => {
        const output = join(folder, `${file}.json`);
        assert.equal((await recover([vector(file), "--output", output])).code, 0);
        const content = JSON.parse(readFileSync(output, "utf8"));
        assert.deepEqual(Array.isArray(content) ? content : content.entries, entries);

        writeFileSync(output, "kept");
        assert.equal((await recover([vector(file), "--output", output])).code, 1);
        assert.equal(readFileSync(output, "utf8"), "kept");
    });
}

test("the second version also holds the traces of the deleted entries", async () => {
    const content = JSON.parse((await open(readFileSync(vector("vault-content-v2.enc"), "utf8"), passphrase, 600000)).plaintextJson);
    assert.deepEqual(content, { version: 2, entries, deleted });
    assert.equal((await recover([vector("vault-content-v2.enc")])).errors, "");
});

test("the third version also holds the other versions of an entry, shown by the script", async () => {
    const file = vector("vault-content-v3.enc");
    assert.deepEqual(JSON.parse((await open(readFileSync(file, "utf8"), passphrase, 600000)).plaintextJson), version3);

    const { output, errors } = await recover([file]);
    assert.equal(errors, "");
    for (const text of [entries[0].password, "Autre version", version3.entries[0].otherVersions[0].password, "2 fiche(s)"]) {
        assert.ok(output.includes(text), text);
    }
});

test("the fourth version also holds the name given by a renaming", async () => {
    const file = vector("vault-content-v4.enc");
    assert.deepEqual(JSON.parse((await open(readFileSync(file, "utf8"), passphrase, 600000)).plaintextJson), version4);

    const { output, errors } = await recover([file]);
    assert.equal(errors, "");
    assert.ok(output.includes("2 fiche(s)"));
});

test("the fifth version also holds the keys of the user and the origin of a received entry", async () => {
    const file = vector("vault-content-v5.enc");
    assert.deepEqual(JSON.parse((await open(readFileSync(file, "utf8"), passphrase, 600000)).plaintextJson), version5);

    const { output, errors } = await recover([file]);
    assert.equal(errors, "");
    assert.ok(output.includes("2 fiche(s)"));
    assert.ok(!output.includes(version5.sharing.keys.signingPrivateKey));
});

test("the script shows the entries, whatever the form of the accents of the passphrase", async () => {
    for (const form of ["NFC", "NFD"]) {
        const { code, output } = await recover([vector(files[0])], `${passphrase.normalize(form)}\r\n`);
        assert.equal(code, 0);
        for (const text of [entries[0].label, entries[0].password, entries[1].password, "Seconde ligne", "2 fiche(s)"]) {
            assert.ok(output.includes(text), text);
        }
    }
});

test("a wrong passphrase or an altered file gives an error and no data", async () => {
    const altered = join(folder, "altered.enc");
    const envelope = JSON.parse(readFileSync(vector(files[0]), "utf8"));
    writeFileSync(altered, JSON.stringify({ ...envelope, updatedAt: "2027-01-01T00:00:00Z" }));

    for (const result of [await recover([vector(files[0])], "wrong"), await recover([altered])]) {
        assert.equal(result.code, 1);
        assert.equal(result.output, "");
        assert.match(result.errors, /Phrase secrète incorrecte/);
    }
});

test("an unknown file or option is refused before asking for the passphrase", async () => {
    const other = join(folder, "other.enc");
    writeFileSync(other, JSON.stringify({ schemaVersion: 2 }));

    assert.match((await recover([other])).errors, /pas pris en charge/);
    assert.match((await recover([join(folder, "missing.enc")])).errors, /Impossible de lire/);
    assert.match((await recover([vector(files[0]), "--passphrase", "x"])).errors, /Utilisation/);
    assert.match((await recover([])).errors, /Utilisation/);
});
