// Clears the clipboard some time after a password was copied.
// A browser only gives access to the clipboard to the focused page and, without the permission to read it, right after
// a click or a key: when the access is refused at the end of the delay, it is tried again when the user comes back,
// clicks or types.

const retryEvents = ["focus", "click", "keydown"];
const permissionDelay = 500;
const encoder = new TextEncoder();
let pending = null;

/** Salted digest, to recognize the copied value without keeping it in memory. */
async function digest(value, salt) {
    const bytes = encoder.encode(value);
    const data = new Uint8Array(salt.length + bytes.length);
    data.set(salt);
    data.set(bytes, salt.length);
    return new Uint8Array(await crypto.subtle.digest("SHA-256", data)).join();
}

async function getReadPermission() {
    try {
        return (await navigator.permissions.query({ name: "clipboard-read" })).state;
    } catch {
        // Firefox and Safari have no such permission
        return "unsupported";
    }
}

/** Whether the clipboard is known to hold something else; when it cannot be read, it is cleared anyway. */
async function holdsAnotherValue(entry) {
    if (await getReadPermission() !== "granted") {
        return false;
    }
    return await digest(await navigator.clipboard.readText(), entry.salt) !== await entry.digest;
}

/**
 * Ask for the permission to read the clipboard (Chrome, Edge), needed to keep what the user copies in the meantime.
 */
async function requestReadPermission() {
    if (await getReadPermission() === "prompt") {
        // Refused or ignored: the clipboard will be cleared without being read
        await navigator.clipboard.readText().catch(() => { });
    }
}

async function tryClear() {
    const entry = pending;
    if (!entry || entry.running || Date.now() < entry.deadline || !document.hasFocus()) {
        return;
    }

    entry.running = true;
    try {
        if (!await holdsAnotherValue(entry) && entry === pending) {
            await navigator.clipboard.writeText("");
        }
        if (entry === pending) {
            cancelClear();
        }
    } catch {
        // Access refused (focus lost, no recent click): tried again at the next event
    } finally {
        entry.running = false;
    }
}

/**
 * Clear the clipboard after a delay, unless it then holds another value. Replaces the previous request.
 * To call when the value is copied (just before or after).
 * @param {string} value The copied value; it is not kept.
 * @param {number} delay The delay, in milliseconds.
 */
export function scheduleClear(value, delay) {
    cancelClear();
    const salt = crypto.getRandomValues(new Uint8Array(16));
    pending = {
        salt,
        digest: digest(value, salt),
        deadline: Date.now() + delay,
        running: false,
        timer: setTimeout(tryClear, delay)
    };
    for (const name of retryEvents) {
        window.addEventListener(name, tryClear, { capture: true, passive: true });
    }
    // Once the copy is done: the question of the browser takes the focus from the page
    setTimeout(requestReadPermission, permissionDelay);
}

/**
 * Give up the requested clearing, because something else is copied.
 */
export function cancelClear() {
    clearTimeout(pending?.timer);
    pending = null;
    for (const name of retryEvents) {
        window.removeEventListener(name, tryClear, { capture: true });
    }
}
