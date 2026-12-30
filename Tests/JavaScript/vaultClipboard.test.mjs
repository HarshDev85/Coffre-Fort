import assert from "node:assert/strict";
import { beforeEach, test } from "node:test";

const { scheduleClear, cancelClear } = await import("../../Client/wwwroot/js/vaultClipboard.js");

const delay = 30000;
// The digests run on real threads: let them end (the clock of performance.now is not mocked)
const flush = async () => { for (const end = performance.now() + 30; performance.now() < end;) await new Promise(resolve => setImmediate(resolve)); };
let clipboard, focused, permission, writable, reads;

beforeEach(t => {
    cancelClearSafely();
    [clipboard, focused, permission, writable, reads] = ["secret", true, "granted", true, 0];
    globalThis.window = new EventTarget();
    globalThis.document = { hasFocus: () => focused };
    Object.defineProperty(globalThis, "navigator", {
        configurable: true,
        value: {
            permissions: {
                query: async () => {
                    if (permission === "unsupported") throw new TypeError("clipboard-read");
                    return { state: permission };
                }
            },
            clipboard: {
                readText: async () => { reads++; return clipboard; },
                writeText: async value => {
                    if (!writable) throw new DOMException("No user activation", "NotAllowedError");
                    clipboard = value;
                }
            }
        }
    });
    t.mock.timers.enable({ apis: ["setTimeout", "Date"] });
});

function cancelClearSafely() {
    if (globalThis.window) cancelClear();
}

async function wait(t, time) {
    t.mock.timers.tick(time);
    await flush();
}

test("the copied password is cleared after the delay", async t => {
    scheduleClear("secret", delay);
    await wait(t, delay - 1);
    assert.equal(clipboard, "secret");
    await wait(t, 1);
    assert.equal(clipboard, "");
});

test("what the user copied in the meantime is kept", async t => {
    scheduleClear("secret", delay);
    clipboard = "something else";
    await wait(t, delay);
    assert.equal(clipboard, "something else");
});

test("without focus, the clipboard is cleared when the user comes back", async t => {
    scheduleClear("secret", delay);
    focused = false;
    await wait(t, delay);
    assert.equal(clipboard, "secret");
    focused = true;
    window.dispatchEvent(new Event("focus"));
    await flush();
    assert.equal(clipboard, "");
});

test("coming back before the end of the delay clears nothing", async t => {
    scheduleClear("secret", delay);
    await wait(t, 1000);
    window.dispatchEvent(new Event("focus"));
    await flush();
    assert.equal(clipboard, "secret");
});

for (const state of ["denied", "prompt", "unsupported"]) {
    test(`a clipboard that cannot be read is cleared anyway (${state})`, async t => {
        permission = state;
        scheduleClear("secret", delay);
        await wait(t, delay);
        assert.equal(clipboard, "");
    });
}

test("the permission to read is only asked when the browser has not decided yet", async t => {
    permission = "prompt";
    scheduleClear("secret", delay);
    await wait(t, 1000);
    assert.equal(reads, 1);

    permission = "denied";
    scheduleClear("secret", delay);
    await wait(t, delay);
    assert.equal(reads, 1);
});

test("a refused access is tried again at the next click, only once", async t => {
    writable = false;
    scheduleClear("secret", delay);
    await wait(t, delay);
    assert.equal(clipboard, "secret");
    writable = true;
    window.dispatchEvent(new Event("click"));
    await flush();
    assert.equal(clipboard, "");

    clipboard = "secret";
    window.dispatchEvent(new Event("click"));
    await flush();
    assert.equal(clipboard, "secret");
});

test("a second copy starts a full delay, a cancelled one clears nothing", async t => {
    scheduleClear("first", delay);
    await wait(t, 20000);
    scheduleClear("secret", delay);
    await wait(t, 20000);
    assert.equal(clipboard, "secret");
    cancelClear();
    await wait(t, delay);
    assert.equal(clipboard, "secret");
});
