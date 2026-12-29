const databaseName = "coffre-vault";
const storeName = "encrypted-vault";
const recordKey = "primary";
const syncSettingsKey = "sync-settings";

/**
 * Stable error codes, mapped to translated messages by the .NET layer (IndexedDbVaultStorage).
 */
export const errorCodes = Object.freeze({
    storageUnavailable: "VAULT_STORAGE_UNAVAILABLE",
    storageFailed: "VAULT_STORAGE_FAILED"
});

function fail(code) {
    const error = new Error(code);
    error.name = "VaultError";
    return error;
}

function openDatabase() {
    return new Promise((resolve, reject) => {
        if (!globalThis.indexedDB) {
            reject(fail(errorCodes.storageUnavailable));
            return;
        }
        let request;
        try {
            request = indexedDB.open(databaseName, 1);
        } catch {
            reject(fail(errorCodes.storageUnavailable));
            return;
        }
        request.onupgradeneeded = () => {
            if (!request.result.objectStoreNames.contains(storeName)) {
                request.result.createObjectStore(storeName);
            }
        };
        request.onsuccess = () => resolve(request.result);
        request.onerror = () => reject(fail(errorCodes.storageUnavailable));
    });
}

async function runTransaction(mode, action) {
    const database = await openDatabase();
    try {
        return await new Promise((resolve, reject) => {
            let transaction;
            let request;
            try {
                transaction = database.transaction(storeName, mode);
                request = action(transaction.objectStore(storeName));
            } catch {
                reject(fail(errorCodes.storageFailed));
                return;
            }
            transaction.oncomplete = () => resolve(request.result);
            request.onerror = () => reject(fail(errorCodes.storageFailed));
            transaction.onerror = () => reject(fail(errorCodes.storageFailed));
            transaction.onabort = () => reject(fail(errorCodes.storageFailed));
        });
    } finally {
        database.close();
    }
}

/**
 * Read the stored vault.
 * @returns {Promise<string|undefined>} The encrypted vault, if any.
 */
export function load() {
    return runTransaction("readonly", store => store.get(recordKey));
}

/**
 * Store a vault, whatever is already stored.
 * @param {string} encryptedFileJson The encrypted vault.
 */
export function save(encryptedFileJson) {
    return runTransaction("readwrite", store => store.put(encryptedFileJson, recordKey));
}

/**
 * Store a vault only if the stored vault is still the expected one. The read and the write share one read-write
 * transaction: IndexedDB runs such transactions on the same store one after the other, across tabs too.
 * @param {string|null} expectedFileJson The stored vault the caller last read or wrote (null: none stored).
 * @param {string} encryptedFileJson The new encrypted vault.
 * @returns {Promise<boolean>} false, and nothing written, when the stored vault was changed elsewhere.
 */
export async function replace(expectedFileJson, encryptedFileJson) {
    const database = await openDatabase();
    try {
        return await new Promise((resolve, reject) => {
            let replaced = false;
            try {
                const transaction = database.transaction(storeName, "readwrite");
                const store = transaction.objectStore(storeName);
                const read = store.get(recordKey);
                read.onsuccess = () => {
                    if ((read.result ?? null) === (expectedFileJson ?? null)) {
                        store.put(encryptedFileJson, recordKey);
                        replaced = true;
                    }
                };
                transaction.oncomplete = () => resolve(replaced);
                transaction.onerror = () => reject(fail(errorCodes.storageFailed));
                transaction.onabort = () => reject(fail(errorCodes.storageFailed));
            } catch {
                reject(fail(errorCodes.storageFailed));
            }
        });
    } finally {
        database.close();
    }
}

/**
 * Delete the stored vault.
 */
export function clear() {
    return runTransaction("readwrite", store => store.delete(recordKey));
}

/**
 * Read the synchronisation settings of this device; the password they hold is encrypted.
 * @returns {Promise<object|undefined>} The settings, if any.
 */
export function loadSyncSettings() {
    return runTransaction("readonly", store => store.get(syncSettingsKey));
}

/**
 * Store the synchronisation settings of this device.
 * @param {object|null} settings The settings; null to delete them.
 */
export async function saveSyncSettings(settings) {
    await runTransaction("readwrite", store => settings === null ? store.delete(syncSettingsKey) : store.put(settings, syncSettingsKey));
}

/**
 * Download an encrypted vault as a file.
 * @param {string} encryptedFileJson The encrypted vault.
 * @param {string} fileName The name of the file.
 */
export function download(encryptedFileJson, fileName) {
    const blob = new Blob([encryptedFileJson], { type: "application/json" });
    const url = URL.createObjectURL(blob);
    const anchor = document.createElement("a");
    anchor.href = url;
    anchor.download = fileName;
    anchor.click();
    URL.revokeObjectURL(url);
}